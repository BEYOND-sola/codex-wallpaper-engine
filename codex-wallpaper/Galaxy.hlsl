// One static data texture and a small constant buffer feed the whole scene.
// Batches are fullscreen sky, stars, trails, galaxy, X, drive and captions.
cbuffer Frame : register(b0) {
    float2 screen; float t, batch;
    float reveal, live, opacity, logo;
    float skyOffset, crossOffset, driveOffset, points;
    float frames, hub, posterAspect, strength;
    float4 ink[3];
    float4 textSize;
};
Texture2D<float4> particles : register(t0);
Texture2D astra : register(t1);
Texture2D engine : register(t2);
Texture2D poster : register(t3);
SamplerState clamped : register(s0);
struct Varying {
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 light : COLOR0;
};
float4 readStar(uint i) { return particles.Load(int3(i&255,i>>8,0)); }
float2 rotate2(float2 p,float a) {
    float sn,cs;
    sincos(a,sn,cs);
    return p*cs+float2(-p.y,p.x)*sn;
}
float ease(float x) { x=saturate(x); return x*x*(3-2*x); }
float flash() { return ease((t-2.39)/.34)*(1-ease((t-2.76)/.73)); }
float2 clipSpace(float2 p) { return (p/screen-.5)*float2(2,-2); }

