using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class GalaxyIntro : System.Windows.Forms.Form {
    IntPtr host;
    readonly System.Drawing.Rectangle initialBounds;
    internal static bool UseGpu { get { return Environment.GetEnvironmentVariable("CODEX_WALLPAPER_SOFTWARE")!="1"; } }
    internal static void WarmUp() {
        if(UseGpu) System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            try { GpuIntro.PrepareShaders(); } catch(Exception ex) { Trace.WriteLine(ex); }
        });
        GalaxyParticles.ForTier(DisplayProfile.Read(IntPtr.Zero).Tier);
    }
    readonly GalaxyScene scene;
    readonly bool preview;
    readonly Window backing;
    readonly Func<bool> playbackVisible;
    internal IntPtr BackingHandle {get; private set;}
    int backingAlpha=100;
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    double readyAt = -1;
    bool previousReady;
    double liveAt=-1;
    readonly bool expectWallpaper;
    internal IntPtr Host { get { return host; } }
    readonly System.Windows.Forms.Timer frameTimer = new System.Windows.Forms.Timer { Interval=15 };
    IntroSurface surface;
    GpuIntro gpu;
    System.Drawing.Rectangle displayBounds;
    System.Threading.RegisteredWaitHandle frameWait;
    int queued;
    volatile bool software=!UseGpu;
    internal event EventHandler ContentRendered;
    bool presented;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override System.Windows.Forms.CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle |= (software?0x80000:0x200000) | 0x20 | 0x8000000 | 0x80; return p; }
    }
    protected override void OnPaintBackground(System.Windows.Forms.PaintEventArgs e) { }
    protected override void OnPaint(System.Windows.Forms.PaintEventArgs e) { }
    volatile bool closed;
    internal IntPtr WindowHandle {get; private set;}

    internal GalaxyIntro(IntPtr target,bool demonstration,Func<bool> playbackVisible,System.Drawing.Rectangle initialBounds=default(System.Drawing.Rectangle),string poster=null,double strength=0,bool expectWallpaper=false) {
        this.initialBounds=initialBounds;
        this.expectWallpaper=expectWallpaper;
        host=target; preview=demonstration; this.playbackVisible=playbackVisible;
        FormBorderStyle=System.Windows.Forms.FormBorderStyle.None;
        ShowInTaskbar=false; StartPosition=System.Windows.Forms.FormStartPosition.Manual;
        scene=new GalaxyScene();
        if(poster!=null) scene.LoadPoster(poster,strength);
        WindowHandle=Handle;
        if(host!=IntPtr.Zero) Native.AttachPlaybackWindow(WindowHandle,host);
        // Keep chat text behind a dark backing. The existing player stays between
        // this backing and the particle window, with its current time and opacity.
        backing=new Window {WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize,
            Background=GalaxyScene.Sky, ShowActivated=false, ShowInTaskbar=false, Focusable=false};
        var underlay=new WindowInteropHelper(backing);if(host!=IntPtr.Zero) underlay.Owner=host;
        BackingHandle=underlay.EnsureHandle(); Native.Blend(BackingHandle,100);
        Align(); FormClosed+=delegate {
            closed=true;
            StopPacing();
            frameTimer.Dispose();
            if(gpu!=null) gpu.Dispose();
            if(surface!=null) surface.Dispose();
            backing.Close();
        };
        if(host==IntPtr.Zero) { backing.Topmost=true; TopMost=true; }
        backing.Show(); Show(); Align(); elapsed.Restart();
        frameTimer.Tick+=Frame;
        if(software) frameTimer.Start();
        else BeginInvoke((Action)NextFrame);
    }
    void StopPacing() {
        if(frameWait!=null) frameWait.Unregister(null);
        frameWait=null;
    }
    void NextFrame() {
        System.Threading.Interlocked.Exchange(ref queued,0);
        if(!closed && !software) Frame(null,EventArgs.Empty);
    }
    void Pace() {
        // Wait away from the UI thread. At most one render can be queued,
        // even if activation or a live resize temporarily blocks the dispatcher.
        var ui=backing.Dispatcher;
        Action render=NextFrame;
        frameWait=System.Threading.ThreadPool.RegisterWaitForSingleObject(gpu.Available,delegate {
            if(closed || software || System.Threading.Interlocked.Exchange(ref queued,1)!=0) return;
            ui.BeginInvoke(render);
        },null,200,false);
    }
    internal void Attach(IntPtr target) {
        host=target;
        new WindowInteropHelper(backing).Owner=host;
        Native.AttachPlaybackWindow(WindowHandle,host);
        Align(); backing.Topmost=false; TopMost=false;
        Native.StackAbove(BackingHandle,host); Native.StackAbove(WindowHandle,BackingHandle);
    }
    void Align() {
        var r=host==IntPtr.Zero ? initialBounds : Native.ClientBounds(host);
        if(Native.NeedsPlacement(BackingHandle,r))
            Native.SetWindowPos(BackingHandle,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x14);
        if(Native.NeedsPlacement(WindowHandle,r))
            Native.SetWindowPos(WindowHandle,IntPtr.Zero,r.X,r.Y,r.Width,r.Height,0x14);
    }
    internal void ReportContent(bool ready) {
        if(preview || closed) return;
        if(!ready && readyAt>=0) {
            readyAt=-1;
        } else if(ready && previousReady && readyAt<0) readyAt=elapsed.Elapsed.TotalSeconds;
        previousReady=ready;
    }
    void Frame(object sender,EventArgs args) {
        if(closed) return;
        if(host==IntPtr.Zero ? elapsed.Elapsed.TotalSeconds>30 : !Native.IsDisplayed(host)) { Close(); return; }
        Align();
        double t=presented ? elapsed.Elapsed.TotalSeconds : 0;
        double sceneTime=t,fade=0;
        if(Native.GetForegroundWindow()==host && Native.EscapeDown()) { Close(); return; }
        const double formed=2.66+.95;
        if(playbackVisible()) { if(liveAt<0) liveAt=t; } else liveAt=-1;
        scene.LiveMix=liveAt<0?0:GalaxyScene.Ease((t-liveAt)/.45);
        scene.WallpaperReveal=GalaxyScene.Ease((t-formed)/1.15);
        if(preview) fade=GalaxyScene.Ease((t-5.25)/.35);
        else if(readyAt>=0) {
            double handoff=Math.Max(readyAt,GalaxyScene.SeparationEnd+.85);
            if(expectWallpaper) handoff=Math.Max(handoff,liveAt>=0?liveAt+.45:readyAt+6);
            fade=GalaxyScene.Ease((t-handoff)/.32);
        }
        // During a slow launch the final tableau keeps moving at full opacity.
        if(fade>=1) { Close(); return; }
        scene.Time=sceneTime;

        var bounds=Native.ClientBounds(WindowHandle);
        if(bounds.Width<=0 || bounds.Height<=0) return;
        if(!software) {
            try {
                if(gpu==null) {
                    gpu=new GpuIntro(WindowHandle,bounds.Width,bounds.Height,DisplayProfile.Read(WindowHandle).Tier);
                    Pace();
                } else if(bounds!=displayBounds) gpu.SelectTier(DisplayProfile.Read(WindowHandle).Tier);
                displayBounds=bounds;
                gpu.Render(bounds.Width,bounds.Height,scene,1-fade);
            } catch(Exception ex) {
                Trace.WriteLine(ex);
                StopPacing();
                if(gpu!=null) gpu.Dispose();
                gpu=null; software=true;
                Native.UseLayeredWindow(WindowHandle);
                frameTimer.Start();
            }
        }
        if(software && (surface==null || surface.Size!=bounds.Size)) {
            var replacement=new IntroSurface(bounds.Size);
            if(surface!=null) surface.Dispose();
            surface=replacement;
        }
        try {
            if(software) {
                var target=HwndSource.FromHwnd(BackingHandle).CompositionTarget;
                surface.Present(WindowHandle,bounds.Location,scene,target.TransformToDevice.M11,1-fade);
            }
        } catch (System.ComponentModel.Win32Exception) {
            // The desktop or window can disappear during a display-mode change.
            Close();
            return;
        }
        if(!presented) {
            presented=true; elapsed.Restart();
            if(ContentRendered!=null) ContentRendered(this,EventArgs.Empty);
        }
        int alpha=(int)Math.Round(100*(1-fade));
        if(alpha!=backingAlpha) { Native.Blend(BackingHandle,alpha); backingAlpha=alpha; }
    }
}

