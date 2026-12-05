using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// WPF draws the artwork offscreen. Windows composites the finished premultiplied
// pixels without making the UI thread wait for WPF's layered-window back buffer.
internal sealed partial class IntroSurface : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader {
        public uint Size; public int Width, Height; public ushort Planes, Bits;
        public uint Compression, ImageSize; public int XPels, YPels; public uint Colors, Important;
    }
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct Blend { public byte Operation, Flags, Alpha, Format; }
    [DllImport("gdi32", SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32", SetLastError=true)] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32", SetLastError=true)] static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint op);
    [DllImport("user32", SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dest,ref Point pos,ref Size size,IntPtr src,ref Point origin,int key,ref Blend blend,int flags);

    sealed class Dib : IDisposable {
        internal readonly IntPtr Dc, Bits;
        readonly IntPtr bitmap, previous;
        internal Dib(int width,int height) {
            Dc=CreateCompatibleDC(IntPtr.Zero);
            if(Dc==IntPtr.Zero) throw new Win32Exception();
            var header=new BitmapHeader { Size=(uint)Marshal.SizeOf(typeof(BitmapHeader)), Width=width, Height=-height, Planes=1, Bits=32 };
            bitmap=CreateDIBSection(Dc,ref header,0,out Bits,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero) { var e=new Win32Exception(); DeleteDC(Dc); throw e; }
            previous=SelectObject(Dc,bitmap);
            if(previous==IntPtr.Zero || previous==new IntPtr(-1)) {
                var e=new Win32Exception(); DeleteDC(Dc); DeleteObject(bitmap); throw e;
            }
        }
        public void Dispose() { SelectObject(Dc,previous); DeleteObject(bitmap); DeleteDC(Dc); }
    }
    readonly DrawingVisual visual=new DrawingVisual();
    readonly RenderTargetBitmap frame;
    readonly Dib small, full;
    Emblems emblems;
    internal readonly Size Size;
    internal IntroSurface(Size size) {
        Size=size;
        double scale=Math.Min(1,1024.0/Math.Max(size.Width,size.Height));
        int w=Math.Max(1,(int)Math.Round(size.Width*scale)),h=Math.Max(1,(int)Math.Round(size.Height*scale));
        frame=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        small=new Dib(w,h);
        try { if(w!=size.Width || h!=size.Height) full=new Dib(size.Width,size.Height); }
        catch { small.Dispose(); throw; }
    }
    internal void Present(IntPtr window, Point position, GalaxyScene scene, double dpiScale, double opacity) {
        int tier=DisplayProfile.Read(window).Tier;
        if(emblems==null || emblems.Tier!=tier) {
            var replacement=new Emblems(tier,GalaxyScene.LogoSize(Size.Width,Size.Height));
            if(emblems!=null) emblems.Dispose();
            emblems=replacement;
        }
        int w=frame.PixelWidth,h=frame.PixelHeight;
        double logicalWidth=Size.Width/dpiScale, logicalHeight=Size.Height/dpiScale;
        using(var dc=visual.RenderOpen()) {
            dc.PushTransform(new ScaleTransform(w/logicalWidth,h/logicalHeight));
            scene.Draw(dc,logicalWidth,logicalHeight);
            dc.Pop();
        }
        frame.Clear(); frame.Render(visual);
        GdiFlush();
        frame.CopyPixels(System.Windows.Int32Rect.Empty,small.Bits,checked(w*h*4),w*4);
        var src=small.Dc;
        if(full!=null) {
            if(!StretchBlt(full.Dc,0,0,Size.Width,Size.Height,small.Dc,0,0,w,h,0x00CC0020)) throw new Win32Exception();
            src=full.Dc;
        }
        // Finish GDI scaling before adding stars directly at physical pixel coordinates.
        GdiFlush();
        emblems.Particles.Draw((full??small).Bits,Size.Width,Size.Height,scene);
        emblems.Draw(src,Size.Width,Size.Height,scene.Time);
        var blend=new Blend {Alpha=(byte)Math.Round(255*opacity),Format=1};
        var origin=Point.Empty; var size=Size;
        if(!UpdateLayeredWindow(window,IntPtr.Zero,ref position,ref size,src,ref origin,0,ref blend,2)) throw new Win32Exception();
    }
    public void Dispose() { if(emblems!=null) emblems.Dispose(); if(full!=null) full.Dispose(); small.Dispose(); }
}

