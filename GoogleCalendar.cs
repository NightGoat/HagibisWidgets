using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using GEvent=Google.Apis.Calendar.v3.Data.Event;

sealed class CalendarChoice {
    public string Id,Name;
    public int RGB;
    public bool Selected;
    [JsonIgnore] public Color Color {get{return Color.FromArgb(RGB|unchecked((int)0xff000000));}}
}

sealed class GoogleAccount {
    public string Client,Secret,Refresh;
    public CalendarChoice[] Calendars=new CalendarChoice[0];
    public string Seal(){return Agenda.Protect(JsonConvert.SerializeObject(this));}
    public static GoogleAccount Open(string ciphertext){
        try{return JsonConvert.DeserializeObject<GoogleAccount>(Agenda.Unlock(ciphertext));}
        catch(JsonException){return null;}
    }
    public static GoogleAccount Import(string json){
        var client=JObject.Parse(json)["installed"];
        if(client==null)throw new FormatException();
        var id=(string)client["client_id"];
        var secret=(string)client["client_secret"];
        if(String.IsNullOrWhiteSpace(id)||!id.EndsWith(".apps.googleusercontent.com",StringComparison.Ordinal)
           ||String.IsNullOrWhiteSpace(secret))throw new FormatException();
        return new GoogleAccount{Client=id,Secret=secret};
    }
    internal enum Revocation { Confirmed, InvalidToken, Unconfirmed }

    internal async Task<Revocation> RevokeAsync(HttpMessageHandler transport){
        using(var client=new HttpClient(transport){Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=16384}){
            if(String.IsNullOrWhiteSpace(Refresh))return Revocation.Unconfirmed;
            // Keep the refresh token out of URLs, logs and redirect destinations.
            using(var body=new FormUrlEncodedContent(new[]{new KeyValuePair<string,string>("token",Refresh)}))
            using(var response=await client.PostAsync("https://oauth2.googleapis.com/revoke",body).ConfigureAwait(false)){
                if(response.StatusCode==HttpStatusCode.OK)return Revocation.Confirmed;
                if(response.StatusCode==HttpStatusCode.BadRequest){
                    var error=JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if((string)error["error"]=="invalid_token")return Revocation.InvalidToken;
                }
                return Revocation.Unconfirmed;
            }
        }
    }

