using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using Windows.Media.Control;
using Windows.Storage.Streams;

sealed class SpotifyReader : IDisposable {
    readonly object subscriptions=new object();
    GlobalSystemMediaTransportControlsSessionManager manager;
    GlobalSystemMediaTransportControlsSession[] sessions=new GlobalSystemMediaTransportControlsSession[0];
    GlobalSystemMediaTransportControlsSession mediaSession;
    GlobalSystemMediaTransportControlsSessionMediaProperties media;
    bool disposed;
    int changed=1,sessionsChanged=1,mediaChanged=1;

    public bool HasChanges {get{return Volatile.Read(ref changed)!=0;}}
    internal static bool IsSpotify(string source){
        if(String.IsNullOrEmpty(source))return false;
        return source.Equals("Spotify",StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("SpotifyAB.SpotifyMusic_",StringComparison.OrdinalIgnoreCase)
            || source.Equals("Spotify.exe",StringComparison.OrdinalIgnoreCase)
            || source.EndsWith(@"\Spotify.exe",StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Active(string id,GlobalSystemMediaTransportControlsSessionPlaybackStatus state){
        return IsSpotify(id) && state==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    }
    public async Task<Track> Read(string cachedKey,CancellationToken cancel,bool resync=false){
        Interlocked.Exchange(ref changed,0);
        if(manager==null){
            var ready=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel);
            lock(subscriptions){
                if(disposed)return null;
                manager=ready;
                manager.SessionsChanged+=SessionListChanged;
            }
        }
        GlobalSystemMediaTransportControlsSession session;
        lock(subscriptions){
            if(disposed)return null;
            if(Interlocked.Exchange(ref sessionsChanged,0)!=0 || resync){
                var available=manager.GetSessions().Where(s=>IsSpotify(s.SourceAppUserModelId)).ToArray();
                UnsubscribeSessions();
                sessions=available;
                foreach(var item in sessions){
                    item.PlaybackInfoChanged+=PlaybackChanged;
                    item.MediaPropertiesChanged+=MetadataChanged;
                    item.TimelinePropertiesChanged+=TimelineChanged;
                }
            }
            session=sessions.FirstOrDefault(s=>s.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        }
        if(session==null){
            mediaSession=null;
            media=null;
            return null;
        }
        bool reload=Interlocked.Exchange(ref mediaChanged,0)!=0 || session!=mediaSession || resync;
        if(reload){
            media=await session.TryGetMediaPropertiesAsync().AsTask(cancel);
            mediaSession=session;
        }
        var meta=media;
        var info=session.GetPlaybackInfo();
        if(meta==null || info==null || !Active(session.SourceAppUserModelId,info.PlaybackStatus))return null;
        var song=new Track{Title=Clean(meta.Title,null),Artist=Clean(meta.Artist,meta.AlbumArtist)};
        song.Key=song.Title+"\n"+song.Artist+"\n"+meta.AlbumTitle;
        var timeline=session.GetTimelineProperties();
        if(timeline!=null){
            song.Duration=(timeline.EndTime-timeline.StartTime).TotalSeconds;
            song.TimelineUpdated=timeline.LastUpdatedTime;
            song.Rate=info.PlaybackRate??1;
            var age=(DateTimeOffset.UtcNow-song.TimelineUpdated.Value).TotalSeconds;
            song.Position=Track.Elapsed((timeline.Position-timeline.StartTime).TotalSeconds,age,song.Rate,song.Duration);
        }
        if(reload && song.Key!=cachedKey && meta.Thumbnail!=null){
            try{
                using(var data=await meta.Thumbnail.OpenReadAsync().AsTask(cancel)){
                    if(data.Size>0 && data.Size<=8*1024*1024)
                        using(var stream=data.AsStreamForRead())song.Art=Track.Cover(stream);
                }
            }catch(Exception){ /* Artwork is optional. */ }
        }
        return song;
    }
    void SessionListChanged(GlobalSystemMediaTransportControlsSessionManager _,SessionsChangedEventArgs args){
        Interlocked.Exchange(ref sessionsChanged,1);
        Interlocked.Exchange(ref changed,1);
    }
    void MetadataChanged(GlobalSystemMediaTransportControlsSession _,MediaPropertiesChangedEventArgs args){
        Interlocked.Exchange(ref mediaChanged,1);
        Interlocked.Exchange(ref changed,1);
    }
    void PlaybackChanged(GlobalSystemMediaTransportControlsSession _,PlaybackInfoChangedEventArgs args){
        Interlocked.Exchange(ref changed,1);
    }
    void TimelineChanged(GlobalSystemMediaTransportControlsSession _,TimelinePropertiesChangedEventArgs args){
        Interlocked.Exchange(ref changed,1);
    }
    void UnsubscribeSessions(){
        foreach(var item in sessions){
            item.PlaybackInfoChanged-=PlaybackChanged;
            item.MediaPropertiesChanged-=MetadataChanged;
            item.TimelinePropertiesChanged-=TimelineChanged;
        }
    }
    public void Dispose(){
        lock(subscriptions){
            if(disposed)return;
            disposed=true;
            if(manager!=null)manager.SessionsChanged-=SessionListChanged;
            UnsubscribeSessions();
            sessions=Array.Empty<GlobalSystemMediaTransportControlsSession>();
        }
    }
    static string Clean(string value,string fallback){
        string s=String.IsNullOrWhiteSpace(value)?fallback:value;
        if(String.IsNullOrWhiteSpace(s))return "";
        return s.Replace('\n',' ').Replace('\r',' ').Trim();
    }
}

sealed class Track {
    public string Key,Title,Artist;
    public double Position,Duration,Rate=1;
    public DateTimeOffset? TimelineUpdated;
    public long CaptionUntil,ObservedAt;
    public Bitmap Art;
    public static double Elapsed(double offset,double age,double rate,double duration){
        if(duration<=0)return 0;
        if(age<0 || age>duration)age=0;
        return Math.Max(0,Math.Min(duration,offset+age*rate));
    }
    public static Bitmap Cover(Stream stream){
        using(var image=Image.FromStream(stream)){
            if(image.Width>4096 || image.Height>4096)return null;
            var size=Math.Min(image.Width,image.Height);
            int pixels=Math.Min(612,size); // Maximum artwork size on the logical dashboard.
            var art=new Bitmap(pixels,pixels);
            try{
                using(var g=Graphics.FromImage(art)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new Rectangle(0,0,pixels,pixels),(image.Width-size)/2,(image.Height-size)/2,size,size,GraphicsUnit.Pixel);
                }
                return art;
            }catch{
                art.Dispose();
                throw;
            }
        }
    }
}

partial class Dashboard {
    SpotifyReader spotify;
    Track song;
    CancellationTokenSource musicRead;
    long spotifyPollAt;
    bool captionVisible;
    bool ShowsSpotify {get{return song!=null && (song.Art!=null || captionVisible);}}
    void SetTrack(Track next){
        bool wasShown=ShowsSpotify,wasCaptionVisible=captionVisible;
        var old=song;
        if(next!=null){
            bool same=song!=null && song.Key==next.Key;
            if(same && next.Art==null)next.Art=song.Art;
            long now=next.ObservedAt=clock.ElapsedMilliseconds;
            next.CaptionUntil=now+(long)(1000*Math.Max(0,10-next.Position));
            // A missing or frozen Windows timeline must not restart the intro each second.
            if(same){
                double expected=old.Position;
                if(old.TimelineUpdated.HasValue && next.TimelineUpdated>old.TimelineUpdated)
                    expected=Track.Elapsed(old.Position,(now-old.ObservedAt)/1000.0,old.Rate,old.Duration);
                if(next.Position>=expected-0.5)next.CaptionUntil=Math.Min(next.CaptionUntil,old.CaptionUntil);
            }
            captionVisible=now<next.CaptionUntil;
        }else captionVisible=false;
        if(old?.Art!=null && old.Art!=next?.Art)old.Art.Dispose();
        song=next;
        if(wasShown!=ShowsSpotify)oldTotal=0;
        if(wasShown!=ShowsSpotify || wasCaptionVisible!=captionVisible || old?.Art!=next?.Art
            || captionVisible && (old?.Title!=next.Title || old?.Artist!=next.Artist))Redraw(BoardPart.System);
    }
    void StopSpotify(){
        musicRead?.Cancel();
        spotify?.Dispose();
        spotify=null;
        spotifyPollAt=0;
        SetTrack(null);
    }
    async void CheckSpotify(long now){
        if(musicRead!=null || !options.Enabled[3] || !options.Spotify)return;
        bool resync=now>=spotifyPollAt;
        if(!resync && (spotify==null || !spotify.HasChanges))return;
        if(resync)spotifyPollAt=now+30000;
        var reader=spotify??(spotify=new SpotifyReader());
        var key=song!=null && song.Art!=null?song.Key:null;
        using(var timeout=new CancellationTokenSource(3000)){
            musicRead=timeout;
            try{
                var result=await Task.Run(()=>reader.Read(key,timeout.Token,resync));
                if(reader!=spotify){result?.Art?.Dispose();return;}
                SetTrack(result);
                ScheduleTick(clock.ElapsedMilliseconds);
            }catch(Exception){
                if(reader==spotify){
                    StopSpotify();
                    spotifyPollAt=clock.ElapsedMilliseconds+10000;
                }
            }finally{musicRead=null;}
        }
    }
    void DrawSpotify(Graphics g,Track track,Rectangle bounds,bool showCaption){
        g.TranslateTransform(bounds.Left,bounds.Top);
        int w=bounds.Width,h=bounds.Height;
        using(var path=new GraphicsPath()){
            path.AddArc(0,0,96,96,180,90);path.AddArc(w-96,0,96,96,270,90);
            path.AddArc(w-96,h-96,96,96,0,90);path.AddArc(0,h-96,96,96,90,90);
            path.CloseFigure();
            if(track.Art!=null){
                using(var brush=new TextureBrush(track.Art,WrapMode.TileFlipXY)){
                    float scale=Math.Max((float)w/track.Art.Width,(float)h/track.Art.Height);
                    brush.TranslateTransform((w-track.Art.Width*scale)/2,(h-track.Art.Height*scale)/2);
                    brush.ScaleTransform(scale,scale);
                    g.FillPath(brush,path);
                }
            }else{
                using(var fallback=new LinearGradientBrush(new Rectangle(0,0,w,h),Color.FromArgb(43,119,99),Color.FromArgb(19,31,60),55f))
                    g.FillPath(fallback,path);
            }
            if(!showCaption)return;
            using(var shade=new LinearGradientBrush(new Rectangle(0,0,w,h),Ink,Ink,90f)){
                shade.InterpolationColors=new ColorBlend{
                    Positions=new[]{0f,.26f,.49f,.78f,1f},
                    Colors=new[]{Color.FromArgb(33,Ink),Color.FromArgb(39,Ink),Color.FromArgb(152,Ink),Color.FromArgb(192,Ink),Color.FromArgb(218,Ink)}
                };
                g.FillPath(shade,path);
            }
        }
        float unit=Math.Min(w/270f,h/302f);
        g.ScaleTransform(unit,unit);
        float width=w/unit,height=h/unit;
        float artistY=height-61;
        using(var title=new Font("Segoe UI",30,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var artist=new Font("Segoe UI Semibold",23,GraphicsUnit.Pixel))
        using(var secondary=new SolidBrush(Color.FromArgb(228,230,232)))
        using(var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit,LineAlignment=StringAlignment.Far}){
            float bottom=String.IsNullOrEmpty(track.Artist)?artistY+31:artistY;
            g.DrawString(String.IsNullOrEmpty(track.Title)?ui["Untitled"]:track.Title,title,Brushes.White,new RectangleF(17,bottom-85,width-34,85),format);
            format.FormatFlags=StringFormatFlags.NoWrap;
            g.DrawString(track.Artist,artist,secondary,new RectangleF(18,artistY,width-36,34),format);
        }
    }
}
