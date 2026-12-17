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
  foreach(var connected in new[]{true,false})
  using(var form=new Preferences(new Options{UseGoogle=connected,GoogleKey=connected?secret:""},x=>{})){
    form.ShowInTaskbar=false;form.Location=new Point(-16000,-16000);form.Show();
    var tabs=form.Controls.OfType<TabControl>().First();tabs.SelectedIndex=connected?6:0;Application.DoEvents();
    using(var b=new Bitmap(form.Width,form.Height)){
      form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(connected?"google-list.png":"calendar-tab.png");
    }
  }
  Console.WriteLine("OK");return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
partial class Dashboard {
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