    public PkceGoogleAuthorizationCodeFlow Flow(){
        return new PkceGoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer{
            ClientSecrets=new ClientSecrets{ClientId=Client,ClientSecret=Secret},
            Scopes=new[]{CalendarService.Scope.CalendarCalendarlistReadonly,CalendarService.Scope.CalendarEventsReadonly},
            Prompt="select_account consent",DataStore=null
        });
    }
    static CalendarService Service(Google.Apis.Http.IConfigurableHttpClientInitializer auth){
        return new CalendarService(new BaseClientService.Initializer{ApplicationName="Hagibis Widgets",HttpClientInitializer=auth});
    }
    UserCredential Restore(GoogleAuthorizationCodeFlow flow){
        if(String.IsNullOrEmpty(Refresh))throw new InvalidOperationException();
        return new UserCredential(flow,"local",new TokenResponse{RefreshToken=Refresh});
    }
    public async Task LoadList(bool login,CancellationToken cancel){
        using(var flow=Flow()){
            UserCredential auth;
            if(login){
                var app=new AuthorizationCodeInstalledApp(flow,new LocalServerCodeReceiver());
                auth=await app.AuthorizeAsync("local",cancel);
                if(String.IsNullOrEmpty(auth.Token.RefreshToken))throw new InvalidOperationException();
            }else auth=Restore(flow);
            var results=new List<CalendarListEntry>();
            using(var service=Service(auth)){
                var request=service.CalendarList.List();
                request.MinAccessRole=CalendarListResource.ListRequest.MinAccessRoleEnum.Reader;
                request.Fields="nextPageToken,items(id,summary,summaryOverride,backgroundColor,primary,accessRole)";
                request.ShowHidden=true;
                do{
                    var page=await request.ExecuteAsync(cancel);
                    if(page.Items!=null)results.AddRange(page.Items);
                    request.PageToken=page.NextPageToken;
                }while(!String.IsNullOrEmpty(request.PageToken));
            }
            if(!String.IsNullOrEmpty(auth.Token.RefreshToken))Refresh=auth.Token.RefreshToken;
            Calendars=Choices(results,Calendars);
        }
    }
    public static CalendarChoice[] Choices(IEnumerable<CalendarListEntry> items,CalendarChoice[] prior){
        int[] palette={0x52bcff,0xff9563,0x53e6a3,0xd398ff,0xff678a,0xffd84d};
        var list=new List<CalendarChoice>();
        foreach(var item in items.Where(x=>!String.IsNullOrEmpty(x.Id)&&x.AccessRole!="freeBusyReader"&&x.AccessRole!="none").OrderByDescending(x=>x.Primary==true)){
            var old=prior.FirstOrDefault(x=>x.Id==item.Id);
            int color;
            if(!Int32.TryParse((item.BackgroundColor??"").TrimStart('#'),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out color)
                ||list.Any(x=>x.RGB==color))color=palette.FirstOrDefault(c=>list.All(x=>x.RGB!=c));
            if(color==0)color=palette[list.Count%palette.Length];
            list.Add(new CalendarChoice{Id=item.Id,Name=item.SummaryOverride??item.Summary??item.Id,
                Selected=old!=null?old.Selected:prior.Length==0 && item.Primary==true,RGB=old!=null?old.RGB:color});
        }
        return list.ToArray();
    }
    static DateTime Local(EventDateTime time){
        if(time.Date!=null)return DateTime.ParseExact(time.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        return time.DateTimeDateTimeOffset.Value.LocalDateTime;
    }
    public static Agenda ConvertEvent(GEvent ev,CalendarChoice source,DateTime day,Ui ui=null){
        if(ev.Status=="cancelled"||ev.Start==null||ev.End==null||
           (ev.Attendees!=null && ev.Attendees.Any(a=>a.Self==true && a.ResponseStatus=="declined")))return null;
        var start=Local(ev.Start);var end=Local(ev.End);
        if(start>=day.AddDays(1) || (start<day && end<=day))return null;
        return new Agenda{Title=String.IsNullOrWhiteSpace(ev.Summary)?(ui??Ui.Resolve("auto"))["Busy"]:ev.Summary.Replace('\n',' ').Replace('\r',' '),
            AllDay=ev.Start.Date!=null,Start=start,End=end,Source=source,Uid=ev.ICalUID};
    }
    public static Agenda[] Merge(IEnumerable<Agenda> rows){
        var seen=new HashSet<Tuple<string,DateTime>>();
        return rows.Where(x=>String.IsNullOrEmpty(x.Uid)||seen.Add(Tuple.Create(x.Uid,x.Start))).OrderBy(x=>x.Start).ToArray();
    }
    public async Task<Agenda[]> Today(DateTime day,CancellationToken cancel,Ui ui){
        using(var flow=Flow()){
            // Use the widget's cancellation token for OAuth instead of SDK background refresh.
            var auth=Restore(flow);
            if(!await auth.RefreshTokenAsync(cancel))throw new InvalidOperationException();
            cancel.ThrowIfCancellationRequested();
            using(var service=Service(GoogleCredential.FromAccessToken(auth.Token.AccessToken)))
                return await ReadDay(service,day,cancel,ui);
        }
    }

    async Task<Agenda[]> ReadDay(CalendarService service,DateTime day,CancellationToken cancel,Ui ui){
        var rows=new List<Agenda>();
        foreach(var cal in Calendars.Where(c=>c.Selected)){
            var request=service.Events.List(cal.Id);
            request.TimeMinDateTimeOffset=new DateTimeOffset(day);
            request.TimeMaxDateTimeOffset=new DateTimeOffset(day.AddDays(1));
            request.SingleEvents=true;request.ShowDeleted=false;
            request.Fields="nextPageToken,items(iCalUID,status,start,end,summary,attendees(self,responseStatus))";
            try{
                do{
                    cancel.ThrowIfCancellationRequested();
                    var page=await request.ExecuteAsync(cancel);
                    if(page.Items!=null)foreach(var e in page.Items){
                        var row=ConvertEvent(e,cal,day,ui);
                        if(row!=null)rows.Add(row);
                    }
                    request.PageToken=page.NextPageToken;
                }while(!String.IsNullOrEmpty(request.PageToken));
            }catch(Google.GoogleApiException ex) when((int)ex.HttpStatusCode==404 || (int)ex.HttpStatusCode==403){
                // A shared calendar may have been removed. Keep other calendars available.
                continue;
            }
        }
        return Merge(rows);
    }
}


