using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Threading;

sealed class PhotoAlbum : IDisposable {
    readonly int W,H,interval;
    public readonly Rectangle Frame;
    readonly string folder;
    static readonly string[] extensions={".jpg",".jpeg",".png",".bmp",".gif"};
    readonly object watcherLock=new object();
    FileSystemWatcher watcher;
    bool disposed;
    int changed,watcherFailed;
    long nextScan;
    public PhotoAlbum(string folder,int seconds=300,bool full=false){
        this.folder=folder;interval=seconds;
        W=full?932:360;H=612;
        Frame=new Rectangle(946-W,14,W,H);
    }
    public sealed class Slide {
        public Bitmap Image;
        public string Path;
        public long Version, Since;
    }
    Slide current=new Slide();
    Bitmap previous,blend;
    GraphicsPath outline;
    long transition;
    public bool Animating {get{return current.Image==null || previous!=null;}}
    public int AnimationInterval {get{return previous!=null?80:200;}}

    public bool Matches(string path,int seconds,bool full){
        return folder==path && interval==seconds && (W==932)==full;
    }
    public bool ShouldScan(long now){
        bool folderChanged=Interlocked.Exchange(ref changed,0)!=0;
        if(now<nextScan && !folderChanged)return false;
        long rotation=current.Since+interval;
        nextScan=current.Image!=null && rotation>now?Math.Min(now+30,rotation):now+30;
        return true;
    }
    void WatchFolder(){
        lock(watcherLock){
            if(disposed || watcher!=null && Volatile.Read(ref watcherFailed)==0)return;
        }
        FileSystemWatcher candidate=null;
        try{
            if(!Directory.Exists(folder))return;
            candidate=new FileSystemWatcher(folder){NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
            candidate.Created+=FileChanged;
            candidate.Changed+=FileChanged;
            candidate.Deleted+=FileChanged;
            candidate.Renamed+=(s,e)=>{FileChanged(s,e);if(Supported(e.OldFullPath))Interlocked.Exchange(ref changed,1);};
            candidate.Error+=(s,e)=>{Interlocked.Exchange(ref watcherFailed,1);Interlocked.Exchange(ref changed,1);};
            Interlocked.Exchange(ref watcherFailed,0);
            candidate.EnableRaisingEvents=true;
            lock(watcherLock){
                if(disposed)return;
                var old=watcher;
                watcher=candidate;
                candidate=old;
            }
        }catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
            || ex is System.ComponentModel.Win32Exception || ex is NotSupportedException){
            // The periodic scan also covers folders for which notifications are unavailable.
            Interlocked.Exchange(ref watcherFailed,1);
        }finally{candidate?.Dispose();}
    }
    static bool Supported(string path){
        return extensions.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    }
    void FileChanged(object sender,FileSystemEventArgs e){
        if(Supported(e.FullPath))Interlocked.Exchange(ref changed,1);
    }

    // Called on one background worker. Keep the current slide until it changes or expires.
    public Slide Scan(long now){
        WatchFolder();
        var shown=current;
        try {
            var files=new DirectoryInfo(folder).GetFiles()
                .Where(f=>extensions.Contains(f.Extension,StringComparer.OrdinalIgnoreCase))
                .OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ToArray();
            int index=Array.FindIndex(files,f=>f.FullName==shown.Path);
            bool same=index>=0 && files[index].LastWriteTimeUtc.Ticks==shown.Version;
            if(same && now-shown.Since<interval) return null;
            int start=index<0?0:same?index+1:index;
            for(int i=0;i<files.Length;i++){
                var file=files[(start+i)%files.Length];
                if(same && file.FullName==shown.Path) return null;
                try {
                    return new Slide{Path=file.FullName,Version=file.LastWriteTimeUtc.Ticks,Since=now,Image=Read(file.FullName)};
                } catch(Exception){ /* Skip corrupt or partially copied photos. */ }
            }
        } catch(IOException){} catch(UnauthorizedAccessException){}
        return shown.Image==null?null:new Slide();
    }

    Bitmap Read(string path){
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var src=Image.FromStream(stream)){
            if(src.PropertyIdList.Contains(0x112)){
                var value=src.GetPropertyItem(0x112).Value[0];
                int[] rotations={0,0,4,2,6,5,1,7,3};
                if(value<rotations.Length)src.RotateFlip((RotateFlipType)rotations[value]);
            }
            var tile=new Bitmap(W,H);
            try{
                using(var g=Graphics.FromImage(tile)){
                    g.Clear(Color.Black);
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    float scale=Math.Max((float)W/src.Width,(float)H/src.Height);
                    float w=src.Width*scale,h=src.Height*scale;
                    g.DrawImage(src,(W-w)/2,(H-h)/2,w,h);
                }
                return tile;
            }catch{
                tile.Dispose();
                throw;
            }
        }
    }

    public void Apply(Slide slide,long ms){
        previous?.Dispose();
        previous=current.Image;
        current=slide;
        transition=ms;
        if(current.Image==null)EndTransition();
        else nextScan=Math.Min(nextScan,slide.Since+interval);
    }
    public bool Draw(Graphics g,long ms){
        if(current.Image==null)return false;
        float opacity=Math.Min(1,(ms-transition)/Math.Min(3000f,interval*900f));
        opacity=opacity*opacity*(3-2*opacity);
        if(previous!=null && opacity>=1)EndTransition();
        if(outline==null){
            outline=new GraphicsPath();
            outline.AddArc(Frame.Left,Frame.Top,96,96,180,90);
            outline.AddArc(Frame.Right-96,Frame.Top,96,96,270,90);
            outline.AddArc(Frame.Right-96,Frame.Bottom-96,96,96,0,90);
            outline.AddArc(Frame.Left,Frame.Bottom-96,96,96,90,90);
            outline.CloseFigure();
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(previous==null)Fill(g,current.Image);
        else {
            if(blend==null)blend=new Bitmap(W,H);
            using(var canvas=Graphics.FromImage(blend))
            using(var attr=new ImageAttributes()){
                canvas.DrawImageUnscaled(previous,0,0);
                attr.SetColorMatrix(new ColorMatrix{Matrix33=opacity});
                canvas.DrawImage(current.Image,new Rectangle(0,0,W,H),0,0,W,H,GraphicsUnit.Pixel,attr);
            }
            Fill(g,blend);
        }
        return true;
    }
    void EndTransition(){
        previous?.Dispose();previous=null;
        blend?.Dispose();blend=null;
    }
    void Fill(Graphics g,Bitmap tile){
        using(var brush=new TextureBrush(tile,WrapMode.Clamp)){
            brush.TranslateTransform(Frame.Left,Frame.Top);
            g.FillPath(brush,outline);
        }
    }
    public void Dispose(){
        FileSystemWatcher activeWatcher;
        lock(watcherLock){
            if(disposed)return;
            disposed=true;
            activeWatcher=watcher;
            watcher=null;
        }
        activeWatcher?.Dispose();
        EndTransition();
        current.Image?.Dispose();
        outline?.Dispose();
    }
}





