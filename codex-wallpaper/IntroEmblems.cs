using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

internal sealed partial class IntroSurface {
    [DllImport("msimg32",SetLastError=true)]
    static extern bool AlphaBlend(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,Blend blend);

    // Resample once for the actual window. All final compositing uses physical pixels.
    sealed class Sprite : IDisposable {
        readonly Dib bitmap;
        internal readonly int Width, Height;
        internal Sprite(int tier,string file,double scale,int columns=1) {
            string name="intro."+tier+"."+file+".png";
            BitmapSource image;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
                if(stream==null) throw new InvalidOperationException("Missing intro artwork: "+name);
                image=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            }
            Width=columns*Math.Max(1,(int)Math.Round(image.PixelWidth*scale/columns));
            Height=Math.Max(1,(int)Math.Round(Width*(double)image.PixelHeight/image.PixelWidth));
            var visual=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
            using(var dc=visual.RenderOpen()) dc.DrawImage(image,new Rect(0,0,Width,Height));
            var raster=new RenderTargetBitmap(Width,Height,96,96,PixelFormats.Pbgra32);
            raster.Render(visual);
            bitmap=new Dib(Width,Height);
            try { raster.CopyPixels(Int32Rect.Empty,bitmap.Bits,checked(Width*Height*4),Width*4); }
            catch { bitmap.Dispose(); throw; }
        }
        internal void Draw(IntPtr dc,double cx,double cy,int sx,int sy,int w,int h,double scale,double opacity) {
            int dw=(int)Math.Round(w*scale),dh=(int)Math.Round(h*scale);
            if(dw<1 || dh<1 || opacity<=0) return;
            var blend=new Blend { Alpha=(byte)Math.Round(opacity*255),Format=1 };
            if(!AlphaBlend(dc,(int)Math.Round(cx-dw*.5),(int)Math.Round(cy-dh*.5),dw,dh,bitmap.Dc,sx,sy,w,h,blend))
                throw new System.ComponentModel.Win32Exception();
        }
        internal void Caption(IntPtr dc,double axis,double top,double opacity) {
            Draw(dc,axis,top+Height*.5,0,0,Width,Height,1,opacity);
        }
        public void Dispose() { bitmap.Dispose(); }
    }

    sealed class Emblems : IDisposable {
        internal readonly GalaxyParticles Particles;
        readonly Sprite astra,engine;
        internal readonly int Tier;
        internal Emblems(int tier,double logo) {
            Tier=tier; double scale=logo/(tier*8.0/45);
            try {
                Particles=GalaxyParticles.ForTier(tier);
                astra=new Sprite(tier,"astra",scale);
                engine=new Sprite(tier,"wallpaper-engine",scale);
            } catch { Dispose(); throw; }
        }
        internal void Draw(IntPtr dc,int w,int h,double time) {
            double logo=GalaxyScene.LogoSize(w,h),cx=w*.5,cy=h*.5,gap=1.56*logo;
            double caption=GalaxyScene.Ease((time-GalaxyScene.SeparationEnd)/.3);
            double top=cy+.62*logo;
            astra.Caption(dc,cx-gap,top,caption);
            engine.Caption(dc,cx+gap,top,caption);
        }
        public void Dispose() {
            if(engine!=null) engine.Dispose(); if(astra!=null) astra.Dispose();
        }
    }
}