internal sealed class GalaxyScene : System.Windows.Threading.DispatcherObject {
    internal double Time,WallpaperReveal,LiveMix;
    ImageBrush posterBrush;
    internal BitmapSource Poster { get { return posterBrush==null?null:posterBrush.ImageSource as BitmapSource; } }
    internal double PosterStrength { get { return posterBrush==null?0:posterBrush.Opacity; } }
    internal void LoadPoster(string path,double strength) {
        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            try {
                var image=new BitmapImage();
                using(var stream=System.IO.File.OpenRead(path)) {
                    image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=960; image.StreamSource=stream; image.EndInit(); image.Freeze();
                }
                var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill,Opacity=strength};
                brush.Freeze(); Dispatcher.BeginInvoke((Action)delegate { posterBrush=brush; });
            } catch(System.IO.IOException) {} catch(NotSupportedException) {} catch(FormatException) {}
              catch(UnauthorizedAccessException) {} catch(System.Runtime.InteropServices.COMException) {}
        });
    }
    internal static double Ease(double t) {t=Math.Max(0,Math.Min(1,t));return t*t*(3-2*t);}

    internal static readonly Brush Sky=new SolidColorBrush(Color.FromRgb(5,10,22));
    internal const double SeparationStart=3.65, SeparationDuration=.86, SeparationEnd=SeparationStart+SeparationDuration;
    internal static double Separation(double t) { return Ease((t-SeparationStart)/SeparationDuration); }
    internal static double KnotAngle(double t) { return .105*Math.Max(0,t-2.65); }
    internal static double LogoSize(double w,double h) { return Math.Min(h*126/1080,w*.18); }
    internal void Draw(DrawingContext d,double w,double h) {
        d.PushOpacity(1-WallpaperReveal*LiveMix);
        d.DrawRectangle(Sky,null,new Rect(0,0,w,h));
        d.DrawRectangle(Nebula,null,new Rect(-w*.14,-h*.28,w*1.20,h*1.17));
        d.DrawRectangle(Violet,null,new Rect(w*.34,h*.12,w*.78,h*1.07));
        d.PushTransform(new RotateTransform(-23,w*.5,h*.48));
        d.DrawEllipse(StarBand,null,new Point(w*.5,h*.48),w*.72,h*.12); d.Pop();
        if(posterBrush!=null && WallpaperReveal>0) {
            d.PushOpacity(WallpaperReveal); d.DrawRectangle(posterBrush,null,new Rect(0,0,w,h)); d.Pop();
        }
        d.Pop();
        double flash=Ease((Time-2.39)/.34)*(1-Ease((Time-2.76)/.73));
        double halo=Math.Min(w,h)*(.22+.12*flash);
        d.PushOpacity(.30*(1-Ease((Time-2.66)/.95))+.65*flash);
        d.DrawEllipse(Core,null,new Point(w*.5,h*.5),halo,halo*.58); d.Pop();
    }
    static RadialGradientBrush Cloud(Color center,Color edge) {
        var brush=new RadialGradientBrush(center,edge); brush.Freeze(); return brush;
    }
    static readonly Brush Nebula=Cloud(Color.FromArgb(215,22,42,76),Color.FromArgb(0,20,35,65));
    static readonly Brush Violet=Cloud(Color.FromArgb(170,39,24,60),Color.FromArgb(0,32,21,55));
    static readonly Brush StarBand=Cloud(Color.FromArgb(47,89,102,157),Color.FromArgb(0,42,60,107));
    static readonly Brush Core=Cloud(Color.FromArgb(205,137,186,245),Color.FromArgb(0,66,89,151));
}
