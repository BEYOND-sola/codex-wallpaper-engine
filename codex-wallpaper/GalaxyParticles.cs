using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// One seeded star keeps its position in the knot, color and twinkle phase from
// the edge of the screen through contraction, rotation and the move to the left.
internal sealed class GalaxyParticles {
    struct Star {
        internal double Edge, ArmX, ArmY, Dust, Seed, Power, Sin, Cos;
        internal Point Knot;
        internal int Color;
    }
    struct SkyStar { internal double X,Y,Phase,Rate,Power; internal int Color; }
    readonly Star[] stars;
    readonly SkyStar[] sky;
    readonly Point[] cross;
    readonly Point[][] drive;
    readonly int[] driveInk=new int[3];
    readonly double hubRadius;
    readonly int tier;
    static GalaxyParticles cached;
    internal static GalaxyParticles ForTier(int tier) {
        if(cached==null || cached.tier!=tier) cached=new GalaxyParticles(tier);
        return cached;
    }
    static Stream Open(int tier,string file) {
        string name="intro."+tier+"."+file;
        var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if(stream==null) throw new InvalidDataException("Missing particle asset: "+name);
        return stream;
    }
    static Point[] SampleMask(int tier,string name,int count,Random rng) {
        using(var input=Open(tier,name)) {
            var image=new PngBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var mask=new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0);
            int w=mask.PixelWidth,h=mask.PixelHeight;
            var pixels=new int[w*h];mask.CopyPixels(pixels,w*4,0);
            var points=new Point[count];
            for(int i=0;i<count;i++) {
                double x,y;
                do { x=rng.NextDouble(); y=rng.NextDouble(); }
                while(((uint)pixels[(int)(y*h)*w+(int)(x*w)]>>24)<128);
                points[i]=new Point(x-.5,y-.5);
            }
            return points;
        }
    }
    GalaxyParticles(int tier) {
        this.tier=tier;
        double density=Math.Pow(tier/1080.0,1.45);
        stars=new Star[(int)Math.Round(5750*density)];
        var rng=new Random(917);
        var targets=SampleMask(tier,"knot.png",stars.Length,rng);
        int[] inks={0xDBFFFF,0xF0F8FF,0xB0C4DE,0xF5DEB3,0x6495ED};
        for(int i=0;i<stars.Length;i++) {
            double r=Math.Sqrt(rng.NextDouble()),angle=(i%4)*Math.PI/2+5.7*r+(rng.NextDouble()-.5)*.65;
            double seed=rng.NextDouble();
            stars[i]=new Star {Edge=rng.NextDouble(), ArmX=r*Math.Cos(angle), ArmY=r*Math.Sin(angle),
                Dust=rng.NextDouble()-.5, Seed=seed, Sin=Math.Sin(seed*33), Cos=Math.Cos(seed*33),
                Power=.25+1.6*Math.Pow(rng.NextDouble(),2.6), Color=inks[rng.Next(inks.Length)],Knot=targets[i]};
        }
        cross=SampleMask(tier,"x.png",(int)(500*density),rng);
        using(var input=new BinaryReader(Open(tier,"drive-particles.bin"))) {
            int frames=input.ReadInt32(),points=input.ReadInt32(); hubRadius=input.ReadDouble();
            for(int i=0;i<driveInk.Length;i++) driveInk[i]=input.ReadInt32();
            drive=new Point[frames][];
            for(int f=0;f<frames;f++) {
                drive[f]=new Point[points];
                for(int i=0;i<points;i++) drive[f][i]=new Point(input.ReadInt16()/128.0,input.ReadInt16()/128.0);
            }
        }
        sky=new SkyStar[(int)(1950*density)];
        for(int i=0;i<sky.Length;i++) {
            double x=rng.NextDouble(),y=rng.NextDouble();
            // A diffuse band of distant stars crosses the otherwise uniform field.
            if(i%3==0) y=.84-.71*x+(rng.NextDouble()+rng.NextDouble()+rng.NextDouble()-1.5)*.16;
            sky[i]=new SkyStar {X=x,Y=y,Power=.12+1.55*Math.Pow(rng.NextDouble(),4),
                Phase=rng.NextDouble()*Math.PI*2,Rate=.65+1.3*rng.NextDouble(),Color=inks[rng.Next(inks.Length)]};
        }
    }
    // Indexed float4 records shared by all vertex passes. Upload once per
    // display tier, keeping the exact seeded artwork of the CPU fallback.
    internal sealed class Packed {
        internal float[] Values;
        internal int StarCount,Sky,SkyCount,Cross,CrossCount,Drive,Points,Frames;
        internal int[] Ink;
        internal float Hub;
        int offset;
        internal void Add(double x,double y,double z=0,double w=0) {
            Values[offset++]=(float)x; Values[offset++]=(float)y;
            Values[offset++]=(float)z; Values[offset++]=(float)w;
        }
        internal void Color(int rgb,double power) {
            Add((rgb>>16)/255.0,((rgb>>8)&255)/255.0,(rgb&255)/255.0,power);
        }
    }
    internal Packed Pack() {
        var p=new Packed {StarCount=stars.Length,Sky=3*stars.Length,SkyCount=sky.Length,
            CrossCount=cross.Length,Frames=drive.Length,Points=drive[0].Length,Ink=driveInk,Hub=(float)hubRadius};
        p.Cross=p.Sky+2*sky.Length;
        p.Drive=p.Cross+cross.Length;
        p.Values=new float[((p.Drive+p.Frames*p.Points+255)/256)*1024];
        foreach(var s in stars) {
            p.Add(s.Edge,s.ArmX,s.ArmY,s.Dust);
            p.Add(s.Knot.X,s.Knot.Y,s.Seed,s.Power);
            p.Color(s.Color,0);
        }
        foreach(var s in sky) { p.Add(s.X,s.Y,s.Phase,s.Rate); p.Color(s.Color,s.Power); }
        foreach(var pos in cross) p.Add(pos.X,pos.Y);
        foreach(var frame in drive) foreach(var pos in frame) p.Add(pos.X,pos.Y);
        return p;
    }
    struct Canvas {
        internal readonly int W,H;
        readonly IntPtr bits;
        readonly bool doublePixels;
        internal Canvas(IntPtr bits,int w,int h,bool doublePixels=false) {this.bits=bits;W=w;H=h;this.doublePixels=doublePixels;}
        // Premultiplied additive light works on both the opaque sky and a
        // transparent frame above the live wallpaper. Every write is bounded.
        unsafe void Add(int x,int y,int ink,double light) {
            if(doublePixels) {
                x*=2; y*=2;
                if((uint)x>=(uint)W || (uint)y>=(uint)H || light<.004) return;
                int alpha2=Math.Min(255,(int)(255*light));
                uint rgba=(uint)((alpha2<<24)|((((ink>>16)&255)*alpha2/255)<<16)|
                    ((((ink>>8)&255)*alpha2/255)<<8)|((ink&255)*alpha2/255));
                uint* top=(uint*)bits+y*W+x;
                top[0]=Saturate(top[0],rgba);
                if(x+1<W) top[1]=Saturate(top[1],rgba);
                if(y+1<H) {
                    top[W]=Saturate(top[W],rgba);
                    if(x+1<W) top[W+1]=Saturate(top[W+1],rgba);
                }
                return;
            }
            if((uint)x>=(uint)W || (uint)y>=(uint)H || light<.004) return;
            int a=Math.Min(255,(int)(255*light));
            uint* pixel=(uint*)bits+y*W+x; uint old=*pixel;
            int alpha=Math.Min(255,(int)(old>>24)+a);
            int red=Math.Min(255,(int)((old>>16)&255)+((ink>>16)&255)*a/255);
            int green=Math.Min(255,(int)((old>>8)&255)+((ink>>8)&255)*a/255);
            int blue=Math.Min(255,(int)(old&255)+(ink&255)*a/255);
            *pixel=(uint)((alpha<<24)|(red<<16)|(green<<8)|blue);
        }
        // Four independent saturating byte additions without unpacking RGBA.
        static uint Saturate(uint a,uint b) {
            uint low=(a&0x7f7f7f7fu)+(b&0x7f7f7f7fu);
            uint overflow=((a&b)|(low&(a|b)))&0x80808080u;
            return (low^((a^b)&0x80808080u))|overflow|(overflow-(overflow>>7));
        }
        internal Canvas Doubled() { return new Canvas(bits,W,H,true); }
        internal void Dot(double x,double y,int ink,double light,double size) {
            if(doublePixels) { x=(x-.5)*.5; y=(y-.5)*.5; }
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);
            double fx=x-ix,fy=y-iy;
            Add(ix,iy,ink,light*(1-fx)*(1-fy)); Add(ix+1,iy,ink,light*fx*(1-fy));
            Add(ix,iy+1,ink,light*(1-fx)*fy); Add(ix+1,iy+1,ink,light*fx*fy);
            if(size<1.25) return;
            double bloom=light*Math.Min(.32,.12*size);
            Add(ix-1,iy,ink,bloom); Add(ix+2,iy+1,ink,bloom);
            Add(ix,iy-1,ink,bloom); Add(ix+1,iy+2,ink,bloom);
        }
    }
    static double Mix(double a,double b,double t) {return a+(b-a)*t;}
    static double Ease(double t) {return GalaxyScene.Ease(t);}
    internal void Draw(IntPtr dest,int width,int height,GalaxyScene scene) {
        var canvas=new Canvas(dest,width,height);
        double t=scene.Time,logo=GalaxyScene.LogoSize(width,height);
        double scale=Math.Max(.65,Math.Min(2.5,logo/126));
        double visibility=1-scene.WallpaperReveal*(.63+.37*scene.LiveMix);
        foreach(var s in sky) {
            double pulse=.66+.34*Math.Sin(s.Phase+t*s.Rate);
            double light=s.Power*pulse*visibility*scale*1.48;
            double x=s.X*width,y=s.Y*height;
            canvas.Dot(x,y,s.Color,light,scale*s.Power);
            if(s.Power>1.56) {
                for(int k=1;k<=Math.Ceiling(2.5*scale);k++) {
                    double ray=light*.31/(k+.2);
                    canvas.Dot(x+k,y,s.Color,ray,0); canvas.Dot(x-k,y,s.Color,ray,0);
                    canvas.Dot(x,y+k,s.Color,ray,0); canvas.Dot(x,y-k,s.Color,ray,0);
                }
            }
        }
        DrawGalaxy(canvas,t,logo,scale);
        DrawPartners(canvas,t,logo,scale);
    }
    void DrawGalaxy(Canvas canvas,double t,double logo,double scale) {
        double w=canvas.W,h=canvas.H,cx=w*.5,cy=h*.5,s=Math.Min(w,h);
        double disk=Math.Min(2,.47*w/(.44*s)),charge=Ease((t-1.55)/1.18),contract=1-.96*charge;
        double morph=Ease((t-2.66)/.95),left=cx-logo*1.56*GalaxyScene.Separation(t);
        double spin=.31*t+4.7*charge,cs=Math.Cos(spin),ss=Math.Sin(spin);
        double twist=GalaxyScene.KnotAngle(t),ct=Math.Cos(twist),st=Math.Sin(twist);
        double ts=Math.Sin(t*2),tc=Math.Cos(t*2);
        double flash=Ease((t-2.39)/.34)*(1-Ease((t-2.76)/.73));
        var large=canvas.Doubled();

        foreach(var p in stars) {
            double x=left+logo*(ct*p.Knot.X-st*p.Knot.Y),y=cy+logo*(st*p.Knot.X+ct*p.Knot.Y);
            double opening=0;
            if(morph<1) {
                double edge=p.Edge*2*(w+h);
                double ex=edge<w?edge:edge<w+h?w-1:edge<2*w+h?2*w+h-edge:1;
                double ey=edge<w?1:edge<w+h?edge-w:edge<2*w+h?h-1:2*(w+h)-edge;
                double travel=t-.18*p.Seed;
                double gather=Ease(travel/1.27);
                // Resolve each head at native pixel density as it settles into its arm.
                opening=1-Ease((travel-1.05)/.22);
                double gx=disk*.43*s*(p.ArmX*cs-p.ArmY*ss),gy=disk*s*(.17*(p.ArmX*ss+p.ArmY*cs)+.036*p.Dust);
                double tx=cx+(gx+.15*gy)*contract,ty=cy+(gy-.19*gx)*contract;
                double dx=tx-ex,dy=ty-ey;
                // A perpendicular offset bends the approach and vanishes at both endpoints.
                double bend=.17+.16*p.Seed;
                double arc=4*gather*(1-gather)*bend;
                double headX=ex+dx*gather-dy*arc,headY=ey+dy*gather+dx*arc;
                if(gather>0 && opening>0 && p.Power>.90) {
                    double speed=6*Math.Sqrt(gather*(1-gather));
                    double span=Math.Min(gather,.064*speed*(1-gather));
                    // Bound the arc speed using its endpoint tangents in the doubled pixel grid.
                    double slope=4*bend*Math.Max(Math.Abs(1-2*gather),Math.Abs(1-2*(gather-span)));
                    double approxLength=span*Math.Sqrt((dx*dx+dy*dy)*(1+slope*slope));
                    int samples=Math.Min(64,Math.Max(1,(int)Math.Ceiling(approxLength*.5)));
                    for(int k=1;k<=samples;k++) {
                        double tail=k/(double)samples, u=gather-span*tail;
                        double curve=4*u*(1-u)*bend;
                        large.Dot(ex+dx*u-dy*curve,ey+dy*u+dx*curve,p.Color,
                            .44*p.Power*scale*opening*(1-tail)*(1-tail)*Math.Min(1,speed),0);
                    }
                }
                x=Mix(headX,x,morph); y=Mix(headY,y,morph);
            }
            double light=p.Power*(.87+.23*(p.Sin*tc+p.Cos*ts))*scale*(1+.45*flash);
            // Dimmer grains leave negative space in the dense finished knot.
            double core=light*Mix(1.95,.88,morph);
            if(opening>0) large.Dot(x,y,p.Color,core*opening,scale*p.Power);
            if(opening<1) canvas.Dot(x,y,p.Color,core*(1-opening),scale*p.Power);
            if(p.Power>1.55 && morph<1) {
                double flare=light*.23*(1-morph),reach=scale*1.6*(1+opening);
                canvas.Dot(x-reach,y,p.Color,flare,0); canvas.Dot(x+reach,y,p.Color,flare,0);
                canvas.Dot(x,y-reach,p.Color,flare,0); canvas.Dot(x,y+reach,p.Color,flare,0);
            }
        }
    }
    void DrawPartners(Canvas canvas,double t,double logo,double scale) {
        double reveal=Ease((t-3.9)/.78); if(reveal<=0) return;
        double cx=canvas.W*.5,cy=canvas.H*.5,right=cx+logo*1.56;
        for(int i=0;i<cross.Length;i++) {
            var p=cross[i]; double size=logo*.48*reveal;
            canvas.Dot(cx+p.X*size,cy+p.Y*size,0xFFFFFF,reveal*(.52+stars[i].Power*.56)*scale,scale);
        }
        double phase=t/2.8*drive.Length;
        int index=(int)phase%drive.Length;
        var current=drive[index];var next=drive[(index+1)%drive.Length];
        double mix=phase-Math.Floor(phase),unit=logo/337;
        for(int i=0;i<current.Length;i++) {
            var grain=stars[i];double gather=Ease((reveal-.16*grain.Seed)/.84);
            double x=Mix(current[i].X,next[i].X,mix)*unit, y=Mix(current[i].Y,next[i].Y,mix)*unit;
            x+=(1-gather)*grain.ArmX*logo*.73;y+=(1-gather)*grain.ArmY*logo*.73;
            double light=reveal*scale*(.67+.82*grain.Power);
            canvas.Dot(right+x,cy+y,driveInk[0],light,scale*grain.Power);
            canvas.Dot(right-x,cy-y,driveInk[1],light,scale*grain.Power);
        }
        int hubCount=current.Length/6;
        for(int i=0;i<hubCount;i++) {
            var grain=stars[i];double a=(i+grain.Seed*.72)*2*Math.PI/hubCount;
            double radius=(hubRadius+grain.Dust*4)*unit;
            canvas.Dot(right+Math.Cos(a)*radius+(1-reveal)*grain.ArmX*logo*.38,
                cy+Math.Sin(a)*radius+(1-reveal)*grain.ArmY*logo*.38,driveInk[2],scale*reveal*(.6+grain.Power),scale);
        }
    }
}

