using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// A flip-model premultiplied surface owned by the compositor. All interfaces
// below come from the Windows SDK. There are no third-party native DLLs.
internal sealed unsafe class GpuIntro : IDisposable {
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter,int driver,IntPtr software,uint flags,
        int* levels,uint count,uint sdk,out IntPtr device,out int level,out IntPtr context);
    [DllImport("dxgi.dll")]
    static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
    [DllImport("dcomp.dll")]
    static extern int DCompositionCreateDevice(IntPtr device,ref Guid iid,out IntPtr composition);
    [DllImport("d3dcompiler_47.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
    static extern int D3DCompile(byte[] source,IntPtr size,string name,IntPtr defines,IntPtr include,
        string entry,string profile,uint flags,uint flags2,out IntPtr shader,out IntPtr errors);

    // Bind the small subset of the SDK COM interfaces used by the renderer.
    // Keep signatures typed and cache all calls that occur on the hot path.
    internal static T Method<T>(IntPtr obj,int slot) where T:class {
        IntPtr table=Marshal.ReadIntPtr(obj);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table,IntPtr.Size*slot),typeof(T));
    }
    delegate IntPtr BlobValue(IntPtr self);
    delegate int NewResource(IntPtr self,void* desc,void* initial,out IntPtr result);
    delegate int NewState(IntPtr self,void* desc,out IntPtr state);
    delegate int NewShader(IntPtr self,void* code,IntPtr size,IntPtr linkage,out IntPtr shader);
    delegate int NewChain(IntPtr factory,IntPtr device,uint* desc,IntPtr output,out IntPtr chain);
    delegate int GetBuffer(IntPtr self,int index,ref Guid iid,out IntPtr texture);
    delegate int NewTarget(IntPtr self,IntPtr window,int top,out IntPtr target);
    delegate int NewVisual(IntPtr self,out IntPtr visual);
    delegate int Link(IntPtr self,IntPtr item);
    delegate int Commit(IntPtr self);
    delegate int PresentFrame(IntPtr self,int interval,int flags);
    delegate int SetLatency(IntPtr self,int frames);
    delegate int ResizeBuffers(IntPtr self,int count,int width,int height,int format,int flags);
    delegate void SetTargets(IntPtr self,int count,IntPtr* views,IntPtr depth);
    delegate void SetViewport(IntPtr self,int count,float* view);
    delegate void BindShader(IntPtr self,IntPtr shader,IntPtr instances,int count);
    delegate void BindResources(IntPtr self,int start,int count,IntPtr* ptr);
    delegate void SetTopology(IntPtr self,int type);
    delegate void SetBlend(IntPtr self,IntPtr state,IntPtr factors,uint mask);
    delegate void Update(IntPtr self,IntPtr dest,int subresource,IntPtr box,float* data,int pitch,int slice);
    delegate void DrawBatch(IntPtr self,int vertices,int instances,int first,int start);

    static readonly object shaderLock=new object();
    static byte[] vs,ps;
    static byte[] Compile(byte[] source,string entry,string profile) {
        IntPtr code,errors;
        int hr=D3DCompile(source,(IntPtr)source.Length,"Galaxy.hlsl",IntPtr.Zero,IntPtr.Zero,entry,profile,0,0,out code,out errors);
        try {
            if(hr<0 && errors!=IntPtr.Zero)
                throw new InvalidDataException(Marshal.PtrToStringAnsi(Method<BlobValue>(errors,3)(errors)));
            Check(hr);
            var data=new byte[(int)Method<BlobValue>(code,4)(code)];
            Marshal.Copy(Method<BlobValue>(code,3)(code),data,0,data.Length);
            return data;
        } finally { Release(ref errors); Release(ref code); }
    }
    internal static void PrepareShaders() {
        lock(shaderLock) {
            if(ps!=null) return;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Galaxy.hlsl")) {
                if(s==null) throw new InvalidDataException("Missing Galaxy.hlsl");
                var bytes=new BinaryReader(s).ReadBytes((int)s.Length);
                vs=Compile(bytes,"Vertex","vs_5_0");
                ps=Compile(bytes,"Pixel","ps_5_0");
            }
        }
    }
    static void Check(int hr) { if(hr<0) Marshal.ThrowExceptionForHR(hr); }
    readonly Stack<IntPtr> owned=new Stack<IntPtr>();
    IntPtr Keep(IntPtr obj) { owned.Push(obj); return obj; }
    static void Release(ref IntPtr obj) {
        if(obj!=IntPtr.Zero) { Marshal.Release(obj); obj=IntPtr.Zero; }
    }

    IntPtr context,device,chain,rtv,constants,blend,poster;
    SetTargets targets;
    BindResources pixelResources;
    Update update;
    DrawBatch draw;
    PresentFrame present;
    SetBlend setBlend;
    int width,height;
    readonly float[] data=new float[32];
    int tier;
    GalaxyParticles.Packed particles;
    const int Waitable=0x40;
    sealed class FrameSignal : WaitHandle {
        internal FrameSignal(IntPtr signal) { SafeWaitHandle=new SafeWaitHandle(signal,true); }
    }
    internal WaitHandle Available { get; private set; }
    public void Dispose() {
        if(Available!=null) Available.Dispose();
        Release(ref rtv); Release(ref poster);
        while(owned.Count>0) Marshal.Release(owned.Pop());
    }
    internal GpuIntro(IntPtr window,int w,int h,int tier) {
        try {
            PrepareShaders();
            int feature=0xb000,selected;
            Check(D3D11CreateDevice(IntPtr.Zero,1,IntPtr.Zero,0x20,&feature,1,7,out device,out selected,out context));
            Keep(device); Keep(context);
            CreateSurface(window,w,h);
            SetupPipeline();
            SelectTier(tier);
        } catch { Dispose(); throw; }
    }
    internal void SelectTier(int displayTier) {
        if(tier==displayTier) return;
        tier=displayTier;
        particles=GalaxyParticles.ForTier(tier).Pack();
        fixed(float* p=particles.Values) {
            IntPtr view=Texture(256,particles.Values.Length/1024,2,p,256*16);
            // D3D11 retains the bound view until it is replaced or the context is released.
            try { Method<BindResources>(context,25)(context,0,1,&view); } // VSSetShaderResources
            finally { Release(ref view); }
        }
        particles.Values=null;
        data[8]=particles.Sky; data[9]=particles.Cross; data[10]=particles.Drive; data[11]=particles.Points;
        data[12]=particles.Frames; data[13]=particles.Hub;
        for(int i=0;i<3;i++) {
            int rgb=particles.Ink[i];
            for(int j=0;j<3;j++) data[16+4*i+j]=((rgb>>(16-8*j))&255)/255f;
        }
        LoadCaption("astra",1,28); LoadCaption("wallpaper-engine",2,30);
    }
    void CreateSurface(IntPtr hwnd,int w,int h) {
        Guid factoryId=new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0"); // IDXGIFactory2
        Guid dxgiId=new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        Guid compId=new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
        IntPtr factory,dxgi,comp,target,visual;
        Check(CreateDXGIFactory1(ref factoryId,out factory)); Keep(factory);
        // DXGI_SWAP_CHAIN_DESC1: BGRA8, render target, flip sequential, premultiplied.
        fixed(uint* desc=new uint[]{(uint)w,(uint)h,87,0,1,0,32,2,0,3,1,Waitable})
            Check(Method<NewChain>(factory,24)(factory,device,desc,IntPtr.Zero,out chain));
        Keep(chain);
        Guid swapId=new Guid("a8be2ac4-199f-4946-b331-79599fb98de7"); // IDXGISwapChain2
        IntPtr swap;
        Check(Marshal.QueryInterface(chain,ref swapId,out swap)); Keep(swap);
        Check(Method<SetLatency>(swap,31)(swap,1));
        var signal=Method<BlobValue>(swap,33)(swap);
        if(signal==IntPtr.Zero) throw new InvalidOperationException("Missing frame latency event");
        Available=new FrameSignal(signal);
        Check(Marshal.QueryInterface(device,ref dxgiId,out dxgi)); Keep(dxgi);
        Check(DCompositionCreateDevice(dxgi,ref compId,out comp)); Keep(comp);
        Check(Method<NewTarget>(comp,6)(comp,hwnd,1,out target)); Keep(target);
        Check(Method<NewVisual>(comp,7)(comp,out visual)); Keep(visual);
        Check(Method<Link>(visual,15)(visual,chain)); // SetContent
        Check(Method<Link>(target,3)(target,visual)); // SetRoot
        Check(Method<Commit>(comp,3)(comp));
        targets=Method<SetTargets>(context,33);
        present=Method<PresentFrame>(chain,8);
        Resize(w,h);
    }
    void Resize(int w,int h) {
        if(rtv!=IntPtr.Zero) {
            targets(context,0,null,IntPtr.Zero);
            Release(ref rtv);
            Check(Method<ResizeBuffers>(chain,13)(chain,0,w,h,0,Waitable));
        }
        IntPtr back;
        Guid textureId=new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        Check(Method<GetBuffer>(chain,9)(chain,0,ref textureId,out back));
        try { Check(Method<NewResource>(device,9)(device,back.ToPointer(),null,out rtv)); }
        finally { Marshal.Release(back); }
        fixed(float* rect=new float[]{0,0,w,h,0,1})
            Method<SetViewport>(context,44)(context,1,rect);
        width=w; height=h;
    }
    void Bind(byte[] code,int createSlot,int bindSlot) {
        IntPtr shader;
        fixed(byte* ptr=code) Check(Method<NewShader>(device,createSlot)(device,ptr,(IntPtr)code.Length,IntPtr.Zero,out shader));
        Method<BindShader>(context,bindSlot)(context,Keep(shader),IntPtr.Zero,0);
    }
    void SetupPipeline() {
        Bind(vs,12,11); Bind(ps,15,9);
        Method<SetTopology>(context,24)(context,5); // TRIANGLESTRIP
        fixed(uint* cb=new uint[]{(uint)data.Length*4,0,4,0,0,0})
            Check(Method<NewResource>(device,3)(device,cb,null,out constants));
        IntPtr buffer=Keep(constants);
        Method<BindResources>(context,7)(context,0,1,&buffer);
        Method<BindResources>(context,16)(context,0,1,&buffer);
        // D3D11_BLEND_DESC: saturating additive light in premultiplied space.
        int[] add=new int[66];
        add[2]=1; add[3]=add[4]=add[6]=add[7]=2; add[5]=add[8]=1; add[9]=15;
        fixed(int* ptr=add) Check(Method<NewState>(device,20)(device,ptr,out blend));
        Keep(blend);
        IntPtr sampler;
        fixed(int* samplerDesc=new int[]{0x15,3,3,3,0,1,1,0,0,0,0,0,0})
            Check(Method<NewState>(device,23)(device,samplerDesc,out sampler));
        Keep(sampler);
        Method<BindResources>(context,10)(context,0,1,&sampler);
        pixelResources=Method<BindResources>(context,8);
        setBlend=Method<SetBlend>(context,35);
        update=Method<Update>(context,48);
        draw=Method<DrawBatch>(context,21);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Initial { internal void* Pixels; internal int Pitch,Slice; }
    IntPtr Texture(int w,int h,int format,void* pixels,int pitch) {
        var src=new Initial { Pixels=pixels,Pitch=pitch };
        IntPtr texture,view;
        fixed(int* desc=new int[]{w,h,1,1,format,1,0,1,8,0,0})
            Check(Method<NewResource>(device,5)(device,desc,&src,out texture));
        try { Check(Method<NewResource>(device,7)(device,texture.ToPointer(),null,out view)); return view; }
        finally { Marshal.Release(texture); }
    }
    IntPtr Upload(BitmapSource source,int slot) {
        var image=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
        var bytes=new byte[image.PixelWidth*image.PixelHeight*4];
        image.CopyPixels(bytes,image.PixelWidth*4,0);
        IntPtr view;
        fixed(byte* p=bytes) view=Texture(image.PixelWidth,image.PixelHeight,87,p,image.PixelWidth*4);
        pixelResources(context,slot,1,&view);
        return view;
    }
    void LoadCaption(string name,int slot,int offset) {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("intro."+tier+"."+name+".png")) {
            var img=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            Marshal.Release(Upload(img,slot));
            data[offset]=img.PixelWidth*45f/(tier*8); data[offset+1]=img.PixelHeight*45f/(tier*8);
        }
    }
    void Batch(int kind,int count,int vertices=4) {
        data[3]=kind;
        fixed(float* p=data) update(context,constants,0,IntPtr.Zero,p,0,0);
        draw(context,vertices,count,0,0);
    }
    internal void Render(int w,int h,GalaxyScene scene,double opacity) {
        if(width!=w || height!=h) Resize(w,h);
        if(poster==IntPtr.Zero && scene.Poster!=null) {
            var picture=scene.Poster;
            poster=Upload(picture,3);
            data[14]=picture.PixelWidth/(float)picture.PixelHeight;
            data[15]=(float)scene.PosterStrength;
        }
        data[0]=w; data[1]=h; data[2]=(float)scene.Time;
        data[4]=(float)scene.WallpaperReveal; data[5]=(float)scene.LiveMix;
        data[6]=(float)opacity; data[7]=(float)GalaxyScene.LogoSize(w,h);
        IntPtr view=rtv;
        targets(context,1,&view,IntPtr.Zero);
        setBlend(context,IntPtr.Zero,IntPtr.Zero,~0u);
        Batch(0,1);
        setBlend(context,blend,IntPtr.Zero,~0u);
        if(scene.WallpaperReveal*scene.LiveMix<1) Batch(1,particles.SkyCount);
        if(scene.Time<1.46) Batch(2,particles.StarCount,16);
        Batch(3,particles.StarCount);
        if(scene.Time>3.9) {
            Batch(4,particles.CrossCount);
            Batch(5,particles.Points*2+particles.Points/6);
            if(scene.Time>GalaxyScene.SeparationEnd) Batch(6,2);
        }
        Check(present(chain,1,0));
    }
}
