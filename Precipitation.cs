using System;
using System.Drawing;

partial class Dashboard {
    class Outlook {
        public long[] time {get;set;}
        public int?[] weather_code {get;set;}
        public double?[] precipitation {get;set;}

        public int Index(long now){
            if(time==null || weather_code==null || time.Length!=weather_code.Length)return -1;
            int i=Array.FindLastIndex(time,t=>t<=now);
            return i>=0 && now-time[i]<900 ? i : -1;
        }
        public string Kind(int i){
            int code=weather_code[i]??0;
            return code<51?null:code>=95?"Storm":Snow(code)?"Snow":code<60?"Drizzle":"Rain";
        }
        public string Event(long now,out int minutes,out bool active){
            minutes=0;
            active=false;
            int i=Index(now);
            if(i<0)return null;
            while(i<time.Length && time[i]<=now+3600 && weather_code[i].HasValue){
                string kind=Kind(i);
                if(kind==null){i++;continue;}
                active=time[i]<=now;
                if(active){
                    while(i<time.Length && weather_code[i].HasValue && Kind(i)==kind)i++;
                    if(i==time.Length || !weather_code[i].HasValue)return kind;
                }
                minutes=(int)((time[i]-now+59)/60);
                return kind;
            }
            return null;
        }
        // Normalize quarter-hour totals to a fixed scale. Interpolate only within wet runs.
        double Level(int i){
            if(i<0 || i>=time.Length || Kind(i)==null)return 0;
            double mm=precipitation!=null && i<precipitation.Length ? precipitation[i]??0 : 0;
            return Math.Min(1,.15+Math.Sqrt(Math.Max(0,mm)/2));
        }
        public float Height(long t){
            int i=Index(t);
            double a=Level(i),b=Level(i+1);
            if(a==0 || b==0)return (float)a;
            return (float)(a+(b-a)*(t-time[i])/900);
        }
    }

    static void WetIcon(Graphics g,string kind,Color fg,Color accent){
        Box(g,fg,0,16,50,18,9);
        Oval(g,fg,23,15,14,14);
        Oval(g,fg,37,22,10,10);
        if(kind=="Storm"){
            using(var brush=new SolidBrush(accent))
                g.FillPolygon(brush,new[]{new Point(24,35),new Point(34,35),new Point(27,44),
                    new Point(35,44),new Point(17,61),new Point(22,49),new Point(15,49)});
            return;
        }
        for(int x=9;x<=41;x+=16){
            if(kind=="Snow"){
                Line(g,accent,1.9f,x,39,x,51);
                Line(g,accent,1.9f,x-5,42,x+5,48);
                Line(g,accent,1.9f,x-5,48,x+5,42);
            }else if(kind=="Drizzle")Oval(g,accent,x,44,2.6f,2.6f);
            else Line(g,accent,5,x+3,41,x-3,52);
        }
    }

    bool DrawPrecipitation(Graphics g,DateTime now,Rectangle r){
        var data=weather.outlook;
        if(data==null)return false;
        long utc=new DateTimeOffset(now).ToUnixTimeSeconds();
        string kind=data.Event(utc,out int minutes,out bool active);
        if(kind==null)return false;
        bool showClock=options.Enabled[0];
        var tint=options.Tint(2);
        var fg=active?Paper:Contrast(tint);
        var accent=!active?fg:kind=="Storm"?Yellow:kind=="Snow"?Color.Azure:Color.Cyan;
        Box(g,tint,r.X,r.Y,r.Width,r.Height,48);
        float scale=Math.Min(r.Width,r.Height)/274f;
        g.TranslateTransform(r.X,r.Y);
        g.ScaleTransform(scale,scale);
        float w=r.Width/scale,h=r.Height/scale;
        if(active)Box(g,Ink,11,11,w-22,h-22,37);
        float top=showClock?h*.5f:0;
        if(showClock){
            if(!active)Box(g,Ink,12,12,w-24,top-28,34);
            Label(g,now.ToString("HH':'mm"),options.Tint(0),30,26,w-60,top-55,false,0,true,true);
        }
        float y=top+(h-top)*(showClock?.24f:.34f);
        var state=g.Save();
        g.TranslateTransform(w*.085f,y-26);
        WetIcon(g,kind,fg,accent);
        g.Restore(state);
        string subtitle=minutes==0?ui["WetNow"]:ui.Format(active?"WetEnd":"WetStart",minutes);
        Label(g,ui[kind],fg,w*.31f,y-23,w*.415f,21,true,-1);
        Label(g,subtitle,accent,w*.31f,y+4,w*.415f,17,false,-1);
        Label(g,Math.Round(weather.temperature_2m).ToString("0")+"°",fg,w*.745f,y-22,w*.2f,44,false,1);
        float bottom=h-(showClock?32:75);
        for(int j=0;j<24;j++){
            float level=data.Height(utc+j*150);
            float x=26+j*(w-52)/23;
            if(level==0)Oval(g,active?Edge:Color.FromArgb(95,fg),x,bottom,3.3f,3.3f);
            else Line(g,accent,6.6f,x,bottom,x,bottom-level*34);
        }
        if(!showClock)Label(g,options.DisplayCity(ui),fg,28,h-53,w-56,24,true);
        return true;
    }
}
