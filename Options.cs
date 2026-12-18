using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Collections.Generic;

class Options {
    const string DefaultCity="Стокгольм";
    const double DefaultLatitude=59.3293,DefaultLongitude=18.0686;
    public string Monitor="", Folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Photos");
    public int Interval=300, Start=22*60, End=7*60, Brightness=35;
    public bool Night=false,Spotify=true;
    public int CpuAlert=95,GpuAlert=85;
    public string CalendarKey="",GoogleKey="";
    public bool UseGoogle=false;
    public bool UseCalendar=false;
    public string Language="auto";
    public string City=DefaultCity;
    public double Lat=DefaultLatitude,Lon=DefaultLongitude;
    public string DisplayCity(Ui ui){
        return City==DefaultCity && Lat==DefaultLatitude && Lon==DefaultLongitude?ui["Stockholm"]:City;
    }
    public bool[] Enabled={true,true,true,true,true};
    public static readonly int[][] Palettes={
        new[]{0xf5f5f3,0xff901f,0x5bbbff,0x36f58c,0x5bbbff,0xffd609},
        new[]{0xfff1de,0xffab97,0xffe1ad,0xff8b79,0xffcd85,0xffcb97},
        new[]{0xd9f4ff,0x98aaff,0x78ded9,0x70e2ff,0xb6a3ff,0xabc8ff},
        new[]{0xffffff,0xdfdfdf,0xbfbfbf,0xffffff,0xbfbfbf,0xdddddd}
    };
    public int[] Colors=(int[])Palettes[0].Clone();
    public Color Tint(int i){return Color.FromArgb(Colors[i]|unchecked((int)0xff000000));}
    public bool Dim(int m){return Night && (Start<End?m>=Start && m<End:m>=Start || m<End);}
    public Screen Target(){
        return Monitor==""?Screen.AllScreens.Where(x=>x.Bounds.Size==new Size(960,640)).OrderBy(x=>x.Primary).FirstOrDefault():
            Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==Monitor);
    }
    static string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.json");
    public static Options Load(){
        try{
            var o=new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(file));
            if(o.Enabled.Length==5 && o.Enabled.Any(x=>x) && o.Colors.Length==6 && o.Interval>=1 && o.Interval<=86400 &&
               o.Brightness>=5 && o.Brightness<=100 && o.Start>=0 && o.End>=0 && o.End<1440 && o.Start<1440 && !String.IsNullOrWhiteSpace(o.City) && Path.IsPathRooted(o.Folder))return o;
        }catch(Exception){}
        return new Options();
    }
    static string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"Hagibis Widgets.lnk");
    static dynamic Shortcut(){dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));return shell.CreateShortcut(link);}
    public static bool Auto {get{return File.Exists(link) && String.Equals((string)Shortcut().TargetPath,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase);}}
    public Options WithoutGoogle(){
        var copy=(Options)MemberwiseClone();
        copy.GoogleKey="";
        if(copy.UseGoogle)copy.UseCalendar=false;
        copy.UseGoogle=false;
        return copy;
    }
    public void Save(bool? auto){
        var tmp=file+".tmp";
        File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(this));
        if(auto.HasValue && auto.Value!=Auto){
            if(auto.Value){
                if(File.Exists(link))throw new IOException(Ui.Resolve(Language)["StartupShortcutOccupied"]);
                dynamic s=Shortcut();
                s.TargetPath=Application.ExecutablePath;
                s.WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory;
                s.Save();
            }else File.Delete(link);
        }
        if(File.Exists(file)) File.Replace(tmp,file,null); else File.Move(tmp,file);
    }
}

class Place {
    public string name {get;set;}
    public string admin1 {get;set;}
    public string country {get;set;}
    public double latitude,longitude;
    internal string DisplayName;
    public override string ToString(){return DisplayName??String.Join(", ",new[]{name,admin1,country}.Where(s=>!String.IsNullOrEmpty(s)).Distinct());}
    class Results {public Place[] results {get;set;}}
    public static async Task<Place[]> Search(string q,Ui ui=null){
        var json=await OpenMeteo.Get("https://geocoding-api.open-meteo.com/v1/search?language="+(ui??Ui.Resolve("auto")).Code+"&count=12&name="+Uri.EscapeDataString(q));
        return new JavaScriptSerializer().Deserialize<Results>(json).results??new Place[0];
    }
}

