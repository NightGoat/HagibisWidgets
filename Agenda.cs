using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

sealed class Agenda {
    public DateTime Start,End;
    public string Title,Uid;
    public CalendarChoice Source;
    public bool AllDay;
    public static bool Valid(string link){
        Uri u;
        return Uri.TryCreate(link,UriKind.Absolute,out u) && u.Scheme=="https" &&
            u.Host=="calendar.google.com" && u.IsDefaultPort && u.UserInfo=="" &&
            u.AbsolutePath.StartsWith("/calendar/ical/",StringComparison.Ordinal) &&
            u.AbsolutePath.EndsWith(".ics",StringComparison.OrdinalIgnoreCase);
    }
    public static string Protect(string link){
        return link==""?"":Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(link),null,DataProtectionScope.CurrentUser));
    }
    public static string Unlock(string key){
        if(String.IsNullOrEmpty(key))return "";
        try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(key),null,DataProtectionScope.CurrentUser));}
        catch(Exception){return "";}
    }
    public static Agenda[] Fetch(string link,DateTime day,bool includeTomorrow=false,Ui ui=null,
        CancellationToken cancel=default(CancellationToken)){
        cancel.ThrowIfCancellationRequested();
        if(!Valid(link))throw new FormatException();
        var request=(HttpWebRequest)WebRequest.Create(link);
        request.AllowAutoRedirect=false;
        request.Timeout=request.ReadWriteTimeout=15000;
        request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        using(cancel.Register(request.Abort))
        using(var response=(HttpWebResponse)request.GetResponse())
        using(var stream=response.GetResponseStream())
        using(var data=new MemoryStream()){
            if(response.StatusCode!=HttpStatusCode.OK)throw new IOException();
            byte[] buf=new byte[32768];
            int n;
            while((n=stream.Read(buf,0,buf.Length))>0){
                cancel.ThrowIfCancellationRequested();
                if(data.Length+n>32*1024*1024)throw new IOException();
                data.Write(buf,0,n);
            }
            var text=Encoding.UTF8.GetString(data.ToArray());
            var today=Parse(text,day,ui,cancel);
            return includeTomorrow && today.Length==0?Parse(text,day.AddDays(1),ui,cancel):today;
        }
    }
    static DateTime Local(CalDateTime d){
        return !d.HasTime || d.IsFloating ? d.Value : d.AsUtc.ToLocalTime();
    }
    public static Agenda[] Parse(string text,DateTime day,Ui ui=null,CancellationToken cancel=default(CancellationToken)){
        cancel.ThrowIfCancellationRequested();
        if(!text.Contains("BEGIN:VCALENDAR") || !text.Contains("END:VCALENDAR"))throw new FormatException();
        var calendar=Calendar.Load(text);
        string untitled=(ui??Ui.Resolve("auto"))["Untitled"];
        var items=new List<Agenda>();
        var next=day.AddDays(1);
        // Include a margin for date-only and floating times. Filter in the PC's local zone.
        var from=new CalDateTime(day.AddDays(-1).ToUniversalTime());
        var until=new CalDateTime(next.AddDays(1).ToUniversalTime());
        foreach(var occ in calendar.GetOccurrences<CalendarEvent>(from).TakeWhileBefore(until)){
            cancel.ThrowIfCancellationRequested();
            var ev=occ.Source as CalendarEvent;
            if(ev==null || String.Equals(ev.Status,"CANCELLED",StringComparison.OrdinalIgnoreCase))continue;
            var start=Local(occ.Period.StartTime);
            var end=Local(occ.Period.EffectiveEndTime??occ.Period.StartTime);
            if(start>=next || (start<day && end<=day))continue;
            string title=String.IsNullOrWhiteSpace(ev.Summary)?untitled:ev.Summary.Replace('\n',' ').Replace('\r',' ').Trim();
            items.Add(new Agenda{Start=start,End=end,Title=title,AllDay=!occ.Period.StartTime.HasTime});
        }
        return items.OrderBy(x=>x.Start).ToArray();
    }
}

