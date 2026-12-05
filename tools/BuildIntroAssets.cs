using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

internal static class BuildIntroAssets {
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static void Save(string path, int w, int h, Action<DrawingContext> draw) {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var image = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var output = File.Create(path)) png.Save(output);
    }
    static void Fit(DrawingContext dc, Geometry shape, Rect target, Brush brush, Pen outline) {
        var b = shape.Bounds;
        double scale=Math.Min(target.Width/b.Width,target.Height/b.Height);
        dc.PushTransform(new TranslateTransform(target.X+(target.Width-b.Width*scale)/2,target.Y+(target.Height-b.Height*scale)/2));
        dc.PushTransform(new ScaleTransform(scale,scale));
        dc.PushTransform(new TranslateTransform(-b.X,-b.Y));
        dc.DrawGeometry(brush,outline,shape);
        dc.Pop(); dc.Pop(); dc.Pop();
    }
    static void Caption(string dir, string file, string text, int cell, string[] colors) {
        var face = new Typeface(new FontFamily("Lucida Calligraphy"),FontStyles.Italic,FontWeights.Normal,FontStretches.Normal);
        GlyphTypeface resolved;
        if(!face.TryGetGlyphTypeface(out resolved) || !resolved.FamilyNames.Values.Contains("Lucida Calligraphy"))
            throw new InvalidOperationException("Install Lucida Calligraphy to regenerate the signature artwork.");
        var shape = new FormattedText(text,Invariant,FlowDirection.LeftToRight,face,100,Brushes.White,1.0).BuildGeometry(new Point());
        double scale=Math.Min(cell*.195/shape.Bounds.Height,cell*1.78/shape.Bounds.Width);
        int w=(int)Math.Ceiling(shape.Bounds.Width*scale)+6,h=(int)Math.Ceiling(shape.Bounds.Height*scale)+6;
        var ink=new LinearGradientBrush { StartPoint=new Point(0,.8),EndPoint=new Point(1,.25) };
        for(int i=0;i<colors.Length;i++) ink.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]),i/(double)(colors.Length-1)));
        var rim=new Pen(new SolidColorBrush(Color.FromArgb(185,24,22,52)),1.8){LineJoin=PenLineJoin.Round};
        Save(Path.Combine(dir,file),w,h,dc=>Fit(dc,shape,new Rect(3,3,w-6,h-6),ink,rim));
    }
    // Keep the same arclength coordinate and stroke offset for each grain
    // across all poses so interpolation follows the moving contour.
    static void DrivePoints(string dir,int tier,Geometry[] poses,Pen[] strokes,Pen hub,double radius) {
        int count=(int)Math.Round(410*Math.Pow(tier/1080.0,1.45));
        var rng=new Random(841);
        var along=new double[count]; var across=new double[count];
        for(int i=0;i<count;i++) {
            along[i]=(i+rng.NextDouble())/count;
            across[i]=(rng.NextDouble()-.5)*strokes[0].Thickness;
        }
        using(var writer=new BinaryWriter(File.Create(Path.Combine(dir,"drive-particles.bin")))) {
            writer.Write(poses.Length-1); writer.Write(count); writer.Write(radius);
            foreach(var pen in new[]{strokes[0],strokes[1],hub}) {
                var ink=((SolidColorBrush)pen.Brush).Color;
                writer.Write((ink.R<<16)|(ink.G<<8)|ink.B);
            }
            foreach(var pose in poses.Take(poses.Length-1)) {
                var path=pose.GetFlattenedPathGeometry(.16,ToleranceType.Absolute);
                for(int i=0;i<count;i++) {
                    Point p,tangent; path.GetPointAtFractionLength(along[i],out p,out tangent);
                    writer.Write((short)Math.Round((p.X-across[i]*tangent.Y)*128));
                    writer.Write((short)Math.Round((p.Y+across[i]*tangent.X)*128));
                }
            }
        }
    }
    [STAThread] public static void Main(string[] args) {
        string assets=args[0]; var drive=XElement.Load(Path.Combine(assets,"wallpaper-engine.svg"));
        XNamespace ns=drive.Name.Namespace;
        var poses=((string)drive.Descendants(ns+"animate").Single().Attribute("values")).Split(';').Select(v=>Geometry.Parse(v.Trim())).ToArray();
        // The source repeats its first pose at the end of the loop.
        if(poses.Length!=37) throw new InvalidDataException("Expected 36 poses plus the closing pose.");
        var strokes=drive.Elements(ns+"use").Select(e=>new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)e.Attribute("stroke"))),(double)drive.Attribute("stroke-width")){LineJoin=PenLineJoin.Round}).ToArray();
        var hub=drive.Element(ns+"circle"); var hubPen=new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)hub.Attribute("stroke"))),(double)drive.Attribute("stroke-width"));
        double radius=(double)hub.Attribute("r");
        var x=Geometry.Parse((string)XElement.Load(Path.Combine(assets,"symmetric-x.svg")).Descendants(ns+"path").Single().Attribute("d"));
        var knot=Geometry.Parse((string)XElement.Load(Path.Combine(assets,"chatgpt-knot.svg")).Descendants(ns+"path").First().Attribute("d"));
        foreach(int tier in new[]{1080,1440,2160}) {
            int cell=tier*8/45; var dir=Path.Combine(assets,"intro",tier.ToString(Invariant)); Directory.CreateDirectory(dir);
            DrivePoints(dir,tier,poses,strokes,hubPen,radius);
            Save(Path.Combine(dir,"knot.png"),cell,cell,dc=>Fit(dc,knot,new Rect(0,0,cell,cell),Brushes.White,null));
            int cross=cell/2;
            Save(Path.Combine(dir,"x.png"),cross,cross,dc=>Fit(dc,x,new Rect(1,1,cross-2,cross-2),Brushes.White,null));
            Caption(dir,"astra.png","Astra",cell,new[]{"#74F6FF","#BBA0FF","#FFADD9"});
            Caption(dir,"wallpaper-engine.png","Wallpaper Engine",cell,new[]{"#8CF1D8","#FFE39B","#FFA8C5"});
        }
    }
}