partial class Preferences : Form {
    readonly Options edit;
    readonly Action<Options> apply;
    readonly Ui ui;
    static readonly string[] languageCodes={"auto","ru","en","sv"};
    TabControl tabs=new TabControl();
    TabPage page;
    CheckBox auto,night,music;
    CheckBox[] widgets=new CheckBox[5];
    ComboBox monitors,theme,places,languages;
    List<string> ids=new List<string>();
    TextBox folder,query;
    NumericUpDown interval,brightness;
    DateTimePicker start,end;
    Button[] swatches=new Button[6];
    Button search,save;
    CheckBox useCalendar;
    bool originalDate,originalCalendar;
    TextBox feed;
    Label calendarStatus;
    Label feedback;
    string lastQuery;
    T Put<T>(T c,int x,int y,int w,int h,string text="") where T:Control{
        c.Bounds=new Rectangle(x,y,w,h);
        if(text!="")c.Text=text;
        if(c is Label)((Label)(Control)c).TextAlign=ContentAlignment.MiddleLeft;
        page.Controls.Add(c);return c;
    }
    void Tab(string title){page=new TabPage(title){BackColor=Color.White};tabs.TabPages.Add(page);}
    ComboBox ListAt(int x,int y,int w){return Put(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},x,y,w,32);}
    DateTimePicker TimeAt(int x,int minute){return Put(new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",ShowUpDown=true,Value=DateTime.Today.AddMinutes(minute)},x,112,112,32);}
    public Preferences(Options current,Action<Options> onSave){
        savedOptions=current;
        apply=onSave;
        ui=Ui.Resolve(current.Language);
        originalDate=current.Enabled[1];originalCalendar=current.UseCalendar;
        var js=new JavaScriptSerializer();
        edit=js.Deserialize<Options>(js.Serialize(current));
        Font=new Font("Segoe UI",10);
        Text="Hagibis Widgets  ·  "+ui["Settings"];
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;MinimizeBox=false;
        StartPosition=FormStartPosition.Manual;
        ClientSize=new Size(604,464);
        tabs.Bounds=new Rectangle(16,16,572,374);
        tabs.Padding=new Point(6,7);
        Controls.Add(tabs);
        Tab(ui["Screen"]);
        Put(new Label(),22,15,510,28,ui["SelectDisplay"]);
        monitors=ListAt(22,50,516);
        monitors.Items.Add(ui["AutomaticDisplay"]);ids.Add("");
        foreach(var s in Screen.AllScreens){
            ids.Add(s.DeviceName);
            monitors.Items.Add(s.DeviceName.Substring(s.DeviceName.LastIndexOf('\\')+1)+"   ·   "+s.Bounds.Width+" × "+s.Bounds.Height+(s.Primary?"   ·   "+ui["PrimaryDisplay"]:""));
        }
        if(!ids.Contains(edit.Monitor)){ids.Add(edit.Monitor);monitors.Items.Add(edit.Monitor+"  ·  "+ui["DisconnectedDisplay"]);}
        monitors.SelectedIndex=ids.IndexOf(edit.Monitor);
        auto=Put(new CheckBox{Checked=Options.Auto},22,94,510,30,ui["StartWithWindows"]);
        Put(new Label(),22,143,500,30,ui["Widgets"]);
        string[] names={ui["Clock"],ui["DateCalendar"],ui["Weather"],ui["SystemMeters"],ui["PhotoFrame"]};
        for(int i=0;i<5;i++)widgets[i]=Put(new CheckBox{Checked=edit.Enabled[i]},22+258*(i%2),182+i/2*40,253,32,names[i]);
        music=Put(new CheckBox{Checked=edit.Spotify},22,299,520,30,ui["SpotifyInstead"]);
        music.Enabled=widgets[3].Checked;
        widgets[3].CheckedChanged+=(s,e)=>music.Enabled=widgets[3].Checked;
        Tab(ui["Photos"]);
        Put(new Label(),22,19,510,30,ui["PhotoFolder"]);
        folder=Put(new TextBox{ReadOnly=true},22,58,402,30,edit.Folder);
        Put(new Button(),433,55,105,34,ui["Browse"]).Click+=(s,e)=>{
            using(var dlg=new FolderBrowserDialog{SelectedPath=folder.Text,Description=ui["PhotoFolder"]})
                if(dlg.ShowDialog(this)==DialogResult.OK)folder.Text=dlg.SelectedPath;
        };
        Put(new Label(),22,116,275,32,ui["PhotoInterval"]);
        interval=Put(new NumericUpDown{Minimum=1,Maximum=86400,Value=edit.Interval},298,118,111,30);
        Put(new Label(),420,116,112,32,ui["Seconds"]);
        Put(new Label{ForeColor=Color.DimGray},22,175,510,90,ui["PhotoHelp"]);
        Tab(ui["Weather"]);
        Put(new Label(),22,18,510,30,ui["EnterCity"]);
        lastQuery=edit.DisplayCity(ui);
        query=Put(new TextBox(),22,58,389,30,lastQuery);
        search=Put(new Button(),421,55,117,34,ui["Search"]);
        feedback=Put(new Label(),22,109,510,34,ui["SelectedCity"]);
        places=ListAt(22,149,516);
        places.Items.Add(new Place{name=edit.City,DisplayName=lastQuery,latitude=edit.Lat,longitude=edit.Lon});places.SelectedIndex=0;
        search.Click+=(s,e)=>FindCity();
        query.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;search.PerformClick();}};
        Put(new Label{ForeColor=Color.DimGray},22,206,510,70,ui["WeatherHelp"]);
        Tab(ui["Appearance"]);
        Put(new Label(),22,16,130,32,ui["Theme"]);
        theme=ListAt(160,17,378);
        theme.Items.AddRange(new[]{ui["Classic"],ui["Sunset"],ui["Aurora"],ui["Monochrome"],ui["CustomColors"]});
        string[] labels={ui["ClockDigits"],ui["Date"],ui["Weather"],"CPU","RAM",ui["CatBackground"]};
        for(int i=0;i<6;i++){
            int n=i,x=22+i%2*263,y=79+i/2*60;
            Put(new Label(),x,y,149,36,labels[i]);
            swatches[i]=Put(new Button{FlatStyle=FlatStyle.Flat,AccessibleName=labels[i]},x+154,y,85,36);
            swatches[i].Click+=(s,e)=>{
                using(var dlg=new ColorDialog{FullOpen=true,Color=edit.Tint(n)})
                    if(dlg.ShowDialog(this)==DialogResult.OK){edit.Colors[n]=dlg.Color.ToArgb()&0xffffff;PaintColors();}
            };
        }
        theme.SelectedIndexChanged+=(s,e)=>{
            if(theme.SelectedIndex>=0 && theme.SelectedIndex<4){edit.Colors=(int[])Options.Palettes[theme.SelectedIndex].Clone();PaintColors();}
        };
        PaintColors();
        Put(new Label{ForeColor=Color.DimGray},22,264,510,38,ui["ColorHelp"]);
        Tab(ui["Night"]);
        night=Put(new CheckBox{Checked=edit.Night},22,24,515,32,ui["DimSchedule"]);
        Put(new Label(),22,75,210,32,ui["StartTime"]);Put(new Label(),290,75,210,32,ui["EndTime"]);
        start=TimeAt(22,edit.Start);end=TimeAt(290,edit.End);
        Put(new Label(),22,171,260,32,ui["NightBrightness"]);
        brightness=Put(new NumericUpDown{Minimum=5,Maximum=100,Value=edit.Brightness},290,174,112,30);
        Put(new Label{ForeColor=Color.DimGray},22,226,510,70,ui["NightHelp"]);
        Tab(ui["Calendar"]);
        useCalendar=Put(new CheckBox{Checked=edit.UseCalendar},20,7,525,32,ui["ShowEvents"]);
        Put(new Label(),20,43,525,25,ui["IcalAddress"]);
        feed=Put(new TextBox{UseSystemPasswordChar=true,MaxLength=4096},20,74,390,30,Agenda.Unlock(edit.CalendarKey));
        var test=testFeed=Put(new Button(),418,70,121,34,ui["TestCalendar"]);
        calendarStatus=Put(new Label{ForeColor=Color.DimGray},20,107,522,43,ui["CalendarTomorrow"]);
        feed.TextChanged+=(s,e)=>{calendarStatus.Text=ui["TestCalendarHint"];useCalendar.Checked=feed.TextLength>0;};
        test.Click+=async(s,e)=>{
            string link=feed.Text.Trim();
            if(!Agenda.Valid(link)){calendarStatus.Text=ui["InvalidIcal"];return;}
            test.Enabled=save.Enabled=feed.Enabled=false;
            calendarStatus.Text=ui["CheckingCalendar"];
            try{
                var result=await System.Threading.Tasks.Task.Run(()=>Agenda.Fetch(link,DateTime.Today,ui:ui));
                if(!IsDisposed)calendarStatus.Text=ui.Format("CalendarAvailable",result.Length);
            }catch(Exception){if(!IsDisposed)calendarStatus.Text=ui["CalendarLoadError"];}
            finally{if(!IsDisposed)test.Enabled=save.Enabled=feed.Enabled=true;}
        };
        Put(new Label{ForeColor=Color.DimGray},20,161,520,132,ui["CalendarHelp"]);
        useCalendar.CheckedChanged+=(s,e)=>{if(useCalendar.Checked)widgets[1].Checked=true;};
        GoogleTab();
        SensorTab();
        var languageLabel=new Label{Text=ui["Language"],Bounds=new Rectangle(16,393,267,21)};
        languages=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(16,417,267,32),AccessibleName=languageLabel.Text};
        languages.Items.AddRange(new[]{ui["WindowsLanguage"],"Русский","English","Svenska"});
        languages.SelectedIndex=Math.Max(0,Array.IndexOf(languageCodes,edit.Language));
        save=new Button{Text=ui["Save"],Bounds=new Rectangle(305,405,146,40),BackColor=Color.FromArgb(24,92,190),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        var cancel=new Button{Text=ui["Cancel"],Bounds=new Rectangle(461,405,127,40),DialogResult=DialogResult.Cancel};
        Controls.Add(languageLabel);Controls.Add(languages);Controls.Add(save);Controls.Add(cancel);
        CancelButton=cancel;
        cancel.Click+=(s,e)=>Close();
        save.Click+=(s,e)=>Commit();
        using(var graphics=CreateGraphics()){
            float factor=graphics.DpiX/96f;
            if(factor>1)Scale(new SizeF(factor,factor));
        }
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
    }
    public void ShowCalendar(){tabs.SelectedIndex=6;}
    TabPage sensorPage;
    Label cpuValue,gpuValue,sensorStatus;
    NumericUpDown cpuLimit,gpuLimit;
    string lastStatus="SensorIdle";
    public bool SensorsVisible=>tabs.SelectedTab==sensorPage;
    void SensorTab(){
        Tab(ui["Sensors"]);
        sensorPage=page;
        cpuValue=SensorCard("CPU",20,edit.CpuAlert,out cpuLimit);
        gpuValue=SensorCard("GPU",288,edit.GpuAlert,out gpuLimit);
        Put(new Label{ForeColor=Color.DimGray},20,128,524,46,ui["HeatHelp"]);
        sensorStatus=Put(new Label(),20,181,524,38);
        Put(new Label{ForeColor=Color.DimGray},20,226,524,62,ui["SensorHelp"]);
        widgets[3].CheckedChanged+=(s,e)=>RefreshSensorStatus();
        RefreshSensorStatus();
    }
    Label SensorCard(string name,int x,int limit,out NumericUpDown field){
        var bg=Color.FromArgb(240,245,251);
        Put(new Label{BackColor=bg,Font=new Font(Font,FontStyle.Bold),Padding=new Padding(14,0,0,0)},x,14,68,61,name);
        var value=Put(new Label{BackColor=bg,Font=new Font("Segoe UI",19,FontStyle.Bold),Padding=new Padding(0,0,14,0)},x+68,14,188,61,"—");
        value.TextAlign=ContentAlignment.MiddleRight;
        Put(new Label(),x,83,142,30,ui["SensorLimit"]);
        field=Put(new NumericUpDown{Minimum=40,Maximum=120,Value=Math.Max(40,Math.Min(limit,120)),AccessibleName=name+" "+ui["SensorLimit"]},x+146,86,74,28);
        Put(new Label(),x+226,83,30,30,"°C");
        return value;
    }
    public void ShowSensors(int cpu,int gpu,string status){
        SetTemperature(cpuValue,cpu,cpuLimit.Value);
        SetTemperature(gpuValue,gpu,gpuLimit.Value);
        lastStatus=status;
        RefreshSensorStatus();
    }
    static void SetTemperature(Label label,int value,decimal limit){
        label.Text=value>0?value+" °C":"—";
        label.ForeColor=value<=0?Color.Gray:value>=limit?Color.Firebrick:Color.FromArgb(24,92,190);
    }
    void RefreshSensorStatus(){
        bool enabled=widgets[3].Checked;
        cpuLimit.Enabled=gpuLimit.Enabled=enabled;
        string key=enabled!=edit.Enabled[3]?"SensorPending":lastStatus;
        sensorStatus.Text=ui[key];
        sensorStatus.ForeColor=key=="SensorAvailable"?Color.SeaGreen:Color.FromArgb(55,66,79);
    }
    void PaintColors(){
        for(int i=0;i<6;i++)swatches[i].BackColor=edit.Tint(i);
        int index=Array.FindIndex(Options.Palettes,x=>x.SequenceEqual(edit.Colors));
        theme.SelectedIndex=index<0?4:index;
    }
    async void FindCity(){
        var q=query.Text.Trim();
        if(q.Length<2){feedback.Text=ui["CityQueryShort"];return;}
        search.Enabled=save.Enabled=query.Enabled=false;
        feedback.Text=ui["Searching"];
        try{
            var results=await Place.Search(q,ui);
            if(IsDisposed)return;
            if(results.Length==0){feedback.Text=ui["CityNotFound"];return;}
            lastQuery=q;
            places.Items.Clear();places.Items.AddRange(results);places.SelectedIndex=0;
            feedback.Text=ui["ChooseCity"];
        }catch(Exception){if(!IsDisposed)feedback.Text=ui["CitySearchFailed"];}
        finally{if(!IsDisposed)search.Enabled=save.Enabled=query.Enabled=true;}
    }
    void Commit(){
        if(googleBusy)return;
        edit.Enabled=widgets.Select(x=>x.Checked).ToArray();
        if(!edit.Enabled.Any(x=>x)){tabs.SelectedIndex=0;MessageBox.Show(this,ui["SelectWidget"]);return;}
        edit.Spotify=music.Checked;
        edit.CpuAlert=(int)cpuLimit.Value;
        edit.GpuAlert=(int)gpuLimit.Value;
        edit.Monitor=ids[monitors.SelectedIndex];
        edit.Folder=folder.Text;edit.Interval=(int)interval.Value;
        if(query.Text.Trim()!=lastQuery){
            tabs.SelectedIndex=2;
            feedback.Text=ui["SearchBeforeSaving"];
            return;
        }
        var place=(Place)places.SelectedItem;
        edit.City=place.name;edit.Lat=place.latitude;edit.Lon=place.longitude;
        edit.Night=night.Checked; edit.Brightness=(int)brightness.Value;
        edit.Start=start.Value.Hour*60+start.Value.Minute;edit.End=end.Value.Hour*60+end.Value.Minute;
        if(edit.Night && edit.Start==edit.End){tabs.SelectedIndex=4;MessageBox.Show(this,ui["DifferentTimes"]);return;}
        edit.UseCalendar=useCalendar.Checked;
        string link=feed.Text.Trim();
        edit.UseGoogle=useGoogle.Checked;
        if(googleBusy){tabs.SelectedIndex=6;return;}
        if(edit.UseGoogle && (account==null || !account.Calendars.Any(x=>x.Selected))){
            tabs.SelectedIndex=6;googleStatus.Text=ui["SignInAndSelect"];return;
        }
        if(!edit.UseGoogle && edit.UseCalendar && !Agenda.Valid(link)){
            tabs.SelectedIndex=5;calendarStatus.Text=ui["PrivateIcal"];return;
        }
        if(edit.UseCalendar && !edit.Enabled[1] && edit.Enabled[1]!=originalDate && originalCalendar)edit.UseCalendar=false;
        if(edit.UseCalendar && !edit.Enabled[1]){
            tabs.SelectedIndex=0;MessageBox.Show(this,ui["EnableCalendarWidget"]);return;
        }
        try{
            edit.Language=languageCodes[languages.SelectedIndex];
            if(account!=null)edit.GoogleKey=account.Seal();
            edit.CalendarKey=Agenda.Protect(link);edit.Save(auto.Checked);
        }catch(Exception ex){MessageBox.Show(this,ex.Message,ui["SaveFailed"]);return;}
        apply(edit);Close();
    }
}
