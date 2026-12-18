using System;
using System.Drawing;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;

sealed class ConnectionAlert {
    long lost=-1;
    public long Until {get;private set;}
    public bool Down {get;private set;}
    public bool Active => Down || Until!=0;
    public string Duration(long ms){
        var t=TimeSpan.FromMilliseconds(Math.Max(0,ms-lost));
        return ((long)t.TotalMinutes).ToString("00")+":"+t.Seconds.ToString("00");
    }
    public void Observe(bool online,long ms){
        if(online){
            if(Down)Until=ms+3000;
            lost=-1;Down=false;
        }else{
            Until=0;
            if(lost<0)lost=ms;
            Down=ms-lost>=5000;
        }
    }
    public bool Expire(long ms){
        if(Until==0 || ms<Until)return false;
        Until=0;return true;
    }
}

sealed class HeatAlert {
    sealed class Sensor {
        long since=-1;
        bool hot;
        public bool Update(int value,int limit,long ms){
            if(value<limit-(hot?5:0)){since=-1;hot=false;}
            else if(since<0)since=ms;
            else if(ms-since>=10000)hot=true;
            return hot;
        }
    }
    readonly Sensor cpu=new Sensor(),gpu=new Sensor();
    public string Device {get;private set;}
    public int Degrees {get;private set;}
    public bool Observe(int c,int g,long ms,int cpuLimit=95,int gpuLimit=85){
        bool a=cpu.Update(c,cpuLimit,ms),b=gpu.Update(g,gpuLimit,ms);
        string name=a && (!b || c-cpuLimit>=g-gpuLimit)?"CPU":b?"GPU":null;
        int temp=name=="CPU"?c:name=="GPU"?g:0;
        bool changed=name!=Device || temp!=Degrees;
        Device=name;Degrees=temp;
        return changed;
    }
}

sealed class Temperatures {
    public int Cpu,Gpu;
}

sealed class TemperatureReader {
    readonly Stopwatch clock=Stopwatch.StartNew();
    long nextNvml,nextLibre,nextOpen;
    const int RetryUnavailable=5*60*1000;

    // NVML is installed by the NVIDIA driver in System32.

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device,uint sensor,out uint value);
    static bool ReadNvidia(Temperatures readings){
        if(nvmlInit_v2()!=0)return false;
        try{
            for(uint i=0;nvmlDeviceGetHandleByIndex_v2(i,out var device)==0;i++)
                if(nvmlDeviceGetTemperature(device,0,out uint t)==0 && t<150)readings.Gpu=Math.Max(readings.Gpu,(int)t);
        }finally{nvmlShutdown();}
        return readings.Gpu>0;
    }
    static void ReadMonitor(string provider,Temperatures readings){
        using(var query=new ManagementObjectSearcher(@"root\"+provider,
            "SELECT Identifier,Value FROM Sensor WHERE SensorType='Temperature'",
            new EnumerationOptions{Timeout=TimeSpan.FromSeconds(2)}))
        using(var rows=query.Get()){
            foreach(ManagementObject row in rows)using(row){
                string id=(row["Identifier"] as string ?? "").ToLowerInvariant();
                int t=Convert.ToInt32(row["Value"]);
                if(t<=0 || t>=150)continue;
                if(id.Contains("cpu"))readings.Cpu=Math.Max(readings.Cpu,t);
                // GPU sensor 0 is the core, not the memory or hot spot.
                if(id.Contains("gpu") && id.EndsWith("/temperature/0"))readings.Gpu=Math.Max(readings.Gpu,t);
            }
        }
    }
    void ProbeMonitor(string provider,Temperatures readings,long now,ref long next){
        if(now<next || (readings.Cpu>0 && readings.Gpu>0))return;
        try{ReadMonitor(provider,readings);}
        catch(ManagementException){next=now+RetryUnavailable;}
        catch(COMException){next=now+RetryUnavailable;}
        catch(UnauthorizedAccessException){next=now+RetryUnavailable;}
    }

    public Temperatures Read(){
        var readings=new Temperatures();
        long now=clock.ElapsedMilliseconds;
        if(now>=nextNvml){
            try{if(!ReadNvidia(readings))nextNvml=now+RetryUnavailable;}
            catch(DllNotFoundException){nextNvml=now+RetryUnavailable;}
            catch(EntryPointNotFoundException){nextNvml=now+RetryUnavailable;}
            catch(BadImageFormatException){nextNvml=now+RetryUnavailable;}
        }
        ProbeMonitor("LibreHardwareMonitor",readings,now,ref nextLibre);
        ProbeMonitor("OpenHardwareMonitor",readings,now,ref nextOpen);
        return readings;
    }
}

