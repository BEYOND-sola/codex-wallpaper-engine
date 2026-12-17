using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal sealed partial class PanelWindow : Form {
    const string WindowName = "Codex Wallpaper Engine Layer";
    const int IntervalSeconds = 300;
    readonly Library library = new Library();
    readonly string settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex","wallpaper-runtime","settings.json");
    GlassPage page;
    bool preparedPage;
    bool dotsPresented;
    readonly HashSet<long> seenLaunches=new HashSet<long>();
    GalaxyIntro intro;
    readonly EventWaitHandle launchRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexWallpaperPrepare");
    readonly EventWaitHandle launchReady=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexWallpaperRendered");
    long saveBoundsAt, nextLaunchProbe;
    IntPtr showHook;
    Native.WinEvent onShow;
    bool demoIntro;
    long nextEngineCheck;
    Rectangle chatLocal;
    IntPtr measuredHost,hook;
    Native.WinEvent onMove;
    bool probing, updatingGeometry;
    long nextProbe;
    const int NormalInterval=160;
    long settleUntil;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = NormalInterval };
    readonly Stopwatch clock = Stopwatch.StartNew();
    Dictionary<string,List<string>> playlists = new Dictionary<string,List<string>>();
    Settings settings = new Settings();
    IntPtr host, lastFocus, layer;
    Rectangle lastBounds;
    string opened, error = "";
    bool expanded, wasVisible;
    long next, requested;
    long retryAt;
    int retryDelay=2000;
    readonly System.Windows.Forms.Timer fadeTimer=new System.Windows.Forms.Timer {Interval=16};
    string activeName, pendingName, pendingFile;
    IntPtr incoming;
    long fadeStart, rendererWaitStart;
    bool pendingScene;
    protected override bool ShowWithoutActivation { get { return true; } }

    public PanelWindow(IntPtr initialFocus) {
        if(Native.IsCodex(initialFocus)) host=initialFocus;
        Text = "Codex 壁纸控制"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
        TopMost = false; StartPosition = FormStartPosition.Manual;
        Cursor=Cursors.Hand;
        AccessibleName="壁纸菜单";
        // A second click after a fast reversal should also open the page.
        SetStyle(ControlStyles.StandardDoubleClick,false);
        Click+=delegate { OpenPage(); };
        onMove=delegate(IntPtr h,uint ev,IntPtr window,int obj,int child,uint thread,uint ts) {
            if(window==host && obj==0 && child==0 && (Visible || expanded) && !updatingGeometry) SyncGeometry();
        };
        hook=Native.SetWinEventHook(0x800B,0x800B,IntPtr.Zero,onMove,0,0,2);
        bool fresh = !File.Exists(settingsFile);
        if (!fresh) try { settings=Library.Json.Deserialize<Settings>(File.ReadAllText(settingsFile)) ?? new Settings(); }
            catch (Exception ex) { error="读取设置失败 · "+ex.Message; }
        if (settings.Selected == null) settings.Selected=new List<string>();
        settings.Opacity=Math.Min(65,Math.Max(8,settings.Opacity));
        fadeTimer.Tick+=delegate { try { AdvanceFade(); } catch(Exception ex) { RetryTransition(ex.Message); } };
        onShow=delegate(IntPtr h,uint ev,IntPtr window,int obj,int child,uint thread,uint ts) {
            if(obj==0 && child==0 && window!=host && Native.ClientBounds(window).Width>=320 &&
               Native.IsDisplayed(window) && Native.IsCodex(window)) AdoptHost(window);
        };
        showHook=Native.SetWinEventHook(0x8002,0x8002,IntPtr.Zero,onShow,0,0,2);
        if(settings.StartupAnimation && SystemInformation.IsMenuAnimationEnabled) GalaxyIntro.WarmUp();
        if(host!=IntPtr.Zero) CheckLaunch();
        LoadLibrary(fresh); LayoutPanel();
        timer.Tick += delegate {
            try {
                if(timer.Interval!=NormalInterval) {
                    if(!expanded && intro==null && clock.ElapsedMilliseconds<settleUntil && Native.IsDisplayed(host)) {
                        StackPlayback();
                        return;
                    }
                    timer.Interval=NormalInterval;
                }
                UpdateLayer();
            } catch(Exception ex) { error=ex.Message; }
        };
        timer.Start();
    }
    void RestoreEntry(bool restoreFocus) {
        if(!Native.IsDisplayed(host)) return;
        if(restoreFocus) Native.SetForegroundWindow(host);
        LayoutPanel();
        StackPlayback();
        // Codex can raise itself again a few frames after activation. During
        // this short interval recheck only the stack, without polling UIA.
        settleUntil=clock.ElapsedMilliseconds+100;
        timer.Interval=16;
    }
    void OpenPage() {
        if(expanded || !Native.IsDisplayed(host)) return;
        // Capture the actual hit target while the layered window is still visible.
        var entry=Native.ClientBounds(Handle);
        if(page==null) page=new GlassPage(this);
        expanded=true;
        Hide();
        page.Open(entry.IsEmpty?EntryOnScreen():entry);
        StackPlayback();
    }
    Rectangle EntryOnScreen() {
        var chat=chatLocal;
        chat.Offset(lastBounds.Location);
        chat.Intersect(lastBounds);
        if(chat.Width<58 || chat.Height<40) chat=lastBounds;
        return new Rectangle(chat.Right-58,chat.Bottom-40,DotSurface.Size.Width,DotSurface.Size.Height);
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(!dotsPresented) DotSurface.DrawDots(e.Graphics,ClientSize);
    }
    void LayoutPanel() {
        if(lastBounds.IsEmpty) return;
        if(expanded) {
            page.AlignToHost();
            return;
        }
        var frame=EntryOnScreen();
        Bounds=frame;
        if(!dotsPresented) dotsPresented=DotSurface.Show(Handle,frame.Location);
        if(!Visible && Native.IsDisplayed(host)) Show();
    }
    void SyncGeometry() {
        updatingGeometry=true;
        try {
            var bounds=Native.ClientBounds(host);
            if(bounds.IsEmpty || bounds==lastBounds) return;
            lastBounds=bounds;
            if(wasVisible && layer!=IntPtr.Zero) Native.SetWindowPos(layer,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x14);
            if(incoming!=IntPtr.Zero && fadeStart!=0) Native.SetWindowPos(incoming,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x14);
            LayoutPanel();
        } finally { updatingGeometry=false; }
    }
    void ProbeChat() {
        if(measuredHost!=host) { measuredHost=host; chatLocal=new Rectangle(Point.Empty,Native.ClientBounds(host).Size); nextProbe=0; }
        if(probing || clock.ElapsedMilliseconds<nextProbe) return;
        probing=true;
        IntPtr target=host;
        var startup=demoIntro?null:intro;
        ThreadPool.QueueUserWorkItem(delegate {
            Rectangle local=Rectangle.Empty; bool moved=false,ready=false;
            try {
                var before=Native.ClientBounds(target);
                var r=Conversation.Find(target,startup!=null,out ready);
                moved=before!=Native.ClientBounds(target);
                if(!r.IsEmpty && !moved) {
                    r.Intersect(before); if(!r.IsEmpty) {r.Offset(-before.X,-before.Y); local=r;}
                }
            } catch(Exception) {}
            if(IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)delegate {
                probing=false; nextProbe=clock.ElapsedMilliseconds+(startup!=null?0:1500);
                if(startup!=null && startup==intro && startup.Host==target && target==host)
                    startup.ReportContent(!moved && local.Width>0 && local.Height>0 && ready);
                if(expanded || moved || target!=host || local.Width<=0 || local.Height<=0 || chatLocal==local) return;
                chatLocal=local; LayoutPanel();
            }); } catch(InvalidOperationException) {}
        });
    }
    void LoadLibrary(bool fresh) {
        error=""; retryAt=0; retryDelay=2000;
        try {
            library.Refresh(); playlists=library.Playlists();
            if (fresh) settings.Selected=playlists.Where(p=>p.Key.StartsWith("Monitor")).SelectMany(p=>p.Value).Distinct().ToList();
            settings.Selected.RemoveAll(p=>!library.Items.Any(i=>i.Path==p));
            Changed();
        } catch(Exception ex) { error=ex.Message; }
        if(page!=null) page.RefreshLibrary();
    }
    void Save() {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
            string tmp=settingsFile+".tmp"; File.WriteAllText(tmp,Library.Json.Serialize(settings));
            if(File.Exists(settingsFile)) File.Replace(tmp,settingsFile,null); else File.Move(tmp,settingsFile);
        } catch(IOException ex) { error="保存失败 · "+ex.Message; }
    }
    void Changed() {
        if(!settings.Selected.Contains(settings.Current)) settings.Current=settings.Selected.FirstOrDefault();
        next=clock.ElapsedMilliseconds+IntervalSeconds*1000; retryAt=0; retryDelay=2000; error=""; Save();
        if(expanded) page.UpdateState();
    }
    void Advance() {
        if(settings.Selected.Count>0) settings.Current=settings.Selected[(settings.Selected.IndexOf(settings.Current)+1)%settings.Selected.Count];
        Changed();
    }
    void Command(string args) {
        using(var p=Process.Start(new ProcessStartInfo(library.Engine,"-control "+args){UseShellExecute=false,CreateNoWindow=true})) {}
    }
    void ClosePlayback(string name,IntPtr window) {
        if(name==null) return;
        if(window!=IntPtr.Zero && Native.FindWindow(null,name)==window) Native.ShowWindow(window,0);
        try { if(library.Engine!=null) Command("closeWallpaper -location \""+name+"\""); }
        catch(System.ComponentModel.Win32Exception ex) { error=ex.Message; }
    }
    void CancelIncoming() {
        fadeTimer.Stop();
        if(activeName!=null && Native.FindWindow(null,activeName)==layer && layer!=IntPtr.Zero)
            Native.Blend(layer,settings.Opacity);
        ClosePlayback(pendingName,incoming);
        pendingName=null; pendingFile=null; incoming=IntPtr.Zero;
    }
    void RetryTransition(string reason) {
        CancelIncoming();
        retryAt=clock.ElapsedMilliseconds+retryDelay;
        error=reason+" · "+(retryDelay/1000)+" 秒后重试";
        retryDelay=Math.Min(30000,retryDelay*2);
    }
    void StopLayer() {
        CancelIncoming(); ClosePlayback(activeName,layer);
        activeName=null; opened=null; layer=IntPtr.Zero; wasVisible=false;
    }
    void BeginTransition(Rectangle bounds) {
        pendingName=activeName==WindowName ? WindowName+" B" : WindowName;
        pendingFile=settings.Current;
        var item=library.Items.Find(w=>w.Path==pendingFile);
        pendingScene=item!=null && String.Equals(item.Type,"scene",StringComparison.OrdinalIgnoreCase);
        rendererWaitStart=0;
        requested=clock.ElapsedMilliseconds;
        if(Native.FindWindow(null,pendingName)!=IntPtr.Zero) {
            RetryTransition("等待旧播放窗口关闭"); return;
        }
        int stagingX=Math.Max(0,SystemInformation.VirtualScreen.Right)+512;
        try {
            Command("openWallpaper -file \""+pendingFile+"\" -playInWindow \""+pendingName+
                "\" -width "+bounds.Width+" -height "+bounds.Height+" -x "+stagingX+" -y 0 -borderless");
            fadeTimer.Start();
        } catch(Exception ex) { RetryTransition(ex.Message); }
    }
    IntPtr PlaybackHost { get { return intro!=null && intro.Host==IntPtr.Zero ? intro.BackingHandle : host; } }
    void StackPlayback() {
        IntPtr anchor=host;
        if(intro!=null) {
            if(intro.Host!=IntPtr.Zero) { Native.StackAbove(Handle,host); Native.StackAbove(intro.BackingHandle,Handle); }
            anchor=intro.BackingHandle;
        }
        if(wasVisible && layer!=IntPtr.Zero) { Native.StackAbove(layer,anchor); anchor=layer; }
        if(incoming!=IntPtr.Zero && Native.IsWindowVisible(incoming)) {
            Native.StackAbove(incoming,anchor); anchor=incoming;
        }
        if(intro!=null) Native.StackAbove(intro.WindowHandle,anchor);
        else if(expanded) page.StackAbove(anchor);
        else Native.StackAbove(Handle,anchor);
    }
    void AdvanceFade() {
        if(pendingName==null) return;
        if(incoming==IntPtr.Zero) {
            var candidate=Native.FindWindow(null,pendingName);
            if(candidate==IntPtr.Zero) {
                if(clock.ElapsedMilliseconds-requested>12000) {
                    RetryTransition("新壁纸加载超时");
                }
                return;
            }
            incoming=candidate;
            // Make it invisible before moving it from the staging area into the chat.
            Native.Blend(incoming,0); Native.AttachPlaybackWindow(incoming,PlaybackHost);
            fadeStart=0;
        }
        if(!settings.Enabled || settings.Current!=pendingFile) {
            CancelIncoming(); return;
        }
        if(Native.FindWindow(null,pendingName)!=incoming) { RetryTransition("播放窗口已重建"); return; }
        var target=PlaybackHost;
        if(!Native.IsDisplayed(target)) {
            if(Native.IsWindowVisible(incoming)) Native.ShowWindow(incoming,0);
            rendererWaitStart=0; fadeStart=0; return;
        }
        var bounds=Native.ClientBounds(target);
        if(bounds.Width<40 || bounds.Height<40) return;
        if(fadeStart==0 || !Native.IsWindowVisible(incoming) || Native.NeedsAlignment(incoming,bounds)) {
            if(fadeStart==0) Native.Blend(incoming,0);
            Native.Align(incoming,bounds);
            if(fadeStart==0) fadeStart=clock.ElapsedMilliseconds+400;
        }
        if(!Native.AlignRenderer(incoming,pendingScene)) {
            Native.Blend(incoming,0);
            if(layer!=IntPtr.Zero && Native.FindWindow(null,activeName)==layer) Native.Blend(layer,settings.Opacity);
            fadeStart=0;
            if(rendererWaitStart==0) rendererWaitStart=clock.ElapsedMilliseconds;
            if(clock.ElapsedMilliseconds-rendererWaitStart>12000) RetryTransition("壁纸绘图窗口未就绪");
            return;
        }
        rendererWaitStart=0;
        double t=Math.Max(0,Math.Min(1,(clock.ElapsedMilliseconds-fadeStart)/480.0));
        double mix=t*t*(3-2*t);
        int front=(int)Math.Round(settings.Opacity*mix);
        Native.Blend(incoming,front);
        if(!Native.IsDisplayed(incoming) || Native.NeedsAlignment(incoming,bounds) || !Native.HasOpacity(incoming,front)) {
            RetryTransition("播放窗口未就绪"); return;
        }
        if(layer!=IntPtr.Zero && Native.FindWindow(null,activeName)==layer) {
            // Preserve the chat's total opacity while the two images overlap.
            int back=(int)Math.Round(100.0*(settings.Opacity-front)/(100-front));
            Native.Blend(layer,back);
        }
        StackPlayback();
        if(t<1) return;
        var old=layer; var oldName=activeName;
        layer=incoming; opened=pendingFile; activeName=pendingName;
        incoming=IntPtr.Zero; pendingFile=pendingName=null;
        fadeTimer.Stop(); wasVisible=true;
        if(retryAt!=0) error="";
        retryAt=0; retryDelay=2000;
        ClosePlayback(oldName,old);
    }
    void CheckLaunch() {
        int pid; Native.GetWindowThreadProcessId(host,out pid);
        try {
            using(var process=Process.GetProcessById(pid)) {
                var started=process.StartTime.ToUniversalTime();
                if(seenLaunches.Add(started.Ticks) && (DateTime.UtcNow-started).TotalSeconds<45 &&
                    intro==null && settings.StartupAnimation && SystemInformation.IsMenuAnimationEnabled) PlayIntro(false);
            }
        } catch(ArgumentException) {} catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
    }
    void AdoptHost(IntPtr window) {
        host=window;
        if(intro!=null && intro.Host==IntPtr.Zero) {
            if(layer!=IntPtr.Zero) Native.AttachPlaybackWindow(layer,window);
            if(incoming!=IntPtr.Zero) Native.AttachPlaybackWindow(incoming,window);
            intro.Attach(window); StackPlayback(); nextProbe=0;
        }
        CheckLaunch();
    }
    Rectangle LaunchBounds() {
        var b=settings.WindowBounds;
        if(b!=null && b.Length==4 && b[2]>=320 && b[3]>=240) {
            var rect=new Rectangle(b[0],b[1],b[2],b[3]);
            if(Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(rect))) return rect;
        }
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        int w=area.Width*3/4,h=area.Height*3/4;
        return new Rectangle(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h);
    }
    GalaxyIntro CreateIntro(IntPtr target,bool previewMode,Rectangle bounds) {
        var current=settings.Enabled?library.Items.Find(w=>w.Path==settings.Current):null;
        return new GalaxyIntro(target,previewMode,()=>settings.Enabled && wasVisible && opened==settings.Current,
            bounds,current==null?null:current.Preview,settings.Opacity/100.0,current!=null);
    }
    void PrepareLaunch() {
        if(!settings.StartupAnimation || !SystemInformation.IsMenuAnimationEnabled ||
           intro!=null || Native.FindCodexWindow()!=IntPtr.Zero) { launchReady.Set(); return; }
        try {
            nextLaunchProbe=clock.ElapsedMilliseconds+1000;
            intro=CreateIntro(IntPtr.Zero,false,LaunchBounds());
            intro.ContentRendered+=delegate { launchReady.Set(); };
            intro.FormClosed+=delegate { intro=null; launchReady.Set(); };
        } catch { launchReady.Set(); throw; }
    }
    void PlayIntro(bool previewMode) {
        if(!Native.IsDisplayed(host)) return;
        if(intro!=null) intro.Close();
        demoIntro=previewMode;
        try {
            intro=CreateIntro(host,previewMode,Rectangle.Empty);
            intro.FormClosed+=delegate { intro=null; demoIntro=false; };
            nextProbe=0;
        } catch(Exception ex) { error="开场动画未能播放 · "+ex.GetBaseException().Message; }
    }
    void UpdateLayer() {
        if(launchRequest.WaitOne(0)) PrepareLaunch();
        if(intro!=null && intro.Host==IntPtr.Zero) {
            var candidate=IntPtr.Zero;
            if(clock.ElapsedMilliseconds>=nextLaunchProbe) {
                candidate=Native.FindCodexWindow();
                nextLaunchProbe=clock.ElapsedMilliseconds+1000;
            }
            if(Native.IsDisplayed(candidate)) AdoptHost(candidate);
            else {
                if(settings.Enabled && settings.Current!=null && library.Engine!=null && pendingName==null &&
                   opened!=settings.Current && clock.ElapsedMilliseconds>=retryAt) BeginTransition(Native.ClientBounds(intro.BackingHandle));
                StackPlayback(); return;
            }
        }
        IntPtr focus=Native.GetForegroundWindow();
        if(focus!=lastFocus) {
            if(focus!=Handle && focus!=layer && Native.IsCodex(focus)) AdoptHost(focus);
            if (focus==Handle && host==IntPtr.Zero) {
                foreach(var name in new[]{"ChatGPT","Codex"}) foreach(var process in Process.GetProcessesByName(name)) {
                    using(process) {
                        var candidate=process.MainWindowHandle;
                        if(candidate!=IntPtr.Zero && Native.IsCodex(candidate)) host=candidate;
                    }
                    if(host!=IntPtr.Zero) break;
                }
            }
            if(expanded && lastFocus==page.WindowHandle && focus==host) page.Dismiss();
            lastFocus=focus;
        }
        bool hostVisible=Native.IsDisplayed(host);
        if((opened!=null || pendingName!=null) && (!settings.Enabled || settings.Current==null || !Native.IsWindow(host))) StopLayer();
        if(!hostVisible) {
            if(expanded) page.Collapse();
            if(Visible) Hide();
            if(layer!=IntPtr.Zero && Native.IsWindowVisible(layer)) Native.ShowWindow(layer,0);
            wasVisible=false; return;
        }
        var bounds=Native.ClientBounds(host);
        if(bounds.Width<40 || bounds.Height<40) return;
        var saved=settings.WindowBounds;
        if(saved==null || saved.Length!=4 || saved[0]!=bounds.X || saved[1]!=bounds.Y || saved[2]!=bounds.Width || saved[3]!=bounds.Height) {
            settings.WindowBounds=new[]{bounds.X,bounds.Y,bounds.Width,bounds.Height}; saveBoundsAt=clock.ElapsedMilliseconds+600;
        }
        if(saveBoundsAt!=0 && clock.ElapsedMilliseconds>=saveBoundsAt) { saveBoundsAt=0; Save(); }
        if(!expanded) ProbeChat();
        if(library.Engine==null && clock.ElapsedMilliseconds>=nextEngineCheck) {
            nextEngineCheck=clock.ElapsedMilliseconds+5000; LoadLibrary(!System.IO.File.Exists(settingsFile));
        }
        if(bounds!=lastBounds || (!Visible && !expanded)) { lastBounds=bounds; LayoutPanel(); }
        if(settings.Enabled && settings.Rotate && settings.Selected.Count>1 && clock.ElapsedMilliseconds>=next) Advance();
        if(activeName!=null) {
            var actual=Native.FindWindow(null,activeName);
            if(actual!=layer) { layer=actual; wasVisible=false; }
            if(actual==IntPtr.Zero) { opened=activeName=null; }
        }
        if(settings.Enabled && settings.Current!=null && library.Engine!=null && clock.ElapsedMilliseconds>=retryAt &&
            opened!=settings.Current && pendingName==null) BeginTransition(bounds);
        if(layer!=IntPtr.Zero) {
            Native.AttachPlaybackWindow(layer,host);
            if(!wasVisible || !Native.IsWindowVisible(layer) || Native.NeedsAlignment(layer,bounds)) Native.Align(layer,bounds);
            Native.AlignRenderer(layer,false);
            if(incoming==IntPtr.Zero && !Native.HasOpacity(layer,settings.Opacity)) Native.Blend(layer,settings.Opacity);
            wasVisible=true;
        }
        StackPlayback();
        if(expanded) page.Tick();
        else if(page==null && !preparedPage && intro==null && pendingName==null &&
                clock.ElapsedMilliseconds>=2000 && saveBoundsAt==0) {
            preparedPage=true;
            page=new GlassPage(this);
            page.Prepare();
        }
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        if(intro!=null) intro.Close();
        if(page!=null) page.Release();
        timer.Stop(); if(showHook!=IntPtr.Zero) Native.UnhookWinEvent(showHook);
        launchRequest.Dispose(); launchReady.Dispose();
        if(hook!=IntPtr.Zero) Native.UnhookWinEvent(hook); StopLayer(); fadeTimer.Dispose(); base.OnFormClosed(e); Application.ExitThread();
    }
    // The desktop link stays usable even when the plugin cache is replaced.
    // Signal the companion before activating the app, including on a cold start.
    static void LaunchCodex() {
        bool first;
        using(var gate=new Mutex(true,@"Local\CodexWallpaperLaunch",out first)) {
            if(!first) return;
            using(var request=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexWallpaperPrepare"))
            using(var ready=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexWallpaperRendered")) {
                ready.Reset();
                request.Set();
                Mutex running;
                if(Mutex.TryOpenExisting(@"Local\CodexWallpaperPanel",out running)) running.Dispose();
                else using(Process.Start(new ProcessStartInfo(Application.ExecutablePath) {
                    UseShellExecute=false,CreateNoWindow=true
                })) {}
                ready.WaitOne(8000);
            }
            var host=Native.FindCodexWindow();
            if(host!=IntPtr.Zero) {
                if(Native.IsIconic(host)) Native.ShowWindow(host,9);
                if(Native.SetForegroundWindow(host)) return;
            }
            using(Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App") {
                UseShellExecute=false,CreateNoWindow=true
            })) {}
        }
    }
    [STAThread] public static void Main(string[] args) {
        if(args.Length>0 && args[0]=="--launch") { LaunchCodex(); return; }
        bool first;
        using(var mutex=new Mutex(true,"Local\\CodexWallpaperPanel",out first)) {
            if(!first) return;
            Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            var host=Native.GetForegroundWindow();
            if(!Native.IsCodex(host)) host=Native.FindCodexWindow();
            using(var panel=new PanelWindow(host)) { var hwnd=panel.Handle; Application.Run(); }
        }
    }
}