partial class Preferences {
    GoogleAccount account;
    bool googleBusy;
    CheckBox useGoogle;
    Label googleStatus;
    Panel listPanel;
    Button login,refresh,forget,testFeed;
    CancellationTokenSource googleRequest;
    void GoogleTab(){
        Tab("Google");
        account=GoogleAccount.Open(edit.GoogleKey);
        useGoogle=Put(new CheckBox{Checked=edit.UseGoogle},15,5,528,31,ui["UseGoogle"]);
        login=Put(new Button(),14,41,194,35);
        refresh=Put(new Button(),215,41,179,35,ui["RefreshCalendars"]);
        forget=Put(new Button(),401,41,145,35,ui["SignOut"]);
        googleStatus=Put(new Label{ForeColor=Color.DimGray},16,79,528,47);
        listPanel=Put(new Panel{AutoScroll=true},14,130,535,197);
        useGoogle.CheckedChanged+=(s,e)=>{UpdateSource();if(useGoogle.Checked)useCalendar.Checked=true;};
        login.Click+=(s,e)=>Connect(true);
        refresh.Click+=(s,e)=>Connect(false);
        forget.Click+=(s,e)=>SignOut();
        FormClosing+=(s,e)=>{if(Revoking && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        FormClosed+=(s,e)=>{if(googleRequest!=null)googleRequest.Cancel();};
        Populate();
        UpdateSource();
    }
    Options savedOptions;
    public bool Revoking {get;private set;}
    async void SignOut(){
        if(googleBusy || account==null)return;
        if(MessageBox.Show(this,
            ui["RevokePrompt"],
            ui["RevokeTitle"],MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        Revoking=googleBusy=true;
        tabs.Enabled=save.Enabled=CancelButtonControl.Enabled=false;
        googleStatus.Text=ui["Revoking"];
        try{
            var result=await account.RevokeAsync(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
            if(result==GoogleAccount.Revocation.Unconfirmed){
                googleStatus.Text=ui["RevokeRetry"];
                return;
            }
            if(result==GoogleAccount.Revocation.InvalidToken &&
               MessageBox.Show(this,ui["InvalidTokenPrompt"],
                 ui["InvalidToken"],MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){
                googleStatus.Text=ui["RevocationUnconfirmed"];
                return;
            }
            ClearGoogle(result);
        }catch(Exception){
            googleStatus.Text=ui["RevokeNetworkError"];
        }finally{
            Revoking=googleBusy=false;
            if(!IsDisposed)tabs.Enabled=save.Enabled=CancelButtonControl.Enabled=true;
        }
    }
    Control CancelButtonControl {get{return (Control)CancelButton;}}
    void ClearGoogle(GoogleAccount.Revocation result){
        // Commit only logout, independent of other unsaved edits or the startup shortcut.
        savedOptions=savedOptions.WithoutGoogle();
        account=null;
        edit.GoogleKey="";
        if(useGoogle.Checked)useCalendar.Checked=false;
        useGoogle.Checked=false;
        apply(savedOptions);
        Populate();
        googleStatus.Text=result==GoogleAccount.Revocation.Confirmed
            ?ui["Revoked"]
            :ui["LocalSignInRemoved"];
        try{savedOptions.Save(null);}
        catch(Exception){
            googleStatus.Text=ui["UpdateSettingsFailed"];
            MessageBox.Show(this,ui["SignInDataStillSaved"],ui["SaveError"],MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    void UpdateSource(){
        feed.Enabled=testFeed.Enabled=!useGoogle.Checked;
        if(useGoogle.Checked){
            calendarStatus.Text=ui["GoogleEventSource"];
        }else calendarStatus.Text=ui["CalendarTomorrow"];
    }
    void Guide(int top,string caption,string url){
        var link=new LinkLabel{Text=caption,AutoSize=false,Bounds=new Rectangle(3,top,514,32),LinkColor=Color.FromArgb(22,87,166)};
        link.LinkClicked+=(s,e)=>{
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception){googleStatus.Text=ui["BrowserError"];}
        };
        listPanel.Controls.Add(link);
    }
    void Populate(){
        float zoom=Math.Max(1f,listPanel.Width/535f);
        listPanel.SuspendLayout();
        while(listPanel.Controls.Count>0)listPanel.Controls[0].Dispose();
        refresh.Enabled=forget.Enabled=account!=null;
        login.Text=account==null?ui["SignInGoogle"]:ui["SignInAgain"];
        if(account==null){
            googleStatus.Text=ui["OAuthFileHelp"];
            Guide(1,ui["OAuthStepApi"],"https://console.cloud.google.com/apis/library/calendar-json.googleapis.com");
            Guide(36,ui["OAuthStepPlatform"],"https://console.cloud.google.com/auth/branding");
            Guide(71,ui["OAuthStepAudience"],"https://console.cloud.google.com/auth/audience");
            Guide(106,ui["OAuthStepClient"],"https://console.cloud.google.com/auth/clients");
            listPanel.Controls.Add(new Label{Bounds=new Rectangle(3,141,518,52),Text=ui["OAuthSignInHelp"]});
        }else{
            googleStatus.Text=account.Calendars.Length==0?ui["NoReadableCalendars"]:ui["SelectCalendarColors"];
            int y=0;
            foreach(var item in account.Calendars){
                var choice=item;
                var box=new CheckBox{Checked=item.Selected,Text=item.Name,UseMnemonic=false,AutoEllipsis=true,Bounds=new Rectangle(5,y,408,37)};
                var swatch=new Button{AccessibleName=ui.Format("CalendarColor",item.Name),BackColor=item.Color,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(425,y+3,77,30)};
                box.CheckedChanged+=(s,e)=>{choice.Selected=box.Checked;if(box.Checked)useGoogle.Checked=true;};
                swatch.Click+=(s,e)=>{
                    using(var picker=new ColorDialog{FullOpen=true,Color=choice.Color}){
                        if(picker.ShowDialog(this)!=DialogResult.OK)return;
                        choice.RGB=picker.Color.ToArgb()&0xffffff;
                        swatch.BackColor=choice.Color;
                    }
                };
                listPanel.Controls.Add(box);listPanel.Controls.Add(swatch);
                y+=41;
            }
        }
        if(zoom>1)foreach(Control c in listPanel.Controls)c.Scale(new SizeF(zoom,zoom));
        listPanel.ResumeLayout();
    }
    async void Connect(bool signIn){
        if(googleBusy)return;
        var next=account;
        if(signIn && (account==null || MessageBox.Show(this,ui["ReuseOAuthPrompt"],ui["GoogleSignIn"],MessageBoxButtons.YesNo)==DialogResult.No)){
            using(var dialog=new OpenFileDialog{Title=ui["ChooseOAuthFile"],Filter="Google OAuth (*.json)|*.json"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{next=GoogleAccount.Import(File.ReadAllText(dialog.FileName));}
                catch(Exception){googleStatus.Text=ui["InvalidOAuthFile"];return;}
            }
        }
        if(next==null)return;
        // Stage refreshed credentials separately until login and list retrieval both succeed.
        next=JsonConvert.DeserializeObject<GoogleAccount>(JsonConvert.SerializeObject(next));
        if(signIn)next.Refresh=null;
        googleBusy=true;
        login.Enabled=refresh.Enabled=forget.Enabled=save.Enabled=listPanel.Enabled=false;
        googleStatus.Text=signIn?ui["FinishBrowserSignIn"]:ui["LoadingCalendars"];
        bool pinned=TopMost;TopMost=false;
        googleRequest=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        try{
            await next.LoadList(signIn,googleRequest.Token);
            if(IsDisposed)return;
            account=next;
            Populate();
            useGoogle.Checked=useCalendar.Checked=widgets[1].Checked=true;
        }catch(Exception ex){
            if(!IsDisposed){
                if(ex is OperationCanceledException)googleStatus.Text=ui["SignInTimeout"];
                else if(ex is Google.GoogleApiException)googleStatus.Text=ui["GoogleApiError"];
                else if(ex is TokenResponseException)googleStatus.Text=ui["GoogleTokenError"];
                else googleStatus.Text=ui["SignInFailed"];
            }
        }finally{
            googleRequest.Dispose();googleRequest=null;
            googleBusy=false;
            if(!IsDisposed){
                TopMost=pinned;Activate();
                login.Enabled=save.Enabled=listPanel.Enabled=true;
                refresh.Enabled=forget.Enabled=account!=null;
            }
        }
    }
}