partial class Dashboard {
    Agenda[] entries=new Agenda[0];
    DateTime agendaDate,refreshAt;
    readonly RetryDelay agendaRetry=new RetryDelay();
    bool loginWarning;
    CancellationTokenSource agendaRequest;
    void ConfigureAgenda(Options next){
        if(options.Enabled[1]==next.Enabled[1] && options.UseCalendar==next.UseCalendar &&
           options.UseGoogle==next.UseGoogle && options.Language==next.Language &&
           (next.UseGoogle?options.GoogleKey==next.GoogleKey:options.CalendarKey==next.CalendarKey))return;
        agendaRequest?.Cancel();
        agendaRetry.Reset();
        entries=new Agenda[0];agendaPage=0;tomorrow=calendarError=loginWarning=false;
        refreshAt=DateTime.MinValue;
    }
    bool tomorrow,calendarError;
    int agendaPage;
    Rectangle agendaBounds;
    bool HasCalendar {get{return options.Enabled[1] && options.UseCalendar && !String.IsNullOrEmpty(options.UseGoogle?options.GoogleKey:options.CalendarKey);}}
    void NextPage(System.Windows.Forms.MouseEventArgs e){
        if(e.Button!=System.Windows.Forms.MouseButtons.Left || entries.Length<=3)return;
        float scale=Math.Min(ClientSize.Width/960f,ClientSize.Height/640f);
        if(!agendaBounds.Contains((int)((e.X-ClientSize.Width/2f)/scale+480),(int)((e.Y-ClientSize.Height/2f)/scale+320)))return;
        agendaPage=(agendaPage+1)%((entries.Length+2)/3);
        Redraw(BoardPart.Date);
    }
    async void SyncAgenda(){
        if(!HasCalendar || agendaRequest!=null)return;
        var requested=options;
        var language=ui;
        var day=DateTime.Today;
        var request=new CancellationTokenSource();
        agendaRequest=request;
        try{
            Agenda[] results;
            if(requested.UseGoogle){
                var account=GoogleAccount.Open(requested.GoogleKey);
                if(account==null)throw new InvalidOperationException();
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(request.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    results=await account.Today(day,timeout.Token,language);
                    timeout.Token.ThrowIfCancellationRequested();
                    if(results.Length==0)results=await account.Today(day.AddDays(1),timeout.Token,language);
                }
            }else results=await Task.Run(()=>Agenda.Fetch(Agenda.Unlock(requested.CalendarKey),day,true,language,request.Token),request.Token);
            if(IsDisposed || request.IsCancellationRequested || day!=DateTime.Today)return;
            loginWarning=false;
            agendaRetry.Reset();
            entries=results;agendaDate=day;refreshAt=DateTime.UtcNow.AddMinutes(5);
            tomorrow=results.Length>0 && results.All(e=>e.Start>=day.AddDays(1));
            calendarError=false;
            if(agendaPage*3>=results.Length)agendaPage=0;
        }catch(Exception ex){
            if(!IsDisposed && !request.IsCancellationRequested && day==DateTime.Today){
                if(requested.UseGoogle && !loginWarning && tray!=null &&
                    (ex is Google.Apis.Auth.OAuth2.Responses.TokenResponseException || ex is InvalidOperationException ||
                    ex is Google.GoogleApiException apiError && apiError.HttpStatusCode==HttpStatusCode.Unauthorized)){
                    loginWarning=true;
                    tray.ShowBalloonTip(7000,ui["GoogleCalendar"],ui["GoogleReconnect"],System.Windows.Forms.ToolTipIcon.Warning);
                }
                calendarError=true;
                refreshAt=DateTime.UtcNow+agendaRetry.Next();
            }
        }finally{
            agendaRequest=null;
            bool canceled=request.IsCancellationRequested;
            request.Dispose();
            if(!IsDisposed && !canceled)Redraw(BoardPart.Date);
        }
    }
    void AdvanceAgenda(DateTime day){
        if(!HasCalendar)return;
        if(agendaDate!=day){
            entries=new Agenda[0];agendaDate=day;refreshAt=DateTime.MinValue;
            agendaPage=0;tomorrow=calendarError=false;
        }
        if(!connection.Down && agendaRequest==null && DateTime.UtcNow>=refreshAt)SyncAgenda();
    }
    bool AgendaChanged(DateTime before,DateTime now){
        if(entries.Length==1)
            return (entries[0].End<=before)!=(entries[0].End<=now) ||
                SingleStatus(entries[0],before,tomorrow,calendarError)!=SingleStatus(entries[0],now,tomorrow,calendarError);
        return entries.Any(entry=>(entry.End<=before)!=(entry.End<=now));
    }
    string SingleStatus(Agenda a,DateTime now,bool nextDay,bool error){
        if(error)return ui["Offline"];
        if(nextDay)return ui["Tomorrow"];
        if(a.End<=now)return ui["Ended"];
        if(a.AllDay)return ui["Today"];
        if(a.Start<=now)return ui["Now"];
        int minutes=(int)Math.Ceiling((a.Start-now).TotalMinutes);
        if(minutes<60)return ui.Format("InMinutes",minutes);
        return minutes%60==0?ui.Format("InHours",minutes/60):ui.Format("InHoursMinutes",minutes/60,minutes%60);
    }
    void DrawSingle(Graphics g,Agenda a,DateTime now,float x,float width,float height){
        bool past=a.End<=now;
        Color fg=past?Color.FromArgb(179,179,184):Ink;
        Box(g,past?Edge:Paper,x,0,width,height,39);
        if(past)Box(g,Ink,x+3,3,width-6,height-6,36);
        var dot=past?Color.Gray:a.Source==null?Blue:a.Source.Color;
        if(dot.GetBrightness()>.85)Oval(g,Edge,x+37,44,13,13);
        Oval(g,dot,x+37,44,11,11);
        string time=a.AllDay?ui["AllDay"]:a.Start.ToString("HH:mm");
        if(!a.AllDay && a.End>a.Start && a.End.Date==a.Start.Date)
            time+=" – "+a.End.ToString("HH:mm");
        Label(g,time,fg,x+61,30,width-85,28,false,-1,true);
        var secondary=past?Color.Gray:Color.FromArgb(78,78,82);
        Label(g,SingleStatus(a,now,tomorrow,calendarError),secondary,x+27,height-56,width-54,25,false,-1,true);
        using(var brush=new SolidBrush(fg))
        using(var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,
            FormatFlags=StringFormatFlags.LineLimit,LineAlignment=StringAlignment.Center}){
            var area=new RectangleF(x+18,75,width-36,height-148);
            var words=a.Title.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            for(int size=64;size>=30;size-=2){
                using(var font=new Font("Arial",size,GraphicsUnit.Pixel)){
                    if(size>30 && (g.MeasureString(a.Title,font,(int)area.Width).Height>Math.Min(area.Height,3.2f*font.GetHeight(g)) ||
                        words.Any(word=>g.MeasureString(word,font).Width>area.Width)))continue;
                    g.DrawString(a.Title,font,brush,area,format);
                    break;
                }
            }
        }
    }
    void DrawWideDate(Graphics g,DateTime now,string month,Color fg,float w,float h){
        using(var strong=new FontFamily("Segoe UI Semibold"))
        using(var regular=new FontFamily("Segoe UI"))
        using(var number=new GraphicsPath())
        using(var upper=new GraphicsPath())
        using(var lower=new GraphicsPath())
        using(var brush=new SolidBrush(fg)){
            number.AddString(now.Day.ToString(),strong,0,220,Point.Empty,StringFormat.GenericTypographic);
            upper.AddString(month,strong,0,58,Point.Empty,StringFormat.GenericTypographic);
            lower.AddString(now.ToString("dddd",ui.Culture),regular,0,58,Point.Empty,StringFormat.GenericTypographic);
            var n=number.GetBounds();
            var a=upper.GetBounds();
            var b=lower.GetBounds();
            // Center visible glyphs as a group, excluding font side bearings.
            const float gap=38;
            float k=Math.Min(1,206/n.Width);
            float textWidth=Math.Max(a.Width,b.Width);
            float s=Math.Min(1,(w-84-n.Width*k-gap)/textWidth);
            float x=(w-n.Width*k-gap-textWidth*s)/2;
            float spread=(a.Height+b.Height)*s+27;
            DrawDatePart(g,number,brush,n,x,(h-n.Height*k)/2,k);
            x+=n.Width*k+gap;
            DrawDatePart(g,upper,brush,a,x,(h-spread)/2,s);
            DrawDatePart(g,lower,brush,b,x,(h+spread)/2-b.Height*s,s);
        }
    }
    static void DrawDatePart(Graphics g,GraphicsPath path,Brush brush,RectangleF bounds,float x,float y,float scale){
        using(var m=new Matrix(scale,0,0,scale,x-bounds.Left*scale,y-bounds.Top*scale)){
            path.Transform(m);
            g.FillPath(brush,path);
        }
    }
    void DrawAgenda(Graphics g,DateTime now,Rectangle r){
        agendaBounds=r;
        var state=g.Save();
        g.TranslateTransform(r.X,r.Y);
        float scale=Math.Min(r.Width/560f,r.Height/326f);
        g.ScaleTransform(scale,scale);
        float w=r.Width/scale,h=r.Height/scale;
        float dateWidth=196, x=dateWidth+12, width=w-x;
        var culture=ui.Culture;
        var muted=Color.FromArgb(193,193,196);
        var dateColor=options.Tint(1);
        var fg=Contrast(dateColor);
        string month=culture.DateTimeFormat.MonthGenitiveNames[now.Month-1];
        if(!connection.Active && entries.Length==0 && !calendarError && refreshAt!=DateTime.MinValue){
            Box(g,dateColor,0,0,w,h,48);
            DrawWideDate(g,now,month,fg,w,h);
            g.Restore(state);return;
        }
        Box(g,dateColor,0,0,dateWidth,h,39);
        Label(g,culture.TextInfo.ToTitleCase(now.ToString("ddd",culture)),fg,21,26,dateWidth-42,54,false,-1,true,true);
        Label(g,now.Day.ToString(),fg,21,h/2-63,dateWidth-42,126,false,-1,true,true);
        Label(g,month,fg,21,h-64,dateWidth-42,35,false,-1,true,true);

        if(connection.Active){
            DrawConnection(g,x,width,h);
            g.Restore(state);return;
        }
        var rows=entries.OrderBy(e=>e.End<=now?2:e.AllDay?1:0).ThenBy(e=>e.Start).ToArray();
        int count=Math.Min(3,rows.Length-agendaPage*3);
        if(count<=0){
            Box(g,Edge,x,0,width,h,36);Box(g,Ink,x+3,3,width-6,h-6,33);
            string message=calendarError?ui["Offline"]:refreshAt==DateTime.MinValue?ui["Loading"]:ui["NoEvents"];
            Label(g,message,muted,x+24,h/2-20,width-48,40,false,0,true);
            g.Restore(state);return;
        }
        if(rows.Length==1){
            DrawSingle(g,rows[0],now,x,width,h);
            g.Restore(state);return;
        }
        float cardH=(h-(count-1)*13)/count;
        for(int i=0;i<count;i++){
            int index=agendaPage*3+i;
            var a=rows[index];
            bool past=a.End<=now;
            bool highlight=index==0 && !past;
            float y=i*(cardH+13);
            Box(g,highlight?Paper:Edge,x,y,width,cardH,32);
            if(!highlight)Box(g,Ink,x+3,y+3,width-6,cardH-6,29);
            Color dot=past?Color.Gray:a.Source==null?Blue:a.Source.Color;
            float top=y+(cardH>200?34:16);
            float timeH=cardH>200?48:24;
            if(Math.Abs(dot.GetBrightness()-(highlight?1:0))<.2f)
                Oval(g,highlight?Ink:Paper,x+33,top+timeH/2,11,11);
            Oval(g,dot,x+33,top+timeH/2,9,9);
            string time=a.AllDay?ui["AllDay"]:a.Start.Date<now.Date?ui["SinceYesterday"]:a.Start.ToString("HH:mm");
            var tag=calendarError?ui["Offline"]:tomorrow?ui["Tomorrow"]:"";
            if(i==0 && rows.Length>3)tag=(tag+"  "+(agendaPage+1)+"/"+((rows.Length+2)/3)).Trim();
            var secondary=highlight?Ink:muted;
            Label(g,time,secondary,x+53,top,width-77-(tag==""?0:160),timeH,false,-1,true);
            if(tag!="")Label(g,tag,secondary,x+width-159,top+(timeH-23)/2,135,23,false,1,true);
            float titleY=top+timeH+5;
            float size=cardH>200?40:35;
            if(cardH<140){
                using(var measure=new Font("Arial",size,GraphicsUnit.Pixel)){
                    float length=g.MeasureString(a.Title,measure).Width;
                    if(length>width-39)size=Math.Max(27,size*(width-41)/length);
                }
            }
            using(var font=new Font("Arial",size,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(past?Color.Gray:highlight?Ink:Paper))
            using(var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit}){
                g.DrawString(a.Title,font,brush,new RectangleF(x+20,titleY+(cardH<140?(35-size)/2:0),width-39,y+cardH-titleY-7),format);
            }
        }
        g.Restore(state);
    }
}