Varying Vertex(uint vertexID : SV_VertexID,uint id : SV_InstanceID) {
    Varying o=(Varying)0;
    float2 uv=float2(vertexID&1,(vertexID>>1)&1), local=2*uv-1;
    float2 centre=screen*.5, pos=centre;
    float scale=clamp(logo/126,.65,2.5);
    float brightness=0, radius=1.2;
    float3 rgb=1;
    float separation=ease((t-3.65)/.86);
    float appear=ease((t-3.9)/.78);
    o.position.w=1;
    o.uv=uv;
    if(batch==0) {
        o.position.xy=clipSpace(uv*screen);
        return o;
    }
    if(batch==6) {
        float2 size=logo*(id==0?textSize.xy:textSize.zw);
        pos+=float2((id==0?-1:1)*logo*1.56,logo*.62)+size*float2(uv.x-.5,uv.y);
        o.position.xy=clipSpace(pos);
        o.light=float4(id,0,0,ease((t-4.51)/.3));
        return o;
    }
    if(batch==1) {
        float4 star=readStar(skyOffset+id*2);
        float4 color=readStar(skyOffset+id*2+1);
        pos=star.xy*screen;
        rgb=color.rgb;
        brightness=color.a*(.66+.34*sin(star.z+t*star.w))*scale*1.48*(1-reveal*(.63+.37*live));
        radius=color.a>1.56?3.4*scale:1.2;
    } else if(batch==2 || batch==3) {
        float4 arm=readStar(id*3);
        float4 target=readStar(id*3+1);
        rgb=readStar(id*3+2).rgb;
        float seed=target.z,power=target.w;
        float morph=ease((t-2.66)/.95);
        float travel=t-.18*seed;
        float opening=1-ease((travel-1.05)/.22);
        float gather=ease(travel/1.27);
        float2 knot=centre+logo*(rotate2(target.xy,.105*max(0,t-2.65))-float2(1.56*separation,0));
        pos=knot;
        if(morph<1) {
            float edge=arm.x*2*(screen.x+screen.y);
            float2 origin=edge<screen.x?float2(edge,1):
                edge<screen.x+screen.y?float2(screen.x-1,edge-screen.x):
                edge<2*screen.x+screen.y?float2(2*screen.x+screen.y-edge,screen.y-1):
                float2(1,2*(screen.x+screen.y)-edge);
            float charge=ease((t-1.55)/1.18);
            float2 g=rotate2(arm.yz,.31*t+4.7*charge)*float2(.43,.17);
            g.y+=.036*arm.w;
            g*=min(2*min(screen.x,screen.y),.47*screen.x/.44);
            float2 delta=centre+(g+float2(.15*g.y,-.19*g.x))*(1-.96*charge)-origin;
            float2 normal=float2(-delta.y,delta.x);
            float bend=.17+.16*seed;
            if(batch==2) {
                if(power<=.90 || gather<=0 || opening<=0) return o;
                // A continuous strip follows the original cubic-time arc.
                float tail=(vertexID>>1)/7.0;
                float speed=6*sqrt(gather*(1-gather));
                float u=gather-tail*min(gather,.064*speed*(1-gather));
                float2 across=normal-delta*(4*bend*(1-2*u));
                pos=origin+delta*u+normal*(4*u*(1-u)*bend);
                pos+=across*(local.x*1.75/max(.001,length(across)));
                float a=.44*power*scale*opening*(1-tail)*(1-tail)*saturate(speed);
                o.light=float4(rgb*a,a);
                o.position.xy=clipSpace(pos);
                return o;
            }
            pos=lerp(origin+delta*gather+normal*(4*gather*(1-gather)*bend),knot,morph);
        }
        brightness=power*(.87+.23*sin(33*seed+t*2))*scale*(1+.45*flash())*lerp(1.95,.88,morph);
        radius=(1+opening)*(power>1.55 && morph<1?2.6:1.18);
    } else if(batch==4) {
        pos+=readStar(crossOffset+id).xy*logo*.48*appear;
        brightness=appear*(.52+readStar(3*id+1).w*.56)*scale;
    } else {
        uint side=id/(uint)points, i=id%(uint)points;
        float4 grain=readStar(i*3), target=readStar(i*3+1);
        float unit=logo/337;
        pos.x+=logo*1.56;
        rgb=ink[side].rgb;
        if(side<2) {
            float phase=t*frames/2.8;
            uint index=(uint)phase%(uint)frames;
            float2 a=readStar(driveOffset+index*points+i).xy;
            float2 b=readStar(driveOffset+((index+1)%(uint)frames)*points+i).xy;
            float gather=ease((appear-.16*target.z)/.84);
            pos+=(side==0?1:-1)*(lerp(a,b,frac(phase))*unit+(1-gather)*grain.yz*logo*.73);
            brightness=appear*scale*(.67+.82*target.w);
        } else {
            float angle=(i+target.z*.72)*6.2831853/floor(points/6);
            pos+=float2(cos(angle),sin(angle))*((hub+grain.w*4)*unit)+(1-appear)*grain.yz*logo*.38;
            brightness=appear*scale*(.6+target.w);
        }
    }
    o.uv=local;
    o.light=float4(rgb*brightness,brightness);
    o.position.xy=clipSpace(pos+.5+local*radius);
    return o;
}
float4 Pixel(Varying input) : SV_Target {
    float2 uv=input.uv;
    if(batch==0) {
        float2 d=(uv-.5)*screen;
        float3 sky=float3(5,10,22);
        sky=lerp(sky,float3(22,42,76),.843*saturate(1-length((uv-float2(.46,.305))/float2(.6,.585))));
        sky=lerp(sky,float3(39,24,60),.667*saturate(1-length((uv-float2(.73,.655))/float2(.39,.535))));
        float2 band=rotate2(d+float2(0,screen.y*.02),.40143)/(screen*float2(.72,.12));
        sky=lerp(sky,float3(89,102,157),.184*saturate(1-length(band)));
        if(posterAspect>0 && reveal>0 && live<1) {
            float ratio=screen.x/(screen.y*posterAspect);
            float2 coord=(uv-.5)*min(1,float2(ratio,1/ratio))+.5;
            sky=lerp(sky,poster.SampleLevel(clamped,coord,0).rgb*255,strength*reveal);
        }
        float4 base=float4(sky/255,1)*(1-reveal*live);
        float burst=flash();
        float dist=length(d/float2(1,.58))/(min(screen.x,screen.y)*(.22+.12*burst));
        float a=.804*(.30*(1-ease((t-2.66)/.95))+.65*burst)*saturate(1-dist);
        return opacity*lerp(base,float4(.537,.729,.961,1),a);
    }
    if(batch==6) {
        float4 text=input.light.x<.5?astra.SampleLevel(clamped,uv,0):engine.SampleLevel(clamped,uv,0);
        return text*(input.light.a*opacity);
    }
    float weight;
    if(batch==2) weight=1-abs(uv.x*2-1);
    else {
        float2 q=abs(uv);
        weight=saturate(1-q.x*1.18)*saturate(1-q.y*1.18);
        if((batch==1 || batch==3) && input.light.a>1.6)
            weight=max(weight,.3*saturate(1-min(q.x,q.y)*4)*(1-max(q.x,q.y)));
    }
    return input.light*(weight*opacity);
}
