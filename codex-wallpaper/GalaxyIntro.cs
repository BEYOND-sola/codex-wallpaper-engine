using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

internal sealed class GalaxyIntro : Window {
    static readonly Lazy<GalaxyArt> Art = new Lazy<GalaxyArt>(() => new GalaxyArt());
    IntPtr host;
    readonly System.Drawing.Rectangle initialBounds;
    internal static void WarmUp() { var art=Art.Value; }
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
    bool closed;
    internal IntPtr WindowHandle {get; private set;}

    internal GalaxyIntro(IntPtr target,bool demonstration,Func<bool> playbackVisible,System.Drawing.Rectangle initialBounds=default(System.Drawing.Rectangle),string poster=null,double strength=0,bool expectWallpaper=false) {
        this.initialBounds=initialBounds;
        this.expectWallpaper=expectWallpaper;
        host=target; preview=demonstration; this.playbackVisible=playbackVisible;
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        ShowActivated=false; ShowInTaskbar=false; Focusable=false;
        AllowsTransparency=true; Background=Brushes.Transparent;
        scene=new GalaxyScene(Art.Value); Content=scene;
        if(poster!=null) scene.LoadPoster(poster,strength);
        var native=new WindowInteropHelper(this); if(host!=IntPtr.Zero) native.Owner=host;
        WindowHandle=native.EnsureHandle(); Native.MakeOverlay(WindowHandle);
        // Keep chat text behind a dark backing. The existing player stays between
        // this backing and the particle window, with its current time and opacity.
        backing=new Window {WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize,
            Background=GalaxyScene.Sky, ShowActivated=false, ShowInTaskbar=false, Focusable=false};
        var underlay=new WindowInteropHelper(backing);if(host!=IntPtr.Zero) underlay.Owner=host;
        BackingHandle=underlay.EnsureHandle(); Native.Blend(BackingHandle,100);
        Align(); Closed+=delegate { closed=true; CompositionTarget.Rendering-=Frame; backing.Close(); };
        if(host==IntPtr.Zero) { backing.Topmost=true; Topmost=true; }
        backing.Show(); Show(); Align(); elapsed.Restart(); CompositionTarget.Rendering+=Frame;
    }
    internal void Attach(IntPtr target) {
        host=target;
        new WindowInteropHelper(backing).Owner=host;
        new WindowInteropHelper(this).Owner=host;
        Align(); backing.Topmost=false; Topmost=false;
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
        double t=elapsed.Elapsed.TotalSeconds;
        double sceneTime=t,fade=0;
        if(Native.GetForegroundWindow()==host && Native.EscapeDown()) { Close(); return; }
        const double formed=2.66+.95;
        if(playbackVisible()) { if(liveAt<0) liveAt=t; } else liveAt=-1;
        scene.LiveMix=liveAt<0?0:GalaxyScene.Ease((t-liveAt)/.45);
        scene.WallpaperReveal=GalaxyScene.Ease((t-formed)/1.15);
        if(preview) fade=GalaxyScene.Ease((t-5.25)/.35);
        else if(readyAt>=0) {
            double handoff=Math.Max(readyAt,formed+1.15);
            if(expectWallpaper) handoff=Math.Max(handoff,liveAt>=0?liveAt+.45:readyAt+6);
            fade=GalaxyScene.Ease((t-handoff)/.32);
        }
        // During a slow launch the final tableau keeps moving at full opacity.
        if(fade>=1) { Close(); return; }
        scene.Time=sceneTime;

        scene.Opacity=1-fade; scene.InvalidateVisual();
        int alpha=(int)Math.Round(100*(1-fade));
        if(alpha!=backingAlpha) { Native.Blend(BackingHandle,alpha); backingAlpha=alpha; }
    }
}

