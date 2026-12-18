using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using Playback=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Auth.OAuth2.Flows;
class AgendaTest {
 static void Check(bool value,string label){if(!value)throw new Exception(label);}
 sealed class WeatherEndpoint:HttpMessageHandler {
  public string RetryAfter;
  public HttpResponseMessage Reply;
  public CancellationToken Token;
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel){
   Token=cancel;
   if(Reply!=null)return Reply;
   if(RetryAfter==null)await Task.Delay(Timeout.Infinite,cancel).ConfigureAwait(false);
   var response=new HttpResponseMessage((HttpStatusCode)429);
   response.Headers.TryAddWithoutValidation("Retry-After",RetryAfter);
   return response;
  }
 }
 static void VerifyNetworkControls(){
  const string url="https://api.open-meteo.com/v1/forecast";
  using(var transport=new HttpClient(new WeatherEndpoint{Reply=new HttpResponseMessage(HttpStatusCode.OK){
   Content=new StringContent("{\"current\":{}}")
  }})){
   Check(OpenMeteo.Get(transport,url,CancellationToken.None).GetAwaiter().GetResult()=="{\"current\":{}}",
    "successful weather response");
  }
  using(var transport=new HttpClient(new WeatherEndpoint{Reply=new HttpResponseMessage(HttpStatusCode.OK){
   Content=new StringContent(new string('x',256*1024+1))
  }})){
   try{
    OpenMeteo.Get(transport,url,CancellationToken.None).GetAwaiter().GetResult();
    throw new Exception("oversized weather response accepted");
   }catch(HttpRequestException){}
  }
  var now=DateTime.UtcNow;
  var date=now.Date.AddDays(1);
  foreach(var header in new[]{"1800",date.ToString("R")}){
   using(var transport=new HttpClient(new WeatherEndpoint{RetryAfter=header})){
    try{
     OpenMeteo.Get(transport,url,CancellationToken.None).GetAwaiter().GetResult();
     throw new Exception("expected weather rate limit");
    }catch(OpenMeteo.RateLimited ex){
     Check(header=="1800"?ex.RetryAt>=now.AddMinutes(30):ex.RetryAt==date,"Retry-After deadline");
     Dashboard.TestNetworkControls(ex.RetryAt);
    }
   }
  }
  var endpoint=new WeatherEndpoint();
  using(var transport=new HttpClient(endpoint))
  using(var cancel=new CancellationTokenSource()){
   var pending=OpenMeteo.Get(transport,url,cancel.Token);
   cancel.Cancel();
   try{pending.GetAwaiter().GetResult();throw new Exception("expected weather cancellation");}
   catch(OperationCanceledException){Check(endpoint.Token.IsCancellationRequested,"transport cancellation");}
   try{
    Agenda.Fetch("https://calendar.google.com/calendar/ical/example/basic.ics",DateTime.Today,cancel:cancel.Token);
    throw new Exception("expected iCal cancellation");
   }catch(OperationCanceledException){}
  }
 }
 sealed class TestEndpoint:HttpMessageHandler {
  public int Code;
  public string Reply;
  public bool Sent;
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel){
   Check(req.Method==HttpMethod.Post && req.RequestUri.AbsoluteUri=="https://oauth2.googleapis.com/revoke","fixed endpoint");
   Check(req.Content.Headers.ContentType.MediaType=="application/x-www-form-urlencoded","form");
   Check(await req.Content.ReadAsStringAsync()=="token=fake%2B%2F%26%3D","encoding");
   Sent=true;
   if(Code==0)throw new HttpRequestException();
   return new HttpResponseMessage((HttpStatusCode)Code){Content=new StringContent(Reply??"")};
  }
 }
 static void VerifyRevocation(){
  var acct=new GoogleAccount{Refresh="fake+/&="};
  foreach(int code in new[]{200,302,400,403,429,500,0}){
   var endpoint=new TestEndpoint{Code=code,Reply="{\"error\":\"invalid_request\"}"};
   try{
    var status=acct.RevokeAsync(endpoint).GetAwaiter().GetResult();
    Check((status==GoogleAccount.Revocation.Confirmed)==(code==200),"revoke response");
   }catch(HttpRequestException){Check(code==0,"offline only");}
   Check(endpoint.Sent && acct.Refresh=="fake+/&=","retry");
  }
  var bad=new TestEndpoint{Code=400,Reply="{\"error\":\"invalid_token\"}"};
  Check(acct.RevokeAsync(bad).GetAwaiter().GetResult()==GoogleAccount.Revocation.InvalidToken,"invalid token");
  var field=typeof(Options).GetField("file",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
  var old=field.GetValue(null);
  var testFile=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
  try{
   field.SetValue(null,testFile);
   var stored=new Options{UseGoogle=true,UseCalendar=true,GoogleKey=acct.Seal(),Interval=47,CalendarKey=Agenda.Protect("test-ical")};
   stored.Save(null);
   Options applied=null;
   using(var form=new Preferences(stored,x=>applied=x)){
    typeof(Preferences).GetMethod("ClearGoogle",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
       .Invoke(form,new object[]{GoogleAccount.Revocation.Confirmed});
   }
   var disk=Options.Load();
   Check(applied!=null&&!applied.UseGoogle&&!applied.UseCalendar&&applied.GoogleKey=="","logout applied");
   Check(!disk.UseGoogle&&!disk.UseCalendar&&disk.GoogleKey==""&&disk.Interval==47&&disk.CalendarKey==stored.CalendarKey,"persist only logout");
   stored.UseGoogle=false;
   Check(stored.WithoutGoogle().UseCalendar,"keep iCal");
  }finally{field.SetValue(null,old);File.Delete(testFile);}
  Console.WriteLine("Simulated revocation, offline, invalid token, local logout and iCal OK");
 }
 static string Event(string name,string times){
  return "BEGIN:VEVENT\nUID:"+name+"\nDTSTAMP:20261010T010000Z\nSUMMARY:"+name+"\n"+times+"\nEND:VEVENT\n";
 }
 [STAThread] static int Main(string[] args){
 try{
  Application.EnableVisualStyles();
  var retryDelay=new RetryDelay();
  foreach(int minutes in new[]{1,2,4,8,15,15})
   Check(retryDelay.Next()==TimeSpan.FromMinutes(minutes),"bounded network retry");
  retryDelay.Reset();
  Check(retryDelay.Next()==TimeSpan.FromMinutes(1),"network retry resets after success");
  if(args.Contains("--weather")){
   Dashboard.TestWeather();
   return 0;
  }
  if(args.Contains("--sensor-settings")){
   var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
   var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
   typeof(Options).GetField("file",flags).SetValue(null,file);
   typeof(Options).GetField("link",flags).SetValue(null,file+".lnk");
   foreach(string lang in new[]{"ru","en","sv"})
   using(var form=new Preferences(new Options{Language=lang},o=>{})){
    form.ShowInTaskbar=false;form.Location=new Point(-16000,-16000);form.Show();
    var tabs=form.Controls.OfType<TabControl>().Single();
    tabs.SelectedIndex=tabs.TabCount-1;
    var controls=tabs.SelectedTab.Controls;
    form.ShowSensors(48,37,"SensorAvailable");
    Check(controls.OfType<Label>().Any(x=>x.Text=="48 °C"),"CPU reading");
    Check(controls.OfType<Label>().Any(x=>x.Text=="37 °C"),"GPU reading");
    Application.DoEvents();
    using(var b=new Bitmap(form.Width,form.Height)){
     form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save("sensors-"+lang+".png");
    }
    foreach(var field in controls.OfType<NumericUpDown>())field.Value=78;
    form.Controls.OfType<Button>().Single(x=>x.Text==Ui.Resolve(lang)["Save"]).PerformClick();
    var restored=Options.Load();
    Check(restored.CpuAlert==78 && restored.GpuAlert==78,"save sensors");
   }
   File.Delete(file);
   Console.WriteLine("Sensor settings OK");return 0;
  }
  var net=new ConnectionAlert();
  net.Observe(false,0);net.Observe(false,4999);
  Check(!net.Active,"debounce");
  net.Observe(true,5000);
  Check(!net.Active,"short outage");
  net.Observe(false,6000);net.Observe(false,11000);
  Check(net.Down && net.Duration(11000)=="00:05","offline");
  net.Observe(true,12000);net.Observe(true,13000);
  Check(!net.Down && net.Active && !net.Expire(14999) && net.Expire(15000) && !net.Active,"three seconds");
  var heat=new HeatAlert();
  heat.Observe(95,40,0);heat.Observe(96,85,9999);
  Check(heat.Device==null && heat.Observe(96,85,10000) && heat.Device=="CPU","cpu delay");
  heat.Observe(91,86,19000);
  Check(heat.Device=="CPU","hysteresis");
  heat.Observe(89,86,20000);
  Check(heat.Device=="GPU","gpu alert");
  heat.Observe(0,0,21000);
  Check(heat.Device==null,"missing sensors");
  if(args.Contains("--alerts")){
   Dashboard.TestAlerts();
   var sensors=new TemperatureReader().Read();
   Console.WriteLine("Alerts OK. CPU {0}, GPU {1}, Online {2}",sensors.Cpu,sensors.Gpu,Dashboard.Online());
   return 0;
  }
  if(args.Contains("--spotify-probe")){
   using(var limit=new CancellationTokenSource(5000)){
    var playing=Task.Run(()=>new SpotifyReader().Read(null,limit.Token)).GetAwaiter().GetResult();
    Console.WriteLine("Media session API OK, active Spotify: "+(playing!=null));
    playing?.Art?.Dispose();
   }
   return 0;
  }
  Check(SpotifyReader.Active("Spotify.exe",Playback.Playing)&&SpotifyReader.Active("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify",Playback.Playing),"Spotify app");
  Check(!SpotifyReader.Active("Spotify.exe",Playback.Paused)&&!SpotifyReader.Active("Spotify.exe",Playback.Stopped)&&!SpotifyReader.Active("chrome.exe",Playback.Playing),"pause and other players");
  Check(Track.Elapsed(45,5,1,100)==50 && Track.Elapsed(95,10,1,100)==100,"timeline");

  var day=new DateTime(2026,12,17);
  string feed="BEGIN:VCALENDAR\nVERSION:2.0\nPRODID:-//test//EN\n"+
   Event("Весь день","DTSTART;VALUE=DATE:20261217\nDTEND;VALUE=DATE:20261218")+
   Event("Ежедневная встреча команды","DTSTART;TZID=Europe/Stockholm:20261216T143000\nDTEND;TZID=Europe/Stockholm:20261216T150000\nRRULE:FREQ=DAILY;COUNT=2")+
   Event("Ужин","DTSTART:20261217T180000Z\nDTEND:20261217T183000Z")+
   Event("Отмена","DTSTART:20261217T140000Z\nDTEND:20261217T150000Z\nSTATUS:CANCELLED")+
   Event("Пропуск","DTSTART:20261216T140000Z\nDTEND:20261216T150000Z\nRRULE:FREQ=DAILY;COUNT=2\nEXDATE:20261217T140000Z")+
   "END:VCALENDAR\n";
  var rows=Agenda.Parse(feed,day);
  foreach(var x in rows)Console.WriteLine(x.Title+" "+x.Start+" "+x.End);
  Check(rows.Length==3 && rows[0].AllDay && rows[1].Start.Hour==14 && rows[2].Start.Hour==19,"events");
  Check(Agenda.Parse(feed,day.AddDays(1)).Length==0,"empty");
  string link="https://calendar.google.com/calendar/ical/example/private-test/basic.ics";
  Check(Agenda.Valid(link) && !Agenda.Valid("http://example.org") && Agenda.Unlock(Agenda.Protect(link))==link,"link");
  if(args.Contains("--online")){
    System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
    var holidays=Agenda.Fetch("https://calendar.google.com/calendar/ical/en.swedish%23holiday%40group.v.calendar.google.com/public/basic.ics",new DateTime(2026,12,25));
    Console.WriteLine("Swedish holidays on Christmas: "+holidays.Length);
    Check(holidays.Length>0,"public calendar");
  }
  var account=GoogleAccount.Import("{\"installed\":{\"client_id\":\"test.apps.googleusercontent.com\",\"client_secret\":\"local-test\"}}");
  using(var flow=account.Flow()){
   string verifier;
   var request=((IPkceAuthorizationCodeFlow)flow).CreateAuthorizationCodeRequest("http://127.0.0.1:8080/",out verifier);
   var url=request.Build().ToString();
   Check(!String.IsNullOrEmpty(verifier)&&url.Contains("code_challenge")&&url.Contains("calendar.calendarlist.readonly")&&url.Contains("calendar.events.readonly")&&url.Contains("offline")&&flow.DataStore==null,"oauth");
  }
  var choices=GoogleAccount.Choices(new[]{
   new CalendarListEntry{Id="1",Primary=true,Summary="Личный",BackgroundColor="#F99543"},
   new CalendarListEntry{Id="2",Summary="Семья",AccessRole="reader",BackgroundColor="#F99543"},
   new CalendarListEntry{Id="3",Summary="Работа",AccessRole="reader",BackgroundColor="#c388ff"},
   new CalendarListEntry{Id="4",AccessRole="freeBusyReader"}},account.Calendars);
  Check(choices.Length==3 && choices[0].Selected && choices[1].RGB!=choices[0].RGB,"list");
  choices[1].Selected=true;account.Calendars=choices;account.Refresh="test-placeholder";
  var secret=account.Seal();
  Check(!secret.Contains("test-placeholder")&&GoogleAccount.Open(secret).Calendars[1].Selected,"encrypted account");
  VerifyRevocation();
  VerifyNetworkControls();
  Dashboard.TestSong();
  var e1=new Event{ICalUID="event",Start=new EventDateTime{Date="2026-12-17"},End=new EventDateTime{Date="2026-12-18"}};
  var a=GoogleAccount.ConvertEvent(e1,choices[0],day,Ui.Resolve("ru"));
  var b1=GoogleAccount.ConvertEvent(e1,choices[1],day);
  Check(a.AllDay&&a.Title=="Занято"&&GoogleAccount.Merge(new[]{a,b1}).Length==1,"merge");
  e1.Start=new EventDateTime{DateTimeRaw="2026-12-17T17:00:00Z"};
  Check(GoogleAccount.ConvertEvent(e1,choices[1],day).Start.Hour==18,"timezone");
  e1.Status="cancelled";Check(GoogleAccount.ConvertEvent(e1,choices[1],day)==null,"cancelled");
  for(int j=0;j<3;j++)rows[j].Source=choices[j];
  Console.WriteLine("Google PKCE, read scopes, color selection, encryption, conversion and merge OK");
  Dashboard.TestRender(rows);
  Dashboard.TestCalendarNavigation();
  Dashboard.TestBoardRepaint();
  foreach(var connected in new[]{true,false})
  using(var form=new Preferences(new Options{UseGoogle=connected,GoogleKey=connected?secret:""},x=>{})){
    form.ShowInTaskbar=false;form.Location=new Point(-16000,-16000);form.Show();
    var tabs=form.Controls.OfType<TabControl>().First();tabs.SelectedIndex=connected?6:0;Application.DoEvents();
    using(var b=new Bitmap(form.Width,form.Height)){
      form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(connected?"google-list.png":"calendar-tab.png");
    }
  }
  PhotoTest.Run();
  SettingsTest.Run();
  Console.WriteLine("OK");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
partial class Dashboard {
 public static void TestNetworkControls(DateTime retryAt){
  using(var weather=new CancellationTokenSource())
  using(var calendar=new CancellationTokenSource())
  using(var board=new Dashboard()){
   board.Configure(new Options{UseCalendar=true,CalendarKey="test"});
   board.weatherRequest=weather;
   board.agendaRequest=calendar;
   board.weatherRetryAfter=retryAt;
   var disabled=new Options();
   disabled.Enabled[2]=false;
   board.Configure(disabled);
   if(!weather.IsCancellationRequested || !calendar.IsCancellationRequested)
    throw new Exception("Disabling a widget must cancel its request");
   board.weatherRequest=null;
   board.agendaRequest=null;
   board.RefreshWeather();
   if(board.weatherRequest!=null)throw new Exception("Disabled weather started a manual refresh");
   board.Configure(new Options{Lat=1});
   board.RefreshWeather();
   if(board.weatherRequest!=null)throw new Exception("Manual refresh ignored Retry-After after changing settings");
  }
 }
 public static void TestWeather(){
  var now=new DateTime(2026,12,17,19,6,0,DateTimeKind.Local);
  long start=new DateTimeOffset(now).ToUnixTimeSeconds();
  var data=new Outlook{
   time=Enumerable.Range(0,12).Select(i=>start+900*i).ToArray(),
   precipitation=new double?[]{0,.12,1.3,.04,0,0,0,0,0,0,0,0}
  };
  using(var d=new Dashboard())
  using(var bmp=new Bitmap(864,576))
  using(var g=Graphics.FromImage(bmp)){
   d.options=new Options();
   d.ui=Ui.Resolve("ru");
   g.Clear(Color.Black);
   g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
   int col=0;
   foreach(int code in new[]{61,71,95}){
    data.weather_code=new int?[]{3,code,code,code,3,3,3,3,3,3,3,3};
    d.weather=new Forecast{outlook=data,temperature_2m=code==71?-2:8};
    string kind=code==61?"Rain":code==71?"Snow":"Storm";
    if(data.Event(start,out int m,out bool wet)!=kind || wet || m!=15 ||
       data.Event(start+900,out m,out wet)!=kind || !wet || m!=45 ||
       data.Event(start+2100,out m,out wet)!=kind || !wet || m!=25 ||
       data.Event(start+3600,out m,out wet)!=null)throw new Exception(kind);
    for(int row=0;row<2;row++)
     d.Tile(g,now.AddMinutes(row*35),2,new Rectangle(7+col*288,7+row*288,274,274));
    col++;
   }
   bmp.Save("weather-test.png",System.Drawing.Imaging.ImageFormat.Png);
   data.weather_code=Enumerable.Repeat<int?>(85,12).ToArray();
   if(data.Event(start,out int left,out bool active)!="Snow" || !active || left!=0)
    throw new Exception("Open-ended snow");
   data.weather_code[0]=null;
   if(data.Event(start,out left,out active)!=null)throw new Exception("Missing forecast");
   d.TestCurrentWeather(g,now);
  }
 }
 void TestCurrentWeather(Graphics g,DateTime now){
  var bounds=new Rectangle(14,14,274,274);
  options.Language="en";
  ui=Ui.Resolve("en");
  weather=null;
  if(!MissingWeather || Conditions()!=ui["Loading"])throw new Exception("Initial weather state");
  Tile(g,now,2,bounds);
  options.Enabled[0]=false;
  Tile(g,now,2,bounds);
  foreach(var sample in new[]{
   (Code:0,Day:1,Label:"Clear"),(Code:1,Day:0,Label:"Cloudy"),(Code:3,Day:1,Label:"Overcast"),
   (Code:45,Day:1,Label:"Fog"),(Code:51,Day:1,Label:"Drizzle"),(Code:61,Day:1,Label:"Rain"),
   (Code:71,Day:1,Label:"Snow"),(Code:95,Day:1,Label:"Thunder")
  }){
   weather=new Forecast{weather_code=sample.Code,is_day=sample.Day,temperature_2m=8};
   if(MissingWeather || Conditions()!=ui[sample.Label])throw new Exception("Weather code "+sample.Code);
   Tile(g,now,2,bounds);
  }
  options.Enabled[0]=true;
  Tile(g,now,2,bounds);
  offline=true;
  lastSuccess=DateTime.UtcNow.AddMinutes(-30);
  if(MissingWeather || Conditions()!=ui["Offline"])throw new Exception("Recent cached forecast");
  lastSuccess=DateTime.UtcNow.AddHours(-2);
  if(!MissingWeather)throw new Exception("Expired cached forecast");
  Tile(g,now,2,bounds);
 }
 public static void TestCalendarNavigation(){
  using(var board=new Dashboard())
  using(var bitmap=new Bitmap(960,640))
  using(var graphics=Graphics.FromImage(bitmap)){
   var day=DateTime.Today;
   board.Configure(new Options{UseCalendar=true,UseGoogle=true,GoogleKey="invalid-test-credential"});
   for(int attempt=1;attempt<=2;attempt++){
    board.refreshAt=DateTime.MinValue;
    var before=DateTime.UtcNow;
    board.AdvanceAgenda(day);
    if(!board.calendarError || board.agendaRequest!=null ||
       board.refreshAt<before.AddMinutes(attempt) || board.refreshAt>DateTime.UtcNow.AddMinutes(attempt))
     throw new Exception("Retry after invalid local calendar credentials");
   }
   board.Configure(new Options{UseCalendar=true,CalendarKey="test"});
   if(board.calendarError || board.refreshAt!=DateTime.MinValue)throw new Exception("Calendar source reset");
   board.ClientSize=bitmap.Size;
   board.entries=Enumerable.Range(0,4).Select(hour=>new Agenda{
    Title="Test event "+hour,Start=day.AddHours(hour),End=day.AddHours(hour+1)
   }).ToArray();
   board.DrawBoard(graphics,day);
   if(!board.AgendaChanged(day,day.AddHours(1)))throw new Exception("Event end invalidates agenda");
   var agendaArea=board.agendaBounds;
   var hit=agendaArea.Location+new Size(10,10);
   board.NextPage(new MouseEventArgs(MouseButtons.Right,1,hit.X,hit.Y,0));
   board.NextPage(new MouseEventArgs(MouseButtons.Left,1,0,0,0));
   if(board.agendaPage!=0)throw new Exception("Unrelated clicks changed the agenda page");
   board.NextPage(new MouseEventArgs(MouseButtons.Left,1,hit.X,hit.Y,0));
   if(board.agendaPage!=1)throw new Exception("Agenda did not advance");
   board.NextPage(new MouseEventArgs(MouseButtons.Left,1,hit.X,hit.Y,0));
   if(board.agendaPage!=0)throw new Exception("Agenda did not wrap");
  }
 }
 public static void TestBoardRepaint(){
  using(var board=new Dashboard())
  using(var bitmap=new Bitmap(960,640))
  using(var graphics=Graphics.FromImage(bitmap)){
   var settings=new Options{Monitor="missing-test-monitor",Spotify=false};
   settings.Enabled=new[]{true,true,false,false,false};
   board.Configure(settings);
   board.ClientSize=bitmap.Size;
   var frame=new PaintEventArgs(graphics,board.ClientRectangle);
   board.OnPaint(frame);
   board.BoardLayout(out var clockTile,out _,out var dateTile);
   var clockPixel=clockTile.Location+new Size(20,30);
   var datePixel=dateTile.Location+new Size(40,30);
   int originalDate=bitmap.GetPixel(datePixel.X,datePixel.Y).ToArgb();
   board.backdrop.SetPixel(clockPixel.X,clockPixel.Y,Color.Lime);
   settings.Colors[1]=0x123456;
   board.Redraw(BoardPart.Date);
   board.OnPaint(frame);
   if(board.pending!=BoardPart.None || originalDate==bitmap.GetPixel(datePixel.X,datePixel.Y).ToArgb() ||
      bitmap.GetPixel(datePixel.X,datePixel.Y).ToArgb()!=settings.Tint(1).ToArgb() ||
      bitmap.GetPixel(clockPixel.X,clockPixel.Y).ToArgb()!=Color.Lime.ToArgb())
    throw new Exception("Partial date repaint");
   board.lastSecond=-1;
   var untouched=board.lastFrame;
   board.Tick();
   if(board.Visible || board.lastFrame!=untouched || board.weatherRequest!=null || board.agendaRequest!=null)
    throw new Exception("Hidden board started widget work");
  }
 }
 public static void TestAlerts(){
  using(var d=new Dashboard())using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
   d.Configure(new Options{UseCalendar=true,CalendarKey="test",Language="ru"});
   d.refreshAt=DateTime.UtcNow.AddMinutes(2);
   d.heat.Observe(97,40,0);d.heat.Observe(97,40,10000);
   d.connection.Observe(false,0);d.connection.Observe(false,5000);
   d.DrawBoard(g,DateTime.Now);
   if(b.GetPixel(342,50).R!=229 || b.GetPixel(260,340).R!=35)throw new Exception("Alert tiles");
   using(var tile=b.Clone(new Rectangle(0,0,586,640),b.PixelFormat))tile.Save("alert-down.png");
   d.connection.Observe(true,6000);
   d.heat.Observe(70,40,12000);
   d.DrawBoard(g,DateTime.Now);
   if(b.GetPixel(260,340).G!=35)throw new Exception("Restored tile");
   using(var tile=b.Clone(new Rectangle(222,300,352,326),b.PixelFormat))tile.Save("alert-up.png");
   d.connection.Expire(9000);
   d.DrawBoard(g,DateTime.Now);
   if(b.GetPixel(260,340).G==35)throw new Exception("Date not restored");
  }
 }
 public static void TestSong(){
  using(var d=new Dashboard())using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
   d.Configure(new Options());d.cpu=13;d.ram=46;
   d.SetTrack(new Track{Key="1",Title="Midnight City",Artist="M83",Position=1,Duration=243});
   d.DrawBoard(g,DateTime.Now);
   using(var tile=b.Clone(new Rectangle(300,14,274,274),b.PixelFormat))tile.Save("song-test.png");
   using(var ms=new MemoryStream()){
    g.Clear(Color.White);
    b.Save(ms,System.Drawing.Imaging.ImageFormat.Png);ms.Position=0;
    d.SetTrack(new Track{Key="2",Position=9.9,Duration=243,Title="Очень длинное название песни",Artist="Очень длинное название исполнителя",Art=Track.Cover(ms)});
    d.DrawBoard(g,DateTime.Now);
    using(var tile=b.Clone(new Rectangle(300,14,274,274),b.PixelFormat)){
     if(tile.GetPixel(135,5).R<190 || tile.GetPixel(5,150).R<60 || tile.GetPixel(135,268).R<20 ||
        tile.GetPixel(135,268).R>80 || tile.GetPixel(0,0).R!=0)throw new Exception("full cover shading");
     tile.Save("cover-test.png");
    }
    if(!d.captionVisible)throw new Exception("caption before 10s");
    d.SetTrack(new Track{Key="2",Position=10,Duration=243});
    d.DrawBoard(g,DateTime.Now);
    if(d.captionVisible || b.GetPixel(439,281).R!=255 || b.GetPixel(439,152).R!=255)throw new Exception("clean cover at 10s");
    d.SetTrack(new Track{Key="3",Position=0,Title="Next"});
    if(!d.captionVisible)throw new Exception("new song");
    d.song.CaptionUntil=0;
    d.SetTrack(new Track{Key="3",Position=0,Title="Next"});
    if(d.captionVisible)throw new Exception("missing timeline");
   }
   d.SetTrack(null);d.DrawBoard(g,DateTime.Now);
   if(b.GetPixel(341,120).ToArgb()!=Green.ToArgb())throw new Exception("meters");
  }
 }
 public static void TestRender(Agenda[] rows){
  Directory.CreateDirectory("concepts");
  using(var d=new Dashboard())using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
   d.Configure(new Options{UseCalendar=true,CalendarKey="test",Language="ru"});d.entries=rows;
   d.weather=new Forecast{temperature_2m=4,weather_code=3};d.cpu=13;d.ram=46;
   var now=new DateTime(2026,12,17,14,39,0);
   d.entries=new[]{
     new Agenda{Title="Встреча команды",Start=now.AddMinutes(-9),End=now.AddMinutes(21),Source=rows[1].Source},
     new Agenda{Title="Тренировка",Start=now.AddHours(2).AddMinutes(21),End=now.AddHours(3),Source=rows[0].Source},
     new Agenda{Title="Ужин с друзьями",Start=now.AddHours(5).AddMinutes(-9),End=now.AddHours(6),Source=rows[2].Source}
   };
   d.DrawBoard(g,now);d.Overlay(g,1000);b.Save("calendar-check.png");
   using(var left=b.Clone(new Rectangle(0,0,586,640),b.PixelFormat))left.Save("concepts/three-events.png");
   if(d.agendaBounds!=new Rectangle(14,300,560,326) || b.GetPixel(199,386).ToArgb()!=Orange.ToArgb())throw new Exception("calendar placement");
   var training=d.entries[1];
   d.entries=new[]{training};
   if(d.SingleStatus(training,now,false,false)!="Через 2 ч 21 мин" || d.SingleStatus(training,training.Start,false,false)!="Сейчас" || d.SingleStatus(training,training.End,false,false)!="Завершено")throw new Exception("event state");
   d.DrawBoard(g,now);
   using(var left=b.Clone(new Rectangle(0,0,586,640),b.PixelFormat))left.Save("concepts/one-event.png");
   for(int count=0;count<=3;count++){
    d.entries=rows.Take(count).ToArray();
    d.tomorrow=count<3;d.weather=new Forecast{temperature_2m=-12,weather_code=71};
    d.DrawBoard(g,now);
    if(count==1 || count==2)
      using(var left=b.Clone(new Rectangle(0,0,586,640),b.PixelFormat))left.Save("check-"+count+".png");
   }
   d.tomorrow=false;
   d.entries=new Agenda[0];
   d.refreshAt=DateTime.UtcNow.AddMinutes(5);
   d.RenderBoard(g,now,BoardPart.Date);
   if(b.GetPixel(26,455).ToArgb()!=Orange.ToArgb() || b.GetPixel(530,600).ToArgb()!=Orange.ToArgb())throw new Exception("wide empty date");
   using(var tile=b.Clone(d.agendaBounds,b.PixelFormat))tile.Save("concepts/empty-date.png");
   d.RenderBoard(g,new DateTime(2026,9,7),BoardPart.Date);
   using(var tile=b.Clone(d.agendaBounds,b.PixelFormat))tile.Save("date-short.png");
   d.calendarError=true;
   d.RenderBoard(g,now,BoardPart.Date);
   if(b.GetPixel(26,455).ToArgb()!=Orange.ToArgb() || b.GetPixel(530,600).ToArgb()!=Ink.ToArgb())throw new Exception("calendar error hidden");
   d.calendarError=false;
   d.entries=rows;
   for(int i=1;i<32;i++){
    d.options.Enabled=Enumerable.Range(0,5).Select(n=>(i&(1<<n))!=0).ToArray();
    d.DrawBoard(g,DateTime.Now);
   }
  }
 }
}
