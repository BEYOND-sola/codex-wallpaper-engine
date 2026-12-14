using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Use the local artwork as the optical backing. No desktop capture or
// full-window blur pass is needed, even when the preview is animating.
internal static class GlassMaterial {
    internal static BitmapSource Diffuse(BitmapSource photo,int limit) {
        double scale=Math.Min(1,limit/(double)Math.Max(photo.PixelWidth,photo.PixelHeight));
        if(scale==1) return photo;
        var reduced=new TransformedBitmap(photo,new ScaleTransform(
            Math.Max(scale,1.0/photo.PixelWidth),Math.Max(scale,1.0/photo.PixelHeight)));
        // A small separable filter keeps extended sides soft without applying
        // an effect to the animated bitmap or retaining a large render target.
        int w=reduced.PixelWidth,h=reduced.PixelHeight,stride=w*4;
        var pixels=new byte[stride*h];
        var temp=new byte[pixels.Length];
        reduced.CopyPixels(pixels,stride,0);
        for(int i=0;i<pixels.Length;i++) {
            int x=i%stride;
            temp[i]=(byte)((pixels[x<4?i:i-4]+2*pixels[i]+pixels[x>=stride-4?i:i+4]+2)/4);
        }
        for(int i=0;i<pixels.Length;i++)
            pixels[i]=(byte)((temp[i<stride?i:i-stride]+2*temp[i]+temp[i>=pixels.Length-stride?i:i+stride]+2)/4);
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,stride);
        result.Freeze();
        return result;
    }

    internal static BitmapSource Refract(BitmapSource photo,int w,int h,double radius) {
        // Keep the centre clear so the live wallpaper can show through.
        // Only the rolled rim needs a detailed refracted image.
        var sample=Diffuse(photo,256);
        int sw=sample.PixelWidth,sh=sample.PixelHeight;
        var src=new byte[sw*sh*4];
        sample.CopyPixels(src,sw*4,0);
        var dst=new byte[w*h*4];
        double scale=.8*Math.Min((double)sw/w,(double)sh/h);
        radius=Math.Min(radius,Math.Min(w,h)*.5);
        for(int y=0;y<h;y++) {
            double v=y+.5-h*.5,dy=Math.Abs(v)-h*.5+radius;
            for(int x=0;x<w;x++) {
                double u=x+.5-w*.5,dx=Math.Abs(u)-w*.5+radius;
                double nx=Math.Max(0,dx),ny=Math.Max(0,dy);
                double length=Math.Sqrt(nx*nx+ny*ny);
                double depth=radius-length-Math.Min(0,Math.Max(dx,dy));
                double bend=Math.Max(0,1-Math.Max(0,depth)/radius);
                // Bend the sample along the rounded edge normal, strongest
                // at grazing angles. Keep the middle of the glass undistorted.
                double shift=bend*bend*radius*2.4/Math.Max(.01,length);
                double sx=sw*.5-.5+(u-Math.Sign(u)*nx*shift)*scale;
                double sy=sh*.5-.5+(v-Math.Sign(v)*ny*shift)*scale;
                sx=Math.Max(0,Math.Min(sw-1,sx)); sy=Math.Max(0,Math.Min(sh-1,sy));
                int a=((int)sy*sw+(int)sx)*4,b=a+((int)sx+1<sw?4:0);
                int row=(int)sy+1<sh?sw*4:0;
                double fx=sx-(int)sx,fy=sy-(int)sy;
                int pos=(y*w+x)*4;
                // Narrow caustic and darker inner return on the rolled rim.
                // Both fade out completely under the content area.
                double light=0;
                if(bend>0) {
                    double incidence=-(Math.Sign(u)*nx*.55+Math.Sign(v)*ny*.83)/Math.Max(.01,length);
                    double power=bend*bend*bend;
                    light=power*((.55+.4*incidence)*power*power-.22);
                }
                double reflection=.08+.78*bend*bend;
                for(int i=0;i<4;i++) {
                    double top=src[a+i]*(1-fx)+src[b+i]*fx;
                    double bottom=src[a+row+i]*(1-fx)+src[b+row+i]*fx;
                    double value=top*(1-fy)+bottom*fy;
                    if(light>0) value+=(255-value)*light;
                    else if(i<3) value*=1+light;
                    dst[pos+i]=(byte)(value*reflection+.5);
                }
            }
        }
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,dst,w*4);
        result.Freeze();
        return result;
    }
}