internal sealed class GalaxyArt {
    internal struct Star {
        internal double Edge,ArmX,ArmY,Dust,Seed,Size,TwinkleSin,TwinkleCos;
        internal Point Knot;
        internal Color Ink;
    }
    internal readonly Star[] Stars=new Star[5750];
    internal readonly Geometry[] Drive;
    internal readonly Pen Upper,Lower,Hub;
    internal readonly double DrivePeriod;
    internal readonly double HubRadius;
    internal readonly Geometry CenterX;
    internal readonly RadialGradientBrush Glow=new RadialGradientBrush();
    static XElement Asset(string name) {
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return XElement.Load(s);
    }
    static Geometry Path(XElement path) {
        var g=Geometry.Parse((string)path.Attribute("d"));g.Freeze();return g;
    }
    static Pen Outline(XElement element,double width) {
        var color=(Color)ColorConverter.ConvertFromString((string)element.Attribute("stroke"));
        var pen=new Pen(new SolidColorBrush(color),width){LineJoin=PenLineJoin.Round};
        pen.Freeze(); return pen;
    }
    internal GalaxyArt() {
        var svg=Asset("wallpaper-engine.svg"); XNamespace ns=svg.Name.Namespace;
        var animation=svg.Descendants(ns+"animate").Single();
        DrivePeriod=double.Parse(((string)animation.Attribute("dur")).TrimEnd('s'),System.Globalization.CultureInfo.InvariantCulture);
        Drive=((string)animation.Attribute("values")).Split(';').Select(v=>{
            var g=Geometry.Parse(v.Trim());g.Freeze();return g;
        }).ToArray();
        var layers=svg.Elements(ns+"use").ToArray();
        double width=(double)svg.Attribute("stroke-width");
        Upper=Outline(layers[0],width);Lower=Outline(layers[1],width);
        var hub=svg.Element(ns+"circle");HubRadius=(double)hub.Attribute("r");Hub=Outline(hub,width);
        CenterX=Path(Asset("symmetric-x.svg").Descendants(ns+"path").Single());
        Glow.GradientStops.Add(new GradientStop(Color.FromArgb(235,255,249,226),0));
        Glow.GradientStops.Add(new GradientStop(Color.FromArgb(158,150,205,255),.13));
        Glow.GradientStops.Add(new GradientStop(Color.FromArgb(52,95,137,232),.38));
        Glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,68,84,160),1)); Glow.Freeze();
        var knotSvg=Asset("chatgpt-knot.svg");
        var shape=Path(knotSvg.Descendants(ns+"path").First()).GetFlattenedPathGeometry();
        var box=shape.Bounds;var rng=new Random(917);
        var palette=new[]{Colors.LightCyan,Colors.AliceBlue,Colors.LightSteelBlue,Colors.Wheat,Colors.CornflowerBlue};
        // Rasterize the silhouette once rather than running thousands of vector hit tests.
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()) {
            dc.PushTransform(new ScaleTransform(192/box.Width,192/box.Height));
            dc.PushTransform(new TranslateTransform(-box.Left,-box.Top));
            dc.DrawGeometry(Brushes.White,null,shape); dc.Pop(); dc.Pop();
        }
        var mask=new RenderTargetBitmap(192,192,96,96,PixelFormats.Pbgra32);
        mask.Render(visual);var pixels=new int[192*192];mask.CopyPixels(pixels,192*4,0);
        for(int i=0;i<Stars.Length;i++) {
            Point p;
            do {p=new Point(rng.NextDouble()*192,rng.NextDouble()*192);}
            while((uint)pixels[(int)p.Y*192+(int)p.X]<0x80000000u);
            double r=Math.Sqrt(rng.NextDouble()),angle=(i%4)*Math.PI/2+5.7*r+(rng.NextDouble()-.5)*.65;
            double edge=rng.NextDouble(),dust=rng.NextDouble()-.5,seed=rng.NextDouble();
            Stars[i]=new Star {Edge=edge,ArmX=r*Math.Cos(angle),ArmY=r*Math.Sin(angle),
                Dust=dust,Seed=seed,TwinkleSin=Math.Sin(seed*33),TwinkleCos=Math.Cos(seed*33),Size=.55+1.15*Math.Pow(rng.NextDouble(),3),
                Ink=palette[rng.Next(palette.Length)],Knot=new Point(p.X/192-.5,p.Y/192-.5)};
        }
    }
}

