using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// A layered surface keeps the entry hit-testable between the three visible dots.
internal static class DotSurface {
    internal static readonly Size Size=new Size(48,28);
    const int Spacing=8;
    internal const int InkWidth=Spacing*2+6;
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend { public byte Operation,Flags,Alpha,Format; }
    [DllImport("user32")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dest,ref Point position,ref Size size,IntPtr source,ref Point origin,int key,ref Blend blend,int flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr window,int index,int value);

    internal static void Reset(IntPtr window) {
        int style=GetWindowLong(window,-20);
        SetWindowLong(window,-20,style & ~0x80000);
        SetWindowLong(window,-20,style | 0x80000);
    }
    internal static void DrawDots(Graphics g,Size size) {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var rim=new SolidBrush(Color.FromArgb(180,20,41,34)))
        using(var fill=new SolidBrush(Color.FromArgb(249,251,246)))
            for(int i=-1;i<=1;i++) {
                float x=size.Width/2f+i*Spacing,y=size.Height/2f;
                g.FillEllipse(rim,x-2.9f,y-2.9f,5.8f,5.8f);
                g.FillEllipse(fill,x-2,y-2,4,4);
            }
    }
    internal static bool Show(IntPtr window,Point position) {
        using(var bitmap=new Bitmap(Size.Width,Size.Height,PixelFormat.Format32bppPArgb)) {
            using(var g=Graphics.FromImage(bitmap)) {
                // Alpha zero passes clicks to the underlying chat. One alpha unit preserves the target.
                g.Clear(Color.FromArgb(1,0,0,0)); g.SmoothingMode=SmoothingMode.AntiAlias;
                DrawDots(g,Size);
            }
            Reset(window);
            return ShowBitmap(window,position,bitmap);
        }
    }
    internal static bool ShowBitmap(IntPtr window,Point position,Bitmap bitmap) {
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero),surface=bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr old=SelectObject(dc,surface);
        try {

            var origin=Point.Empty; var size=bitmap.Size;
            var blend=new Blend {Alpha=255,Format=1};
            return UpdateLayeredWindow(window,IntPtr.Zero,ref position,ref size,dc,ref origin,0,ref blend,2);
        } finally { SelectObject(dc,old); DeleteObject(surface); DeleteDC(dc); }
    }
}
