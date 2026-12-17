using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// DWM samples the existing WPF layered window. No screenshots, CPU readback
// or per-frame WPF layout. Only the compositor's transform is animated.
internal sealed class GlassMotion : Form {
    [DllImport("dcomp.dll")]
    static extern int DCompositionCreateDevice2(IntPtr renderer,ref Guid iid,out IntPtr device);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    delegate int CreateTarget(IntPtr device,IntPtr hwnd,int above,out IntPtr target);
    delegate int CreateObject(IntPtr device,out IntPtr obj);
    delegate int Surface(IntPtr device,IntPtr hwnd,out IntPtr surface);
    delegate int Link(IntPtr self,IntPtr obj);
    delegate int Scalar(IntPtr self,float value);
    delegate int Cubic(IntPtr clock,double start,float a,float b,float c,float d);
    delegate int End(IntPtr clock,double duration,float value);
    delegate int Commit(IntPtr device);
    readonly IntPtr source;
    IntPtr device,target,visual,content,scale;
    bool cloaked;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle|=0x200000|0x8000000|0x80; return p; }
    }
    protected override void OnPaintBackground(PaintEventArgs e) {}
    protected override void OnPaint(PaintEventArgs e) {}
    static void Check(int hr) { if(hr<0) Marshal.ThrowExceptionForHR(hr); }
    internal GlassMotion(IntPtr hwnd) {
        source=hwnd;
        ShowInTaskbar=false;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        try {
            // IDCompositionDevice v1 on the desktop device. No render device
            // is needed because the source surface belongs to WPF.
            var id=new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
            Check(DCompositionCreateDevice2(IntPtr.Zero,ref id,out device));
            Check(GpuIntro.Method<CreateTarget>(device,6)(device,Handle,1,out target));
            Check(GpuIntro.Method<CreateObject>(device,7)(device,out visual));
            Check(GpuIntro.Method<Surface>(device,11)(device,source,out content));
            Check(GpuIntro.Method<CreateObject>(device,13)(device,out scale));
            Check(GpuIntro.Method<Link>(visual,15)(visual,content));  // SetContent
            Check(GpuIntro.Method<Link>(visual,7)(visual,scale));    // SetTransform
            Check(GpuIntro.Method<Link>(target,3)(target,visual));   // SetRoot
            Check(GpuIntro.Method<Commit>(device,3)(device));
        } catch { Dispose(); throw; }
    }
    internal void Cloak() {
        if(cloaked) return;
        int on=1;
        Check(DwmSetWindowAttribute(source,13,ref on,4));
        cloaked=true;
    }
    internal void Restore() {
        if(!cloaked) return;
        int off=0;
        DwmSetWindowAttribute(source,13,ref off,4);
        cloaked=false;
        Hide();
    }
    internal void Align(Rectangle bounds) {
        if(Native.NeedsPlacement(Handle,bounds))
            Native.SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x14);
    }
    internal void Play(Rectangle bounds,Rectangle entry,double minimum,double from,double to,double seconds) {
        Align(bounds);
        // A fixed point just beyond the dots maps the card centre exactly
        // onto the dots at minimum scale. Both axes use one compositor clock.
        double x=entry.Left+entry.Width*.5-bounds.Left;
        double y=entry.Top+entry.Height*.5-bounds.Top;
        Check(GpuIntro.Method<Scalar>(scale,8)(scale,(float)((x-bounds.Width*.5*minimum)/(1-minimum))));
        Check(GpuIntro.Method<Scalar>(scale,10)(scale,(float)((y-bounds.Height*.5*minimum)/(1-minimum))));
        IntPtr clock;
        Check(GpuIntro.Method<CreateObject>(device,25)(device,out clock));
        try {
            // Cubic smoothstep: zero velocity at both ends.
            double delta=to-from;
            Check(GpuIntro.Method<Cubic>(clock,5)(clock,0,(float)from,0,
                (float)(3*delta/(seconds*seconds)),(float)(-2*delta/(seconds*seconds*seconds))));
            Check(GpuIntro.Method<End>(clock,8)(clock,seconds,(float)to));
            Check(GpuIntro.Method<Link>(scale,3)(scale,clock));
            Check(GpuIntro.Method<Link>(scale,5)(scale,clock));
            Check(GpuIntro.Method<Commit>(device,3)(device));
        } finally { Marshal.Release(clock); }
        if(!Visible) Show();
        Cloak();
    }
    static void Release(ref IntPtr obj) {
        if(obj!=IntPtr.Zero) { Marshal.Release(obj); obj=IntPtr.Zero; }
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            Restore();
            Release(ref scale); Release(ref content); Release(ref visual);
            Release(ref target); Release(ref device);
        }
        base.Dispose(disposing);
    }
}