internal sealed class GalaxyScene : FrameworkElement {
    readonly GalaxyArt art;
    int[] pixels;
    WriteableBitmap starMap;
    internal double Time,WallpaperReveal,LiveMix;
    ImageBrush posterBrush;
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
    void PrepareMap(int width,int height) {
        if(starMap==null || starMap.PixelWidth!=width || starMap.PixelHeight!=height) {
            starMap=new WriteableBitmap(width,height,96,96,PixelFormats.Pbgra32,null);
            pixels=new int[width*height];
        } else Array.Clear(pixels,0,pixels.Length);
    }
    void Accumulate(int index,Color color,double intensity) {
        int a=Math.Min(255,(int)(255*intensity));if(a<=0)return;
        uint old=(uint)pixels[index];
        int alpha=Math.Min(255,(int)(old>>24)+a);
        int r=Math.Min(255,(int)((old>>16)&255)+color.R*a/255);
        int g=Math.Min(255,(int)((old>>8)&255)+color.G*a/255);
        int b=Math.Min(255,(int)(old&255)+color.B*a/255);
        pixels[index]=(alpha<<24)|(r<<16)|(g<<8)|b;
    }
    internal GalaxyScene(GalaxyArt source) {art=source;}
    internal static double Ease(double t) {t=Math.Max(0,Math.Min(1,t));return t*t*(3-2*t);}
    static double Mix(double a,double b,double k){return a+(b-a)*k;}
    internal static readonly Brush Sky=new SolidColorBrush(Color.FromRgb(5,10,22));
    protected override void OnRender(DrawingContext d) {
        double w=ActualWidth,h=ActualHeight;if(w<1||h<1)return;
        double t=Time,cx=w/2,cy=h/2,s=Math.Min(w,h),logo=Math.Min(126,.18*s);
        double diskScale=Math.Min(2,.47*w/(.44*s));
        double charge=Ease((t-1.55)/1.18), contract=1-.96*charge;
        double morph=Ease((t-2.66)/.95),separate=Ease((t-3.65)/.86);
        double spin=.31*t+4.7*charge,twist=.105*Math.Max(0,t-2.65);
        double ct=Math.Cos(twist),st=Math.Sin(twist),gap=logo*1.56;
        d.PushOpacity(1-WallpaperReveal*LiveMix);
        d.DrawRectangle(Sky,null,new Rect(0,0,w,h));
        if(posterBrush!=null && WallpaperReveal>0) {
            d.PushOpacity(WallpaperReveal); d.DrawRectangle(posterBrush,null,new Rect(0,0,w,h)); d.Pop();
        }
        d.Pop();
        // A tilted, four-arm disk compresses into a single luminous core.
        double flash=Ease((t-2.39)/.34)*(1-Ease((t-2.76)/.73));
        double halo=s*(.15*Mix(diskScale,1,charge)+.18*flash);
        d.PushOpacity(.25*(1-morph)+.74*flash);d.DrawEllipse(art.Glow,null,new Point(cx,cy),halo,halo*.73);d.Pop();
        double resolution=Math.Min(1,1024/Math.Max(w,h));
        int width=Math.Max(1,(int)Math.Ceiling(w*resolution)),height=Math.Max(1,(int)Math.Ceiling(h*resolution));
        PrepareMap(width,height);
        double cs=Math.Cos(spin),ss=Math.Sin(spin),twSin=Math.Sin(t*2),twCos=Math.Cos(t*2);
        foreach(var star in art.Stars) {
            double perimeter=star.Edge*2*(w+h);
            double x=perimeter<w?perimeter:perimeter<w+h?w:perimeter<2*w+h?2*w+h-perimeter:0;
            double y=perimeter<w?0:perimeter<w+h?perimeter-w:perimeter<2*w+h?h:2*(w+h)-perimeter;
            double gather=Ease((t-.18*star.Seed)/1.27);
            double gx=diskScale*.43*s*(star.ArmX*cs-star.ArmY*ss),gy=diskScale*s*(.17*(star.ArmX*ss+star.ArmY*cs)+.036*star.Dust);
            double dx=(gx+.15*gy)*contract,dy=(gy-.19*gx)*contract;
            x=Mix(x,cx+dx,gather);y=Mix(y,cy+dy,gather);
            double lx=logo*(ct*star.Knot.X-st*star.Knot.Y),ly=logo*(st*star.Knot.X+ct*star.Knot.Y);
            x=Mix(x,cx+lx-gap*separate,morph);y=Mix(y,cy+ly,morph);
            double radius=star.Size*(.85+.22*(star.TwinkleSin*twCos+star.TwinkleCos*twSin))*(1+.45*flash);
            double px=x*resolution,py=y*resolution;int ix=(int)Math.Floor(px),iy=(int)Math.Floor(py);
            if(ix<1 || iy<1 || ix>=width-2 || iy>=height-2)continue;
            double fx=px-ix,fy=py-iy;
            double light=radius*radius*(2.75-1.9*morph)*resolution;
            int at=iy*width+ix;
            Accumulate(at,star.Ink,(1-fx)*(1-fy)*light);Accumulate(at+1,star.Ink,fx*(1-fy)*light);
            Accumulate(at+width,star.Ink,(1-fx)*fy*light);Accumulate(at+width+1,star.Ink,fx*fy*light);
            if(star.Size>1.4) {
                double bloom=light*.11;
                Accumulate(at-1,star.Ink,bloom);Accumulate(at+2,star.Ink,bloom);
                Accumulate(at-width,star.Ink,bloom);Accumulate(at+2*width,star.Ink,bloom);
            }
        }
        starMap.WritePixels(new Int32Rect(0,0,width,height),pixels,width*4,0);
        d.DrawImage(starMap,new Rect(0,0,w,h));
        if(flash>0){d.PushOpacity(flash);d.DrawEllipse(art.Glow,null,new Point(cx,cy),s*.33,s*.11);d.Pop();}
        double reveal=Ease((t-3.9)/.78);if(reveal<=0)return;
        d.PushOpacity(reveal);
        d.PushTransform(new TranslateTransform(cx,cy));
        var box=art.CenterX.Bounds;
        double scale=logo*.48*reveal/Math.Max(box.Width,box.Height);
        d.PushTransform(new ScaleTransform(scale,scale));
        d.PushTransform(new TranslateTransform(-box.Left-box.Width/2,-box.Top-box.Height/2));
        d.DrawGeometry(Brushes.White,null,art.CenterX);d.Pop();d.Pop();d.Pop();
        d.PushTransform(new TranslateTransform(cx+gap,cy));
        d.PushTransform(new ScaleTransform(logo/337,logo/337));
        int frame=(int)((t/art.DrivePeriod%1)*(art.Drive.Length-1));
        var drive=art.Drive[frame];
        d.DrawGeometry(null,art.Upper,drive);
        d.PushTransform(new RotateTransform(180));
        d.DrawGeometry(null,art.Lower,drive);d.Pop();
        d.DrawEllipse(null,art.Hub,new Point(),art.HubRadius,art.HubRadius);
        d.Pop();d.Pop();d.Pop();
    }
}








