using System;
using System.Drawing;
using System.Drawing.Drawing2D;

// UI owns these bounded display-size bitmaps once the decoder returns.
internal sealed class PreviewFrame : IDisposable {
    internal Bitmap Photo, Backdrop;
    internal static PreviewFrame Read(string file) {
        var frame=new PreviewFrame();
        try {
            using(var image=Image.FromFile(file)) {
                double scale=Math.Min(1,960.0/Math.Max(image.Width,image.Height));
                frame.Photo=new Bitmap(image,Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)));
                using(var tiny=new Bitmap(frame.Photo,6,4)) {
                    frame.Backdrop=new Bitmap(160,100);
                    using(var g=Graphics.FromImage(frame.Backdrop)) {
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.Clear(Skin.Paper); g.DrawImage(tiny,new Rectangle(-24,-15,208,130));
                        using(var veil=new SolidBrush(Color.FromArgb(118,Skin.Paper))) g.FillRectangle(veil,0,0,160,100);
                    }
                }
            }
            return frame;
        } catch { frame.Dispose(); throw; }
    }
    public void Dispose() {
        if(Photo!=null) Photo.Dispose();
        if(Backdrop!=null) Backdrop.Dispose();
    }
}
