using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

sealed class RetryDelay {
    int minutes=1;
    public TimeSpan Next(){
        var delay=TimeSpan.FromMinutes(minutes);
        minutes=Math.Min(minutes*2,15);
        return delay;
    }
    public void Reset(){minutes=1;}
}

static class OpenMeteo {
    const int MaxResponseBytes=256*1024;
    static readonly TimeSpan Timeout=TimeSpan.FromSeconds(15);
    static readonly HttpClient client=new HttpClient(new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,
        AutomaticDecompression=DecompressionMethods.GZip
    }){
        Timeout=Timeout,MaxResponseContentBufferSize=MaxResponseBytes
    };

    internal sealed class RateLimited : HttpRequestException {
        public readonly DateTime RetryAt;
        public RateLimited(DateTime retryAt):base("Open-Meteo rate limit"){RetryAt=retryAt;}
    }

    public static Task<string> Get(string url,CancellationToken cancel=default(CancellationToken)){
        return Get(client,url,cancel);
    }

    internal static async Task<string> Get(HttpClient transport,string url,CancellationToken cancel){
        using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            deadline.CancelAfter(Timeout);
            using(var response=await transport.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false)){
                var retry=response.Headers.RetryAfter;
                if(((int)response.StatusCode==429 || response.StatusCode==HttpStatusCode.ServiceUnavailable) && retry!=null)
                    throw new RateLimited(retry.Date?.UtcDateTime ?? DateTime.UtcNow+retry.Delta.Value);
                response.EnsureSuccessStatusCode();
                using(deadline.Token.Register(response.Dispose)){
                    deadline.Token.ThrowIfCancellationRequested();
                    await response.Content.LoadIntoBufferAsync(MaxResponseBytes).ConfigureAwait(false);
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }
    }
}