partial class Dashboard {
    readonly TemperatureReader temperatureReader=new TemperatureReader();
    Temperatures latest=new Temperatures();
    void UpdateSensorPanel(){
        if(preferences==null)return;
        string status=!options.Enabled[3]?"SensorWidgetOff":readingHeat && nextHeat==0?"SensorIdle":
            latest.Cpu>0 || latest.Gpu>0?"SensorAvailable":"SensorUnavailable";
        preferences.ShowSensors(latest.Cpu,latest.Gpu,status);
    }
    ConnectionAlert connection=new ConnectionAlert();
    HeatAlert heat=new HeatAlert();
    bool readingHeat;
    long nextHeat;
    internal static bool? Online(){
        try{
            var profile=NetworkInformation.GetInternetConnectionProfile();
            return profile!=null && profile.GetNetworkConnectivityLevel()==NetworkConnectivityLevel.InternetAccess;
        }catch(Exception){return null;}
    }
    void CheckAlerts(long ms){
        if(HasCalendar && Online() is bool online){
            bool down=connection.Down,active=connection.Active;
            connection.Observe(online,ms);
            if(down && online && !calendarError)refreshAt=DateTime.MinValue;
            if(connection.Down || down || active!=connection.Active)Redraw(BoardPart.Date);
        }
    }
    async void ReadHeat(){
        readingHeat=true;
        var current=heat;
        Temperatures t;
        try{t=await Task.Run(temperatureReader.Read);}
        catch(Exception){t=new Temperatures();}
        finally{readingHeat=false;}
        long ms=clock.ElapsedMilliseconds;
        if(IsDisposed || current!=heat)return;
        nextHeat=ms+5000;
        latest=t;
        UpdateSensorPanel();
        if(heat.Observe(t.Cpu,t.Gpu,ms,options.CpuAlert,options.GpuAlert))Redraw(BoardPart.System);
    }
    void DrawHeat(Graphics g,Rectangle r){
        Box(g,Color.FromArgb(229,40,49),r.X,r.Y,r.Width,r.Height,48);
        float s=Math.Min(r.Width,r.Height)/274f,x=r.X+(r.Width-274*s)/2,y=r.Y+(r.Height-274*s)/2;
        Label(g,heat.Device,Paper,x+26*s,y+34*s,222*s,25*s,true);
        Label(g,heat.Degrees+"°",Paper,x+23*s,y+82*s,228*s,103*s,true);
        Label(g,ui["Overheat"],Paper,x+26*s,y+214*s,222*s,23*s,true);
    }
    void DrawConnection(Graphics g,float x,float w,float h){
        bool down=connection.Down;
        var color=down?Color.FromArgb(255,182,55):Color.FromArgb(70,225,137);
        Box(g,color,x,0,w,h,48);
        Box(g,down?Color.FromArgb(35,24,9):Color.FromArgb(6,35,22),x+3,3,w-6,h-6,45);
        float cx=x+w/2,cy=h/2;
        using(var p=new Pen(color,8){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
            if(down){
                for(int r=24;r<=62;r+=19)g.DrawArc(p,cx-r,cy-41-r,2*r,2*r,226,88);
                Oval(g,color,cx-6,cy-47,12,12);
                g.DrawLine(p,cx-40,cy-111,cx+40,cy-31);
            }else{
                g.DrawEllipse(p,cx-47,cy-89,94,94);
                g.DrawLines(p,new[]{new PointF(cx-23,cy-42),new PointF(cx-6,cy-25),new PointF(cx+25,cy-59)});
            }
        }
        Label(g,ui[down?"NoInternet":"Restored"],color,x+25,cy+(down?-2:34),w-50,38,true);
        if(down)Label(g,connection.Duration(clock.ElapsedMilliseconds),Paper,x+25,cy+69,w-50,40,true);
    }
}
