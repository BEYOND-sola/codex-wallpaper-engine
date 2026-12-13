using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Each visible preview has one source, one reusable drawing surface and one
// WPF bitmap. The timer only requests another frame after the last handoff.
internal sealed class GifPreview : IDisposable {
    readonly DispatcherTimer timer;
    readonly Action<WriteableBitmap> show;
    readonly Stopwatch clock=new Stopwatch();
    readonly string path;
    FileStream stream;
    Image gif;
    Bitmap surface;
    Graphics canvas;
    WriteableBitmap output;
    byte[] delays;
    int frame,count;
    long deadline;
    bool busy,paused,disposed;

    internal GifPreview(string path,Action<WriteableBitmap> show) {
        this.path=path;
        this.show=show;
        timer=new DispatcherTimer(DispatcherPriority.Background);
        timer.Tick+=Request;
        Request(null,EventArgs.Empty);
    }
    internal bool Paused {
        get { return paused; }
        set {
            paused=value;
            if(paused) { timer.Stop(); clock.Stop(); }
            else if(!disposed && !busy) { clock.Start(); Schedule(); }
        }
    }
    void Request(object sender,EventArgs args) {
        timer.Stop();
        busy=true;
        ThreadPool.QueueUserWorkItem(delegate {
            int delay=0;
            try { delay=DecodeFrame(); }
            catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
            catch(OutOfMemoryException) {} catch(System.Runtime.InteropServices.ExternalException) {}
            catch(InvalidOperationException) {} catch(NotSupportedException) {}
            timer.Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)delegate { Present(delay); });
        });
    }
    int DecodeFrame() {
        if(gif==null) {
            stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            gif=Image.FromStream(stream);
            count=gif.GetFrameCount(FrameDimension.Time);
            if(count<2) return 0;
            if(Array.IndexOf(gif.PropertyIdList,0x5100)>=0)
                delays=gif.GetPropertyItem(0x5100).Value;
            double scale=Math.Min(1,1024.0/Math.Max(gif.Width,gif.Height));
            surface=new Bitmap(Math.Max(1,(int)Math.Round(gif.Width*scale)),
                Math.Max(1,(int)Math.Round(gif.Height*scale)),PixelFormat.Format32bppPArgb);
            canvas=Graphics.FromImage(surface);
            canvas.CompositingMode=CompositingMode.SourceCopy;
        }
        gif.SelectActiveFrame(FrameDimension.Time,frame);
        canvas.DrawImage(gif,new Rectangle(0,0,surface.Width,surface.Height));
        int ticks=delays!=null && frame<delays.Length/4?BitConverter.ToInt32(delays,frame*4):10;
        frame=(frame+1)%count;
        // GIF delays are in hundredths of a second. Zero means unspecified.
        return ticks<=0?100:Math.Max(20,Math.Min(65535,ticks)*10);
    }
    void Present(int delay) {
        busy=false;
        if(disposed || delay==0) { Dispose(); return; }
        int w=surface.Width,h=surface.Height;
        bool first=output==null;
        if(first) output=new WriteableBitmap(w,h,96,96,System.Windows.Media.PixelFormats.Pbgra32,null);
        var data=surface.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,surface.PixelFormat);
        try { output.WritePixels(new Int32Rect(0,0,w,h),data.Scan0,data.Stride*h,data.Stride); }
        finally { surface.UnlockBits(data); }
        if(first) show(output);
        deadline=Math.Max(clock.ElapsedMilliseconds+1,deadline+delay);
        if(!paused) { clock.Start(); Schedule(); }
    }
    void Schedule() {
        timer.Interval=TimeSpan.FromMilliseconds(Math.Max(1,deadline-clock.ElapsedMilliseconds));
        timer.Start();
    }
    public void Dispose() {
        disposed=true;
        timer.Stop();
        if(busy) return; // Present will release the decoder after the worker returns.
        if(canvas!=null) canvas.Dispose();
        if(surface!=null) surface.Dispose();
        if(gif!=null) gif.Dispose();
        if(stream!=null) stream.Dispose();
        canvas=null; surface=null; gif=null; stream=null; output=null;
    }
}