partial class Dashboard : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [StructLayout(LayoutKind.Sequential)] struct Memory {
        public uint Size, Load;
        public ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory info);

    class Forecast {
        public Outlook outlook;
        public double temperature_2m {get;set;}
        public double apparent_temperature {get;set;}
        public int weather_code {get;set;}
        public int is_day {get;set;}
    }
    class Response {
        public Forecast current {get;set;}
        public Outlook minutely_15 {get;set;}
    }
    static async Task<Forecast> Download(Options o,CancellationToken cancel=default(CancellationToken)){
        var json=await OpenMeteo.Get("https://api.open-meteo.com/v1/forecast?latitude="+o.Lat.ToString(CultureInfo.InvariantCulture)+"&longitude="+o.Lon.ToString(CultureInfo.InvariantCulture)+"&current=temperature_2m,weather_code,is_day,apparent_temperature"+
                "&minutely_15=weather_code,precipitation&forecast_minutely_15=12&timeformat=unixtime",cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        var result=new JavaScriptSerializer().Deserialize<Response>(json);
        if(result?.current==null)throw new FormatException();
        result.current.outlook=result.minutely_15;
        return result.current;
    }
    Forecast weather;
    bool offline;
    CancellationTokenSource weatherRequest;
    readonly RetryDelay weatherRetry=new RetryDelay();
    DateTime nextFetch, lastSuccess, weatherRetryAfter;
    async void RefreshWeather(){
        if(!options.Enabled[2] || weatherRequest!=null || DateTime.UtcNow<weatherRetryAfter)return;
        var request=new CancellationTokenSource();
        weatherRequest=request;
        var requested=options;
        try {
            var result=await Download(requested,request.Token);
            if(request.IsCancellationRequested || IsDisposed)return;
            weatherRetry.Reset();
            weather=result;
            lastSuccess=DateTime.UtcNow;
            offline=false;
            nextFetch=DateTime.UtcNow.AddMinutes(10);
        }catch(Exception ex){
            if(ex is OpenMeteo.RateLimited limited && limited.RetryAt>weatherRetryAfter)
                weatherRetryAfter=limited.RetryAt;
            if(request.IsCancellationRequested || IsDisposed)return;
            offline=true;
            nextFetch=DateTime.UtcNow+weatherRetry.Next();
        }finally{
            weatherRequest=null;
            bool canceled=request.IsCancellationRequested;
            request.Dispose();
            if(!canceled && !IsDisposed)Redraw(BoardPart.Left);
        }
    }
    long oldIdle, oldTotal;
    int cpu=-1, ram=-1;
    void Sample(){
        long idle,k,u;
        if(GetSystemTimes(out idle,out k,out u)){
            long dt=k+u-oldTotal;
            if(oldTotal!=0 && dt>0) cpu=Math.Max(0,Math.Min(100,(int)Math.Round(100.0*(dt-idle+oldIdle)/dt)));
            oldIdle=idle;
            oldTotal=k+u;
        }
        var mem=new Memory{Size=(uint)Marshal.SizeOf(typeof(Memory))};
        if(GlobalMemoryStatusEx(ref mem)) ram=(int)mem.Load;
    }

    [Flags] enum BoardPart { None=0, Left=1, System=2, Date=4, All=7 }
    readonly Timer timer=new Timer{Interval=1000};
    readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    long lastSecond=-1;
    DateTime lastFrame;
    bool lastMissingWeather;
    BoardPart pending=BoardPart.All;
    readonly Bitmap backdrop=new Bitmap(960,640);
    Options options=Options.Load();
    Ui ui;
    string photoDir {get{return options.Folder;}}
    PhotoAlbum album;
    NotifyIcon tray;
    Preferences preferences;
    PhotoAlbum scanningAlbum;
    void Configure(Options o){
        if(!o.Enabled[2])weatherRequest?.Cancel();
        if(options.Lat!=o.Lat || options.Lon!=o.Lon){
            weatherRequest?.Cancel();
            weather=null;offline=false;nextFetch=DateTime.MinValue;weatherRetry.Reset();
        }
        if(options.Enabled[3]!=o.Enabled[3] || options.CpuAlert!=o.CpuAlert || options.GpuAlert!=o.GpuAlert){
            heat=new HeatAlert();
            latest=new Temperatures();
            nextHeat=0;
        }
        ConfigureAgenda(o);
        options=o;
        if(!HasCalendar)connection=new ConnectionAlert();
        ui=Ui.Resolve(o.Language);
        if(ContextMenuStrip!=null)LocalizeMenu();
        if(!o.Spotify || !o.Enabled[3])StopSpotify();
        bool full=!o.Enabled.Take(4).Any(x=>x);
        if(album==null || !album.Matches(o.Folder,o.Interval,full) || !o.Enabled[4]){
            album?.Dispose();
            album=new PhotoAlbum(o.Folder,o.Interval,full);
        }
        lastFrame=DateTime.MinValue;
        Redraw(BoardPart.All);
        Wake();
    }
    void Settings(){
        if(preferences!=null){preferences.Activate();return;}
        preferences=new Preferences(options,Configure){Icon=tray.Icon,TopMost=true};
        UpdateSensorPanel();
        preferences.FormClosed+=(s,e)=>{preferences=null;Wake();};
        preferences.Show();
        preferences.Activate();
        Wake();
    }
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
    static Icon MakeIcon(){
        using(var b=new Bitmap(32,32))using(var g=Graphics.FromImage(b)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Box(g,Blue,1,1,18,14,4);Box(g,Orange,21,1,10,14,4);
            Box(g,Green,1,17,10,14,4);Box(g,Yellow,13,17,18,14,4);
            var handle=b.GetHicon();
            try{using(var icon=Icon.FromHandle(handle))return (Icon)icon.Clone();}
            finally{DestroyIcon(handle);}
        }
    }
    System.Threading.EventWaitHandle settingsRequest;
    void StartTray(bool setupCalendar){
        tray=new NotifyIcon{Icon=MakeIcon(),Text=Text,ContextMenuStrip=ContextMenuStrip,Visible=true};
        tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)Settings();};
        if(setupCalendar){Settings();preferences.ShowCalendar();}
        using(var dispatch=new WindowsFormsSynchronizationContext()){
            var request=System.Threading.ThreadPool.RegisterWaitForSingleObject(settingsRequest,(state,timedOut)=>{
                try {dispatch.Post(_=>{if(!IsDisposed && timer.Enabled)Settings();},null);}
                catch(InvalidOperationException){}
            },null,System.Threading.Timeout.Infinite,false);
            try{
                timer.Start();
                Wake();
                Application.Run();
            }finally{
                timer.Stop();
                request.Unregister(null);
                tray.Visible=false;tray.Icon.Dispose();tray.Dispose();
                tray=null;
            }
        }
    }
    async void CheckPhotos(long second){
        var source=album;
        scanningAlbum=source;
        try {
            var change=await Task.Run(()=>source.Scan(second));
            if(source!=album){change?.Image?.Dispose();return;}
            if(change!=null){
                album.Apply(change,clock.ElapsedMilliseconds);
                if(Visible && options.Enabled[4])Invalidate(ClientArea(album.Frame));
                ScheduleTick(clock.ElapsedMilliseconds);
            }
        } finally {
            if(scanningAlbum==source)scanningAlbum=null;
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            weatherRequest?.Cancel();
            agendaRequest?.Cancel();
            timer.Dispose();
            StopSpotify();
            album?.Dispose();
            album=null;
            backdrop.Dispose();
        }
        base.Dispose(disposing);
    }
    Dashboard(){
        Configure(options);
        Text="Hagibis Widgets";
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        BackColor=Color.Black;
        DoubleBuffered=true;
        ShowInTaskbar=false;
        MaximizeBox=false;
        TopMost=true;
        FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing && preferences!=null && preferences.Revoking)e.Cancel=true;};
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape) Close();};
        var menu=new ContextMenuStrip();
        menu.Items.Add("",null,(s,e)=>Settings()).Name="OpenSettings";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("",null,(s,e)=>{
            try {
                System.IO.Directory.CreateDirectory(photoDir);
                System.Diagnostics.Process.Start("explorer.exe","\""+photoDir+"\"");
            } catch(Exception ex){ MessageBox.Show(ex.Message,Text); }
        }).Name="OpenPhotoFolder";
        menu.Items.Add("",null,(s,e)=>RefreshWeather()).Name="RefreshWeather";
        menu.Items.Add("",null,(s,e)=>{if(preferences==null || !preferences.Revoking)Application.ExitThread();}).Name="Exit";
        ContextMenuStrip=menu;
        LocalizeMenu();
        MouseClick+=(s,e)=>NextPage(e);
        timer.Tick+=(s,e)=>Tick();
    }
    void LocalizeMenu(){
        foreach(var item in ContextMenuStrip.Items.OfType<ToolStripMenuItem>())
            item.Text=ui[item.Name];
    }
    void Wake(){
        lastSecond=-1;
        if(timer.Enabled)timer.Interval=1;
    }
    void ScheduleTick(long ms){
        if(!timer.Enabled)return;
        int interval=1000;
        if(Visible){
            if(connection.Until>ms)interval=(int)Math.Min(interval,connection.Until-ms);
            if(options.Enabled[4] && album.Animating)interval=Math.Min(interval,album.AnimationInterval);
            if(captionVisible)interval=(int)Math.Min(interval,Math.Max(1,song.CaptionUntil-ms));
        }
        if(timer.Interval!=interval)timer.Interval=interval;
    }
    void Tick(){
        long ms=clock.ElapsedMilliseconds;
        long second=ms/1000;
        if(lastSecond!=second){
            lastSecond=second;
            var target=options.Target();
            bool showBoard=target!=null && (!target.Primary || preferences==null);
            if((showBoard || preferences?.SensorsVisible==true) &&
                options.Enabled[3] && !readingHeat && ms>=nextHeat)ReadHeat();
            if(!showBoard){
                if(Visible) Hide();
                ScheduleTick(ms);
                return;
            }
            if(Bounds!=target.Bounds) Bounds=target.Bounds;
            if(!Visible) Show();
            CheckAlerts(ms);
            if(options.Enabled[3] && !ShowsSpotify){
                int oldCpu=cpu,oldRam=ram;
                Sample();
                if(cpu!=oldCpu || ram!=oldRam)Redraw(BoardPart.System);
            }
            CheckSpotify(ms);
            var now=DateTime.Now;
            AdvanceAgenda(now.Date);
            if(options.Enabled[4] && scanningAlbum!=album && album.ShouldScan(second))CheckPhotos(second);
            if(options.Enabled[2] && weatherRequest==null && DateTime.UtcNow>=nextFetch) RefreshWeather();
            if((options.Enabled[0] || options.Enabled[2]) && now.Ticks/TimeSpan.TicksPerMinute!=lastFrame.Ticks/TimeSpan.TicksPerMinute)
                Redraw(BoardPart.Left);
            if(options.Enabled[1] && (now.Date!=lastFrame.Date || HasCalendar && AgendaChanged(lastFrame,now)))
                Redraw(BoardPart.Date);
            if(options.Enabled[2]){
                bool missing=MissingWeather;
                if(missing!=lastMissingWeather)Redraw(BoardPart.Left);
                lastMissingWeather=missing;
            }
            if(options.Dim((int)now.TimeOfDay.TotalMinutes)!=options.Dim((int)lastFrame.TimeOfDay.TotalMinutes))
                Invalidate();
            lastFrame=now;
        }
        if(connection.Expire(ms))Redraw(BoardPart.Date);
        if(captionVisible && ms>=song.CaptionUntil){
            captionVisible=false;
            Redraw(BoardPart.System);
        }
        if(Visible && options.Enabled[4] && album.Animating)Invalidate(ClientArea(album.Frame));
        ScheduleTick(ms);
    }
    protected override void OnPaint(PaintEventArgs e){
        if(pending!=BoardPart.None){
            using(var canvas=Graphics.FromImage(backdrop)) RenderBoard(canvas,DateTime.Now,pending);
            pending=BoardPart.None;
        }
        var g=e.Graphics;
        float scale=Math.Min(ClientSize.Width/960f,ClientSize.Height/640f);
        g.TranslateTransform((ClientSize.Width-960*scale)/2,(ClientSize.Height-640*scale)/2);
        g.ScaleTransform(scale,scale);
        g.DrawImage(backdrop,0,0,960,640);
        DrawOverlay(g,clock.ElapsedMilliseconds,options.Enabled[4] && e.ClipRectangle.IntersectsWith(ClientArea(album.Frame)));
    }
    void Overlay(Graphics g,long ms){
        DrawOverlay(g,ms,options.Enabled[4]);
    }
    void DrawOverlay(Graphics g,long ms,bool drawPhoto){
        if(drawPhoto && !album.Draw(g,ms))DrawCat(g,ms/1000.0);
        if(options.Dim((int)DateTime.Now.TimeOfDay.TotalMinutes)){
            using(var shade=new SolidBrush(Color.FromArgb(255*(100-options.Brightness)/100,Ink)))
                g.FillRectangle(shade,0,0,960,640);
        }
    }
    [STAThread] static void Main(string[] args){
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        using(var view=new Dashboard()){
            if(args.Contains("--preview")){
                view.Sample();
                try {view.weather=Download(view.options).GetAwaiter().GetResult();}catch(Exception ex){view.offline=true;System.IO.File.WriteAllText("weather-error.log",ex.ToString());}
                System.Threading.Thread.Sleep(500);
                view.Sample();
                using(var g=Graphics.FromImage(view.backdrop)){
                    view.DrawBoard(g,DateTime.Now);
                    var change=view.album.Scan(0);
                    if(change!=null) view.album.Apply(change,0);
                    view.Overlay(g,1000);
                }
                view.backdrop.Save("preview.png",System.Drawing.Imaging.ImageFormat.Png);
                return;
            }
            bool first;
            using(var mutex=new System.Threading.Mutex(true,@"Local\HagibisDashboard960",out first))
            using(view.settingsRequest=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\HagibisOpenSettings")){
                if(!first){view.settingsRequest.Set();return;}
                view.FormClosed+=(s,e)=>Application.ExitThread();
                view.StartTray(args.Contains("--calendar"));
            }
        }
    }

    static readonly Color Ink=Color.Black, Paper=Color.FromArgb(245,245,243),
        Green=Color.FromArgb(54,245,140), Blue=Color.FromArgb(91,187,255),
        Orange=Color.FromArgb(255,144,31), Yellow=Color.FromArgb(255,214,9),
        Edge=Color.FromArgb(48,48,51), Red=Color.FromArgb(255,65,41);
    static void Box(Graphics g,Color c,float x,float y,float w,float h,float r){
        using(var p=new GraphicsPath())using(var b=new SolidBrush(c)){
            float d=2*r;
            p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();g.FillPath(b,p);
        }
    }
    static void Oval(Graphics g,Color c,float x,float y,float rx,float ry){
        using(var b=new SolidBrush(c))g.FillEllipse(b,x-rx,y-ry,2*rx,2*ry);
    }
    static void Line(Graphics g,Color c,float width,float x,float y,float x2,float y2){
        using(var pen=new Pen(c,width){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(pen,x,y,x2,y2);
    }
    // Fit the visible glyph bounds, independent of Windows font scaling.
    static void Label(Graphics g,string value,Color color,float x,float y,float w,float h,bool bold=false,int align=0,bool arial=false,bool medium=false){
        using(var family=new FontFamily(arial?"Arial":bold?"Segoe UI Semibold":"Segoe UI"))
        using(var path=new GraphicsPath())using(var m=new Matrix())using(var b=new SolidBrush(color)){
            path.AddString(value,family,0,128,Point.Empty,StringFormat.GenericTypographic);
            var rect=path.GetBounds();
            float scale=Math.Min(w/rect.Width,h/rect.Height);
            m.Translate(x+(w-rect.Width*scale)*(align+1)/2,y+(h-rect.Height*scale)/2);
            m.Scale(scale,scale);m.Translate(-rect.Left,-rect.Top);
            path.Transform(m);g.FillPath(b,path);
            if(medium){
                using(var pen=new Pen(color,rect.Height*scale*.026f){LineJoin=LineJoin.Round})
                    g.DrawPath(pen,path);
            }
        }
    }
    static void Meter(Graphics g,string name,int percent,Color c,int y){
        Label(g,name,Paper,328,y,87,30,true,-1);
        Label(g,percent<0?"—":percent+"%",c,421,y-7,132,44,true,1);
        for(int i=0;i<16;i++)Box(g,i*100<16*percent?c:Edge,328+i*14,y+58,10,29,5);
    }
    static readonly Rectangle[] originals={
        new Rectangle(14,14,326,298),new Rectangle(352,14,222,298),
        new Rectangle(14,324,278,302),new Rectangle(304,324,270,302)
    };
    static Color Contrast(Color c){
        return c.R*299+c.G*587+c.B*114>=135000?Ink:Color.White;
    }
    Rectangle ClientArea(Rectangle area){
        float scale=Math.Min(ClientSize.Width/960f,ClientSize.Height/640f);
        float x=(ClientSize.Width-960*scale)/2,y=(ClientSize.Height-640*scale)/2;
        area.Inflate(2,2);
        return Rectangle.FromLTRB((int)Math.Floor(x+area.Left*scale)-1,(int)Math.Floor(y+area.Top*scale)-1,
            (int)Math.Ceiling(x+area.Right*scale)+1,(int)Math.Ceiling(y+area.Bottom*scale)+1);
    }
    void BoardLayout(out Rectangle left,out Rectangle system,out Rectangle footer){
        int w=options.Enabled[4]?560:932;
        bool date=options.Enabled[1],hasLeft=options.Enabled[2]||options.Enabled[0],right=options.Enabled[3];
        int h=date?(options.Enabled[4]?274:302):612;
        int split=date?w-12-h:(w-12)/2;
        left=hasLeft?new Rectangle(14,14,right?split:w,h):Rectangle.Empty;
        system=right?new Rectangle(hasLeft?26+split:14,14,hasLeft?w-split-12:w,h):Rectangle.Empty;
        int y=hasLeft||right?26+h:14;
        footer=date?new Rectangle(14,y,w,626-y):Rectangle.Empty;
    }
    void Redraw(BoardPart part){
        pending|=part;
        if(IsDisposed || Disposing || !Visible)return;
        if(part==BoardPart.All){Invalidate();return;}
        BoardLayout(out var left,out var system,out var footer);
        var area=part==BoardPart.Left?left:part==BoardPart.System?system:footer;
        if(!area.IsEmpty)Invalidate(ClientArea(area));
    }
    void DrawBoard(Graphics g,DateTime now){RenderBoard(g,now,BoardPart.All);}
    static void ClearTile(Graphics g,Rectangle bounds){
        // Clear the antialiased edge before drawing the tile again.
        g.SmoothingMode=SmoothingMode.None;
        g.FillRectangle(Brushes.Black,Rectangle.Inflate(bounds,2,2));
        g.SmoothingMode=SmoothingMode.AntiAlias;
    }
    void RenderBoard(Graphics g,DateTime now,BoardPart parts){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(parts==BoardPart.All)g.Clear(Ink);
        BoardLayout(out var left,out var system,out var footer);
        if((parts&BoardPart.Left)!=0 && !left.IsEmpty){
            if(parts!=BoardPart.All)ClearTile(g,left);
            Tile(g,now,options.Enabled[2]?2:0,left);
        }
        if((parts&BoardPart.System)!=0 && !system.IsEmpty){
            if(parts!=BoardPart.All)ClearTile(g,system);
            Tile(g,now,3,system);
        }
        if((parts&BoardPart.Date)!=0 && !footer.IsEmpty){
            if(parts!=BoardPart.All)ClearTile(g,footer);
            if(HasCalendar)DrawAgenda(g,now,footer);
            else Tile(g,now,1,footer);
        }
    }
    void Tile(Graphics g,DateTime now,int id,Rectangle r){
        if(id==3 && heat.Device!=null){DrawHeat(g,r);return;}
        var state=g.Save();
        if(id==3 && song!=null && (song.Art!=null || captionVisible)){
            int side=Math.Min(r.Width,r.Height);
            var square=new Rectangle(r.X+(r.Width-side)/2,r.Y+(r.Height-side)/2,side,side);
            DrawSpotify(g,song,square,captionVisible);
            g.Restore(state);
            return;
        }
        if(id==2 && !offline && weather!=null && DrawPrecipitation(g,now,r)){
            g.Restore(state);
            return;
        }
        if(id==2 && options.Enabled[0]){
            DrawClockWeather(g,now,r);
            g.Restore(state);
            return;
        }
        bool dark=id==0 || id==3;
        var bg=dark?Ink:options.Tint(id);
        Box(g,dark?Edge:bg,r.X,r.Y,r.Width,r.Height,48);
        if(dark)Box(g,Ink,r.X+3,r.Y+3,r.Width-6,r.Height-6,45);
        var src=originals[id];
        float scale=Math.Min((float)r.Width/src.Width,(float)r.Height/src.Height);
        g.TranslateTransform(r.X+r.Width/2f,r.Y+r.Height/2f);
        g.ScaleTransform(scale,scale);
        g.TranslateTransform(-src.X-src.Width/2f,-src.Y-src.Height/2f);
        if(id==0){
            Label(g,now.ToString("HH':'mm"),options.Tint(0),32,76,290,174,true);
        }else if(id==1){
            var culture=ui.Culture;
            var fg=Contrast(bg);
            Label(g,now.ToString("dddd",culture).ToUpper(culture),fg,364,43,198,25,true);
            Label(g,now.Day.ToString(),fg,368,92,190,134,true);
            Label(g,culture.DateTimeFormat.MonthGenitiveNames[now.Month-1],fg,368,245,190,39,true);
        }else if(id==2) DrawWeather(g);
        else {
            Meter(g,"CPU",cpu,options.Tint(3),366); Meter(g,"RAM",ram,options.Tint(4),500);
        }
        g.Restore(state);
    }
    bool MissingWeather {
        get{return weather==null || (offline && DateTime.UtcNow-lastSuccess>TimeSpan.FromHours(1));}
    }
    int CurrentCode {
        get {
            var data=weather.outlook;
            int i=data==null?-1:data.Index(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return i<0?weather.weather_code:data.weather_code[i]??weather.weather_code;
        }
    }
    string Conditions(){
        if(offline)return ui["Offline"];
        if(weather==null)return ui["Loading"];
        int code=CurrentCode;
        return code==0?ui["Clear"]:code<=2?ui["Cloudy"]:code==3?ui["Overcast"]:code<51?ui["Fog"]:code<60?ui["Drizzle"]:Snow(code)?ui["Snow"]:code>=95?ui["Thunder"]:ui["Rain"];
    }
    static bool Snow(int code){return (code>=71 && code<=77)||code==85||code==86;}
    void WeatherIcon(Graphics g,Color fg){
        int code=CurrentCode;
        bool sun=code<3,wet=code>=51,snow=Snow(code);
        if(sun){
            int x=code==0?72:62;
            if(weather.is_day==1){
                Oval(g,fg,x,379,16,16);
                for(int i=0;i<8;i++){
                    float a=(float)Math.Sin(i*Math.PI/4),b=(float)Math.Cos(i*Math.PI/4);
                    Line(g,fg,4,x+a*23,379+b*23,x+a*29,379+b*29);
                }
            } else {
                Oval(g,fg,x,379,22,22);Oval(g,options.Tint(2),x+10,371,19,19);
            }
        }
        if(code>0){
            int y=wet?375:sun?392:385;
            Oval(g,fg,58,y,15,15); Oval(g,fg,75,y-9,21,21);
            Box(g,fg,45,y-12,61,27,13);
            if(wet)for(int i=0;i<3;i++){
                if(snow)Oval(g,fg,56+i*17,y+24,4,4);
                else Line(g,fg,4,58+i*17,y+21,54+i*17,y+29);
            }
        }
    }
    void DrawClockWeather(Graphics g,DateTime now,Rectangle r){
        var blue=options.Tint(2);
        var fg=Contrast(blue);
        Box(g,blue,r.X,r.Y,r.Width,r.Height,48);
        float scale=Math.Min(r.Width,r.Height)/274f;
        g.TranslateTransform(r.X,r.Y);
        g.ScaleTransform(scale,scale);
        float w=r.Width/scale,h=r.Height/scale;
        float clockH=h*.47f;
        Box(g,Ink,12,12,w-24,clockH,35);
        Label(g,now.ToString("HH':'mm"),options.Tint(0),25,21,w-50,clockH-18,false,0,true);
        float center=(h+clockH+12)/2;
        if(MissingWeather){
            Label(g,Conditions(),fg,24,center-16,w-48,32,false,0,true);
            return;
        }
        var state=g.Save();
        g.TranslateTransform(w*.27f,center-20);
        g.ScaleTransform(1.02f,1.02f);
        g.TranslateTransform(-73,-383);
        WeatherIcon(g,fg);
        g.Restore(state);
        Label(g,Conditions(),fg,17,center+13,w*.54f-34,24,false,0,true);
        Label(g,Math.Round(weather.temperature_2m).ToString("0")+"°",fg,w*.53f,center-42,w*.47f-21,76,false,0,true);
    }
    void DrawWeather(Graphics g){
        var fg=Contrast(options.Tint(2));
        if(MissingWeather){
            Label(g,Conditions(),fg,38,360,230,32,true,-1);
            Label(g,"—°",fg,38,425,230,86);
        }else{
            WeatherIcon(g,fg);
            Label(g,Conditions(),fg,113,362,162,30,true,-1);
            Label(g,Math.Round(weather.temperature_2m).ToString("0")+"°",fg,34,423,238,114);
        }
        Label(g,options.DisplayCity(ui),fg,33,559,240,36,true);
    }
    void DrawCat(Graphics g,double t){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var frame=album.Frame;
        Box(g,options.Tint(5),frame.X,frame.Y,frame.Width,frame.Height,48);
        var state=g.Save();
        g.TranslateTransform(frame.X+frame.Width/2,frame.Y+frame.Height/2+34);
        g.ScaleTransform(1.55f,1.55f);
        float bob=(float)Math.Sin(t*2)*4;
        // Floating heart
        var heart=g.Save();g.TranslateTransform(14,-112+bob*1.6f);
        using(var path=new GraphicsPath())using(var b=new SolidBrush(Red)){
            path.AddBezier(0,20,-53,-13,-13,-32,0,-12);
            path.AddBezier(0,-12,13,-32,53,-13,0,20);
            g.FillPath(b,path);
        }
        g.Restore(heart);
        for(int i=-1;i<=1;i+=2){
            float x=i*74,y=i<0?-112:-93;
            float size=9+i*bob;
            Line(g,Ink,4,x,y-size,x,y+size);Line(g,Ink,4,x-size*.65f,y,x+size*.65f,y);
        }
        Oval(g,Ink,0,85,91,9);
        var head=g.Save();g.TranslateTransform(0,bob);g.RotateTransform((float)Math.Sin(t*1.3)*4);
        using(var p=new GraphicsPath())using(var pen=new Pen(Ink,6){LineJoin=LineJoin.Round}){
            p.AddBezier(-78,-15,-80,-91,-75,-96,-32,-53);
            p.AddBezier(-32,-53,-10,-59,10,-59,32,-53);
            p.AddBezier(32,-53,75,-96,80,-91,78,-15);
            p.AddBezier(78,-15,112,59,58,77,0,77);
            p.AddBezier(0,77,-58,77,-112,59,-78,-15);
            g.FillPath(Brushes.White,p);g.DrawPath(pen,p);
        }
        Color pink=Color.FromArgb(255,151,154);
        float glance=(float)Math.Sin(t*.9)*3;
        for(int i=-1;i<=1;i+=2){
            using(var b=new SolidBrush(pink))g.FillPolygon(b,new[]{new Point(66*i,-62),new Point(47*i,-45),new Point(67*i,-34)});
            Oval(g,pink,53*i,24,13,7);
            float eye=35*i+glance;
            if(t%4.7<.19)Line(g,Ink,5,eye-8,6,eye+8,6);
            else {Oval(g,Ink,eye,5,10,14);Oval(g,Paper,eye-3,0,3.8f,4);}
            Line(g,Ink,4,72*i,13,98*i,7);Line(g,Ink,4,72*i,23,97*i,30);
            using(var pen=new Pen(Ink,4){EndCap=LineCap.Round})g.DrawBezier(pen,0,19,i*2,30,i*13,29,i*14,21);
        }
        Oval(g,Ink,0,17,5,4);
        g.Restore(head);
        for(int i=-1;i<=1;i+=2){
            int x=i*49;
            Oval(g,Ink,x,69,29,23);Oval(g,Color.White,x,69,24,18);
            Line(g,Ink,3,x-6,79,x-6,87);Line(g,Ink,3,x+6,79,x+6,87);
        }
        g.Restore(state);
    }
}
