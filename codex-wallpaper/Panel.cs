using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal sealed class PanelWindow : Form {
    const string WindowName = "Codex Wallpaper Engine Layer";
    const int IntervalSeconds = 300;
    readonly Library library = new Library();
    readonly string settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexWallpaper","settings.json");
    readonly ListView list = new ListView();
    readonly ImageList thumbs=new ImageList {ImageSize=new Size(64,40),ColorDepth=ColorDepth.Depth32Bit};
    readonly HashSet<string> queued=new HashSet<string>();
    readonly CheckBox introEnabled=new SlideSwitch();
    readonly Capsule introPreview=new Capsule();
    readonly HashSet<long> seenLaunches=new HashSet<long>();
    GalaxyIntro intro;
    bool demoIntro;
    long nextEngineCheck;
    Rectangle chatLocal;
    IntPtr measuredHost,hook;
    Native.WinEvent onMove;
    bool probing, updatingGeometry;
    long nextProbe;
    Wallpaper Highlight { get { return list.SelectedItems.Count==0?null:list.SelectedItems[0].Tag as Wallpaper; } }
    readonly TextBox filter = new TextBox();
    readonly CheckBox enabled = new SlideSwitch(), rotate = new SlideSwitch();
    readonly TrackBar opacity = new TrackBar();
    readonly Label status = new Label();
    readonly ComboBox imports = new ComboBox();
    readonly Capsule toggle = new Capsule {Dots=true};
    readonly Panel searchBox=new Panel();
    readonly Panel body = new Panel();
    readonly Label heading = new Label(), searchLabel=new Label(), playlistLabel=new Label(), strengthLabel=new Label(), previewTitle=new Label();
    readonly PictureBox preview = new PictureBox();
    readonly Capsule apply=new Capsule {Primary=true}, nextButton=new Capsule(), refresh=new Capsule(), import=new Capsule(), quit=new Capsule(), back=new Capsule();
    readonly Dictionary<string,PreviewFrame> previewCache=new Dictionary<string,PreviewFrame>();
    readonly LinkedList<string> recent=new LinkedList<string>();
    readonly System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer { Interval=15 };
    string previewPath;
    bool decoding, animating, primed;
    int cacheGeneration, thumbJobs;
    const double MotionMs=320;
    long animationStart;
    double startPhase;
    bool dotsPresented;
    Bitmap lastPage;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 160 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    Dictionary<string,List<string>> playlists = new Dictionary<string,List<string>>();
    Settings settings = new Settings();
    IntPtr host, lastFocus, layer;
    Rectangle lastBounds;
    string opened, error = "";
    bool expanded, syncing, wasVisible, failed;
    long next, requested;
    int lastAlpha;
    readonly System.Windows.Forms.Timer fadeTimer=new System.Windows.Forms.Timer {Interval=16};
    string activeName, pendingName, pendingFile;
    IntPtr incoming;
    long fadeStart;
    int sequence;
    protected override bool ShowWithoutActivation { get { return true; } }

    public PanelWindow(IntPtr initialFocus) {
        if(Native.IsCodex(initialFocus)) host=initialFocus;
        Text = "Codex 壁纸控制"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
        TopMost = false; StartPosition = FormStartPosition.Manual;
        Font = new Font("Microsoft YaHei UI",9); BackColor = Color.FromArgb(31,35,43); ForeColor = Color.WhiteSmoke;
        Controls.Add(body); Controls.Add(toggle);
        DoubleBuffered=true; toggle.Text="•••"; toggle.AccessibleName="壁纸菜单"; toggle.FlatStyle=FlatStyle.Flat;
        toggle.FlatAppearance.BorderSize=0; toggle.BackColor=Color.FromArgb(44,49,58);
        toggle.Click += delegate { SetPage(!expanded); };
        body.BackColor=Color.FromArgb(21,26,32); body.AutoScroll=true;
        Add(heading,"壁纸库"); heading.Font=new Font(Font.FontFamily,21,FontStyle.Bold);
        Add(searchLabel,"搜索本机壁纸"); Add(filter,""); filter.AccessibleName="搜索本机壁纸";
        filter.TextChanged += delegate { Populate(); };
        Add(list,""); list.View=View.Details; list.HeaderStyle=ColumnHeaderStyle.None; list.FullRowSelect=true;
        list.CheckBoxes=true; list.MultiSelect=false; list.HideSelection=false; list.BorderStyle=BorderStyle.None;
        list.SmallImageList=thumbs; list.Columns.Add("壁纸"); list.BackColor=Color.FromArgb(32,40,47); list.ForeColor=ForeColor;
        list.SelectedIndexChanged += delegate { if(!syncing) ShowPreview(); };
        Add(preview,""); preview.SizeMode=PictureBoxSizeMode.Zoom; preview.BackColor=Color.FromArgb(17,19,24);
        Add(previewTitle,""); previewTitle.AutoEllipsis=true; previewTitle.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
        SetButton(apply,"设为当前壁纸",delegate {
            var wallpaper=Highlight;
            if(wallpaper==null) return;
            if(!settings.Selected.Contains(wallpaper.Path)) list.SelectedItems[0].Checked=true;
            settings.Current=wallpaper.Path; enabled.Checked=true; Changed();
        });
        SetButton(nextButton,"下一张",delegate { Advance(); });
        Add(enabled,"显示动态壁纸"); Add(rotate,"每 5 分钟轮换");
        Add(strengthLabel,"壁纸浓度"); Add(opacity,""); opacity.Minimum=8; opacity.Maximum=65; opacity.TickStyle=TickStyle.None;
        Add(playlistLabel,"Wallpaper Engine 播放列表"); Add(imports,""); imports.DropDownStyle=ComboBoxStyle.DropDownList;
        SetButton(import,"导入",delegate {
            var key=imports.SelectedItem as string;
            if(key==null) return;
            settings.Selected=new List<string>(playlists[key]); settings.Current=settings.Selected.First();
            Changed(); Populate();
        });
        Add(introEnabled,"启动动画");
        SetButton(introPreview,"预览开场",delegate { SetPage(false); PlayIntro(true); });
        SetButton(refresh,"刷新壁纸库",delegate { LoadLibrary(false); });
        SetButton(quit,"退出插件",delegate { Close(); });
        SetButton(back,"返回聊天",delegate { SetPage(false); });
        Add(status,""); status.ForeColor=Color.FromArgb(160,184,191); status.Padding=new Padding(8,4,0,0);
        body.BackColor=BackColor=Skin.Paper; ForeColor=Skin.Ink;
        foreach(Control c in body.Controls) { c.ForeColor=Skin.Ink; c.BackColor=Skin.Paper; }
        list.BackColor=Skin.Mist; list.OwnerDraw=true;
        list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e){ e.DrawDefault=true; };
        list.DrawSubItem+=DrawWallpaperRow;
        searchLabel.ForeColor=playlistLabel.ForeColor=status.ForeColor=strengthLabel.ForeColor=Skin.Muted;
        preview.BackColor=Color.FromArgb(214,225,215);
        searchBox.BackColor=Skin.Mist; body.Controls.Add(searchBox); searchBox.Controls.Add(filter);
        filter.BorderStyle=BorderStyle.None; filter.BackColor=Skin.Mist;
        imports.FlatStyle=FlatStyle.Flat; imports.BackColor=Skin.Mist;
        toggle.BackColor=Skin.Mist; toggle.ForeColor=Skin.Pine;
        heading.Font=new Font("Microsoft YaHei UI",22,FontStyle.Bold);
        Opacity=.80;
        onMove=delegate(IntPtr h,uint ev,IntPtr window,int obj,int child,uint thread,uint ts) {
            if(window==host && obj==0 && child==0 && Visible && !updatingGeometry) SyncGeometry();
        };
        hook=Native.SetWinEventHook(0x800B,0x800B,IntPtr.Zero,onMove,0,0,2);
        KeyPreview=true; KeyDown+=delegate(object sender,KeyEventArgs e) {
            if(expanded && e.KeyCode==Keys.Escape) { SetPage(false); e.Handled=true; }
        };
        list.ItemCheck += delegate(object sender, ItemCheckEventArgs e) {
            if (syncing) return;
            string path=((Wallpaper)list.Items[e.Index].Tag).Path;
            if (e.NewValue == CheckState.Checked) { if (!settings.Selected.Contains(path)) settings.Selected.Add(path); }
            else settings.Selected.Remove(path);
            Changed();
        };
        enabled.CheckedChanged += delegate { if (!syncing) { settings.Enabled=enabled.Checked; Changed(); } };
        rotate.CheckedChanged += delegate { if (!syncing) { settings.Rotate=rotate.Checked; Changed(); } };
        opacity.ValueChanged += delegate { if (!syncing) { settings.Opacity=opacity.Value; Save(); } };
        bool fresh = !File.Exists(settingsFile);
        if (!fresh) try { settings=Library.Json.Deserialize<Settings>(File.ReadAllText(settingsFile)) ?? new Settings(); }
            catch (Exception ex) { error="读取设置失败 · "+ex.Message; }
        if (settings.Selected == null) settings.Selected=new List<string>();
        syncing=true; enabled.Checked=settings.Enabled; rotate.Checked=settings.Rotate;
        opacity.Value=Math.Min(65,Math.Max(8,settings.Opacity)); settings.Opacity=opacity.Value; syncing=false;
        motion.Tick+=delegate { AnimatePage(); };
        fadeTimer.Tick+=delegate { AdvanceFade(); };
        introEnabled.Checked=settings.StartupAnimation;
        introEnabled.CheckedChanged+=delegate { settings.StartupAnimation=introEnabled.Checked; Save(); };
        if(host!=IntPtr.Zero) CheckLaunch();
        LoadLibrary(fresh); LayoutPanel();
        timer.Tick += delegate { try { UpdateLayer(); } catch(Exception ex) { failed=true; error=ex.Message; status.Text=error; } };
        timer.Start();
    }
    void Add(Control c,string text) {
        body.Controls.Add(c); c.Text=text;
        if (c is Button || c is TextBox || c is ListBox || c is ComboBox) {
            c.BackColor=Color.FromArgb(36,45,54); c.ForeColor=Color.WhiteSmoke;
        }
    }
    void SetButton(Button b,string text,Action action) {
        Add(b,text); b.FlatStyle=FlatStyle.Flat; b.FlatAppearance.BorderColor=Color.FromArgb(77,85,96);
        b.Click+=delegate { action(); };
    }
    void SetPage(bool open) {
        if(open==expanded) return;
        double phase=animating?MotionPhase():(expanded?1:0);
        if(!open && !animating && body.Visible) CapturePage();
        if(dotsPresented) { DotSurface.Reset(Handle); dotsPresented=false; }
        expanded=open;
        if(!SystemInformation.IsMenuAnimationEnabled || chatLocal.IsEmpty || !Visible) {
            FinishMotion(); return;
        }
        startPhase=phase; animationStart=clock.ElapsedMilliseconds; animating=true;
        toggle.Visible=false; body.Visible=false;
        if(open) { Activate(); LoadVisibleThumb(); }
        AnimatePage(); if(animating) motion.Start();
    }
    double MotionPhase() {
        double elapsed=(clock.ElapsedMilliseconds-animationStart)/MotionMs;
        return Math.Max(0,Math.Min(1,startPhase+(expanded?elapsed:-elapsed)));
    }
    void FinishMotion() {
        motion.Stop(); animating=false;
        if(expanded && Native.GetForegroundWindow()!=Handle && Native.GetForegroundWindow()!=host) expanded=false;
        Opacity=expanded?.98:1; LayoutPanel();
        if(expanded) FocusPage();
        else if(Native.IsDisplayed(host)) {
            if(Native.GetForegroundWindow()==Handle) Native.SetForegroundWindow(host);
            if(wasVisible && layer!=IntPtr.Zero) {
                Native.StackAbove(layer,host); Native.StackAbove(Handle,layer);
            } else Native.StackAbove(Handle,host);
        }
    }
    void CapturePage() {
        if(body.Width<1 || body.Height<1 || (long)body.Width*body.Height>4000000) return;
        var image=new Bitmap(body.Width,body.Height);
        try {
            if(!Native.PageIsUncovered(Handle,Bounds)) { image.Dispose(); return; }
            using(var capture=Graphics.FromImage(image)) {
                capture.CopyFromScreen(Location,Point.Empty,image.Size);
                // The animation only needs the content inside the rounded page.
                using(var path=Skin.Round(new Rectangle(Point.Empty,image.Size),22))
                using(var outside=new Region(new Rectangle(Point.Empty,image.Size))) {
                    outside.Exclude(path);
                    using(var brush=new SolidBrush(Skin.Paper)) capture.FillRegion(brush,outside);
                }
            }
        }
        catch(Exception) { image.Dispose(); return; }
        try {
            float scale=Math.Min(1f,480f/Math.Max(image.Width,image.Height));
            var snapshot=new Bitmap(Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)),System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(snapshot)) g.DrawImage(image,new Rectangle(Point.Empty,snapshot.Size));
            if(lastPage!=null) lastPage.Dispose(); lastPage=snapshot;
        } finally { image.Dispose(); }
    }
    void FocusPage() {
        Activate();
        var current=list.Items.Cast<ListViewItem>().FirstOrDefault(i=>((Wallpaper)i.Tag).Path==settings.Current);
        if(current!=null) { current.Selected=true; current.EnsureVisible(); }
        filter.Focus(); ShowPreview();
    }
    void AnimatePage() {
        double t=MotionPhase();
        if(chatLocal.IsEmpty || !Visible || (expanded?t>=1:t<=0)) {FinishMotion(); return;}
        var target=chatLocal; target.Offset(lastBounds.Location); target.Intersect(lastBounds);
        if(target.Width<1 || target.Height<1) { expanded=false; FinishMotion(); return; }
        // Both directions sample the same ease-in-out curve and the same two rectangles.
        double k=t*t*(3-2*t);
        var entry=EntryBounds(target);
        int left=(int)Math.Round(entry.Left+(target.Left-entry.Left)*k);
        int top=(int)Math.Round(entry.Top+(target.Top-entry.Top)*k);
        int right=(int)Math.Round(entry.Right+(target.Right-entry.Right)*k);
        int bottom=(int)Math.Round(entry.Bottom+(target.Bottom-entry.Bottom)*k);
        MaximumSize=target.Size;
        Bounds=Rectangle.FromLTRB(left,top,right,bottom);
        Skin.Clip(this,14+(int)(8*k)); Opacity=.12+.86*k; Invalidate();
    }
    static Rectangle EntryBounds(Rectangle chat) {
        return new Rectangle(chat.Right-58,chat.Bottom-40,DotSurface.Size.Width,DotSurface.Size.Height);
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(!animating) return;
        var g=e.Graphics;
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.Low;
        if(lastPage!=null) g.DrawImage(lastPage,ClientRectangle);
        else {
            if(preview.Image!=null) {
                var image=preview.Image;
                float scale=Math.Min(Width*.72f/image.Width,Height*.64f/image.Height);
                float w=image.Width*scale,h=image.Height*scale;
                g.DrawImage(image,(Width-w)/2,(Height-h)/2,w,h);
            } else using(var brush=new SolidBrush(Skin.Pine)) {
                for(int i=-1;i<=1;i++) g.FillEllipse(brush,Width/2+i*8-2,Height/2-2,4,4);
            }
        }
    }
    void LayoutPanel() {
        if(animating || lastBounds.IsEmpty) return;
        if(chatLocal.IsEmpty) { Hide(); return; }
        var chat=chatLocal; chat.Offset(lastBounds.Location); chat.Intersect(lastBounds);
        if(chat.IsEmpty) { Hide(); return; }
        var frame=expanded ? chat : EntryBounds(chat);
        bool layout=Bounds.Size!=frame.Size || body.Visible!=expanded;
        MaximumSize=frame.Size; Bounds=frame;
        if(layout || !expanded) {
            toggle.Visible=!expanded; toggle.Bounds=new Rectangle(0,0,48,28);
            body.Visible=expanded;
            if(expanded) { body.Bounds=new Rectangle(Point.Empty,frame.Size); LayoutPage(); }
            Skin.Clip(this,expanded?22:14);
            if(!expanded && !dotsPresented) dotsPresented=DotSurface.Show(Handle,frame.Location);
        }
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
                probing=false; nextProbe=clock.ElapsedMilliseconds+(startup!=null?0:expanded?650:1500);
                if(startup!=null && startup==intro && startup.Host==target && target==host)
                    startup.ReportContent(!moved && local.Width>0 && local.Height>0 && ready);
                if(moved || target!=host || local.Width<=0 || local.Height<=0 || chatLocal==local) return;
                chatLocal=local; LayoutPanel();
            }); } catch(InvalidOperationException) {}
        });
    }
    void LayoutPage() {
        body.SuspendLayout(); body.AutoScrollPosition=Point.Empty;
        int pad=24, usable=Math.Max(300,body.Width-2*pad-18);
        bool wide=usable>=650;
        int left=wide?(usable-24)*44/100:usable;
        int right=wide?usable-left-24:usable;
        int x=wide?pad+left+24:pad;
        int listHeight=wide?Math.Max(328,body.Height-165):210;
        int y=wide?78:150+listHeight;
        heading.SetBounds(pad,18,Math.Max(140,usable-120),44); back.SetBounds(pad+usable-92,21,92,33);
        searchLabel.SetBounds(pad,78,left,22); searchBox.SetBounds(pad,103,left,32); filter.SetBounds(14,6,left-28,20); Skin.Clip(searchBox,16);
        list.SetBounds(pad,146,left,listHeight-6); Skin.Clip(list,14); list.Columns[0].Width=Math.Max(100,left-22);
        int picHeight=Math.Min(265,Math.Max(140,right*9/16));
        preview.SetBounds(x,y,right,picHeight); Skin.Clip(preview,18); y+=picHeight+8;
        previewTitle.SetBounds(x,y,right,26); y+=34;
        apply.SetBounds(x,y,125,32); nextButton.SetBounds(x+133,y,85,32); y+=50;
        enabled.SetBounds(x,y,132,26); rotate.SetBounds(x+138,y,145,26); y+=36;
        strengthLabel.SetBounds(x,y+4,70,24); opacity.SetBounds(x+72,y,right-72,32); y+=43;
        playlistLabel.SetBounds(x,y,right,24); y+=28;
        imports.SetBounds(x,y+2,right-76,28); import.SetBounds(x+right-68,y,68,30); y+=46;
        refresh.SetBounds(x,y,108,31); quit.SetBounds(x+116,y,90,31); y+=45;
        introEnabled.SetBounds(x,y,126,30); introPreview.SetBounds(x+138,y,100,31); y+=39;
        status.SetBounds(x,y,right,57);
        body.AutoScrollMinSize=new Size(0,y+70);
        body.ResumeLayout(true);
    }
    void DrawWallpaperRow(object sender,DrawListViewSubItemEventArgs e) {
        var g=e.Graphics; var r=e.Bounds;
        var row=Rectangle.Inflate(r,-2,-2); if(row.Width<4 || row.Height<4)return;
        g.FillRectangle(SystemBrushes.Window,r);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var path=Skin.Round(row,10))
        using(var bg=new SolidBrush(e.Item.Selected?Skin.Selected:Skin.Mist)) g.FillPath(bg,path);
        int cy=row.Top+row.Height/2;
        using(var pen=new Pen(e.Item.Checked?Skin.Pine:Skin.Line,1.6f)) g.DrawEllipse(pen,row.Left+3,cy-6,12,12);
        if(e.Item.Checked) using(var b=new SolidBrush(Skin.Pine)) g.FillEllipse(b,row.Left+6,cy-3,6,6);
        var photo=new Rectangle(row.Left+24,row.Top+2,58,row.Height-4);
        int index=thumbs.Images.IndexOfKey(((Wallpaper)e.Item.Tag).Path);
        if(index>=0) {
            var state=g.Save();
            using(var crop=Skin.Round(photo,6)) g.SetClip(crop);
            thumbs.Draw(g,photo.X,photo.Y,photo.Width,photo.Height,index); g.Restore(state);
        }
        var text=Rectangle.FromLTRB(photo.Right+10,row.Top,row.Right-5,row.Bottom);
        TextRenderer.DrawText(g,e.Item.Text,list.Font,text,Skin.Ink,TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
    }
    void ShowPreview() {
        var w=Highlight;
        previewTitle.Text=w==null?"":w.Title; apply.Enabled=w!=null;
        string file=w==null?null:w.Preview;
        RequestPreview(file);
    }
    void RequestPreview(string file) {
        previewPath=file;
        PreviewFrame cached;
        if(file!=null && previewCache.TryGetValue(file,out cached)) {
            recent.Remove(file); recent.AddLast(file);
            preview.Image=cached.Photo; preview.BackgroundImageLayout=ImageLayout.Stretch;
            preview.BackgroundImage=cached.Backdrop; return;
        }
        preview.Image=null; preview.BackgroundImage=null;
        if(file==null || decoding || !IsHandleCreated) return;
        decoding=true;
        int generation=cacheGeneration;
        ThreadPool.QueueUserWorkItem(delegate {
            PreviewFrame decoded=null;
            try { decoded=PreviewFrame.Read(file); } catch(Exception) {}
            try {
                BeginInvoke((Action)delegate {
                    decoding=false;
                    if(decoded!=null && generation==cacheGeneration) {
                        previewCache[file]=decoded; recent.AddLast(file);
                        if(recent.Count>4) {
                            string stale=recent.First.Value; recent.RemoveFirst();
                            previewCache[stale].Dispose(); previewCache.Remove(stale);
                        }
                    } else if(decoded!=null) decoded.Dispose();
                    if(decoded!=null || file!=previewPath || generation!=cacheGeneration) RequestPreview(previewPath);
                    if(animating) Invalidate();
                });
            } catch(InvalidOperationException) { if(decoded!=null) decoded.Dispose(); }
        });
    }
    void ClearImages() {
        cacheGeneration++; primed=false; preview.Image=null; preview.BackgroundImage=null; previewPath=null;
        foreach(var frame in previewCache.Values) frame.Dispose();
        previewCache.Clear(); recent.Clear(); queued.Clear(); thumbs.Images.Clear();
        if(lastPage!=null) {lastPage.Dispose();lastPage=null;}
    }
    void LoadLibrary(bool fresh) {
        error=""; failed=false;
        try {
            ClearImages(); library.Refresh(); playlists=library.Playlists();
            if (fresh) settings.Selected=playlists.Where(p=>p.Key.StartsWith("Monitor")).SelectMany(p=>p.Value).Distinct().ToList();
            settings.Selected.RemoveAll(p=>!library.Items.Any(i=>i.Path==p));
            Changed();
        } catch(Exception ex) { error=ex.Message; }
        imports.Items.Clear(); imports.Items.AddRange(playlists.Keys.Cast<object>().ToArray());
        if(imports.Items.Count>0) imports.SelectedIndex=0;
        Populate();
    }
    void Populate() {
        syncing=true; list.BeginUpdate(); list.Items.Clear();
        foreach(var w in library.Items.Where(w=>w.Title.IndexOf(filter.Text,StringComparison.CurrentCultureIgnoreCase)>=0))
            list.Items.Add(new ListViewItem(w.Title) {Tag=w,Checked=settings.Selected.Contains(w.Path),ImageKey=w.Path});
        var active=list.Items.Cast<ListViewItem>().FirstOrDefault(i=>((Wallpaper)i.Tag).Path==settings.Current);
        if(active==null && list.Items.Count>0) active=list.Items[0];
        if(active!=null) { active.Selected=true; active.EnsureVisible(); }
        list.EndUpdate(); syncing=false; ShowPreview();
    }
    void LoadVisibleThumb() {
        if(list.Items.Count==0 || thumbJobs>=2) return;
        int start=0;
        if(expanded && body.Visible && list.TopItem!=null) start=list.TopItem.Index;
        else {
            var current=list.Items.Cast<ListViewItem>().FirstOrDefault(i=>((Wallpaper)i.Tag).Path==settings.Current);
            if(current!=null) start=Math.Max(0,current.Index-6);
        }
        int end=Math.Min(start+Math.Max(16,list.Height/36+3),list.Items.Count);
        for(int i=start;i<end;i++) {
            var w=(Wallpaper)list.Items[i].Tag;
            if(w.Preview==null || !queued.Add(w.Path)) continue;
            int generation=cacheGeneration; thumbJobs++;
            ThreadPool.QueueUserWorkItem(delegate {
                Bitmap tile=null;
                try {
                    using(var source=Image.FromFile(w.Preview)) {
                        tile=new Bitmap(64,40);
                        using(var g=Graphics.FromImage(tile)) {
                            float scale=Math.Max(64f/source.Width,40f/source.Height);
                            float width=source.Width*scale,height=source.Height*scale;
                            g.DrawImage(source,(64-width)/2,(40-height)/2,width,height);
                        }
                    }
                    BeginInvoke((Action)delegate {
                        thumbJobs--;
                        if(generation!=cacheGeneration) {tile.Dispose(); return;}
                        thumbs.Images.Add(w.Path,tile);
                        foreach(ListViewItem row in list.Items) if(row.Tag==w) { row.ImageKey=w.Path; list.Invalidate(row.Bounds); }
                        tile.Dispose(); LoadVisibleThumb();
                    });
                } catch(Exception) {
                    if(tile!=null)tile.Dispose();
                    try { BeginInvoke((Action)delegate { thumbJobs--; LoadVisibleThumb(); }); } catch(InvalidOperationException) {}
                }
            });
            if(thumbJobs>=2) break;
        }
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
        next=clock.ElapsedMilliseconds+IntervalSeconds*1000; failed=false; error=""; Save();
    }
    void Advance() {
        if(settings.Selected.Count>0) settings.Current=settings.Selected[(settings.Selected.IndexOf(settings.Current)+1)%settings.Selected.Count];
        Changed();
    }
    void Command(string args) {
        using(var p=Process.Start(new ProcessStartInfo(library.Engine,"-control "+args){UseShellExecute=false,CreateNoWindow=true})) {}
    }
    void ClosePlayback(string name,IntPtr window) {
        if(window!=IntPtr.Zero && Native.IsWindow(window)) Native.ShowWindow(window,0);
        if(name!=null && library.Engine!=null) Command("closeWallpaper -location \""+name+"\"");
    }
    void CancelIncoming() {
        fadeTimer.Stop();
        ClosePlayback(pendingName,incoming);
        pendingName=null; pendingFile=null; incoming=IntPtr.Zero;
        if(layer!=IntPtr.Zero) Native.Blend(layer,settings.Opacity);
    }
    void StopLayer() {
        CancelIncoming(); ClosePlayback(activeName,layer);
        activeName=null; opened=null; layer=IntPtr.Zero; wasVisible=false;
    }
    void BeginTransition(Rectangle bounds) {
        // A fresh pop-out avoids WE resetting the currently visible window to its default position.
        pendingName=WindowName+" "+Guid.NewGuid().ToString("N");
        if(sequence++==0 && Native.FindWindow(null,WindowName)==IntPtr.Zero) pendingName=WindowName;
        pendingFile=settings.Current; requested=clock.ElapsedMilliseconds;
        int stagingX=Math.Max(0,SystemInformation.VirtualScreen.Right)+512;
        try {
            Command("openWallpaper -file \""+pendingFile+"\" -playInWindow \""+pendingName+
                "\" -width "+bounds.Width+" -height "+bounds.Height+" -x "+stagingX+" -y 0 -borderless");
            fadeTimer.Start();
        } catch(Exception ex) {
            pendingFile=pendingName=null; failed=true; error=ex.Message;
        }
    }
    void StackPlayback() {
        IntPtr anchor=host;
        if(intro!=null) {
            Native.StackAbove(Handle,host); Native.StackAbove(intro.BackingHandle,Handle);
            anchor=intro.BackingHandle;
        }
        if(wasVisible && layer!=IntPtr.Zero) { Native.StackAbove(layer,anchor); anchor=layer; }
        if(incoming!=IntPtr.Zero && Native.IsWindowVisible(incoming)) {
            Native.StackAbove(incoming,anchor); anchor=incoming;
        }
        Native.StackAbove(intro==null?Handle:intro.WindowHandle,anchor);
    }
    void AdvanceFade() {
        if(pendingName==null) return;
        if(incoming==IntPtr.Zero) {
            var candidate=Native.FindWindow(null,pendingName);
            if(candidate==IntPtr.Zero) {
                if(clock.ElapsedMilliseconds-requested>12000) {
                    CancelIncoming(); failed=true; error="新壁纸未就绪，点击刷新重试。";
                }
                return;
            }
            incoming=candidate;
            // Make it invisible before moving it from the staging area into the chat.
            Native.Blend(incoming,0); Native.AttachPlaybackWindow(incoming,host);
            fadeStart=0;
        }
        if(!settings.Enabled || settings.Current!=pendingFile || !Native.IsWindow(incoming)) {
            CancelIncoming(); return;
        }
        if(!Native.IsDisplayed(host)) {
            if(Native.IsWindowVisible(incoming)) Native.ShowWindow(incoming,0);
            fadeStart=0; return;
        }
        var bounds=Native.ClientBounds(host);
        if(bounds.Width<40 || bounds.Height<40) return;
        if(fadeStart==0 || Native.NeedsAlignment(incoming,bounds)) {
            if(fadeStart==0) Native.Blend(incoming,0);
            Native.Align(incoming,bounds);
            if(fadeStart==0) fadeStart=clock.ElapsedMilliseconds+400;
        }
        double t=Math.Max(0,Math.Min(1,(clock.ElapsedMilliseconds-fadeStart)/480.0));
        double mix=t*t*(3-2*t);
        int front=(int)Math.Round(settings.Opacity*mix);
        Native.Blend(incoming,front);
        if(layer!=IntPtr.Zero) {
            // Preserve the chat's total opacity while the two images overlap.
            int back=(int)Math.Round(100.0*(settings.Opacity-front)/(100-front));
            Native.Blend(layer,back);
        }
        StackPlayback();
        if(t<1) return;
        var old=layer; var oldName=activeName;
        layer=incoming; opened=pendingFile; activeName=pendingName;
        incoming=IntPtr.Zero; pendingFile=pendingName=null;
        fadeTimer.Stop(); wasVisible=true; lastAlpha=settings.Opacity;
        ClosePlayback(oldName,old);
    }
    void CheckLaunch() {
        int pid; Native.GetWindowThreadProcessId(host,out pid);
        try {
            using(var process=Process.GetProcessById(pid)) {
                var started=process.StartTime.ToUniversalTime();
                if(seenLaunches.Add(started.Ticks) && (DateTime.UtcNow-started).TotalSeconds<45 &&
                    settings.StartupAnimation && SystemInformation.IsMenuAnimationEnabled) PlayIntro(false);
            }
        } catch(ArgumentException) {} catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
    }
    void PlayIntro(bool previewMode) {
        if(!Native.IsDisplayed(host)) return;
        if(intro!=null) intro.Close();
        demoIntro=previewMode;
        try {
            intro=new GalaxyIntro(host,previewMode,()=>settings.Enabled && (wasVisible || incoming!=IntPtr.Zero));
            intro.Closed+=delegate { intro=null; demoIntro=false; };
            nextProbe=0;
        } catch(Exception ex) { error="开场动画未能播放 · "+ex.GetBaseException().Message; }
    }
    void UpdateLayer() {
        IntPtr focus=Native.GetForegroundWindow();
        if(focus!=lastFocus) {
            if(focus!=Handle && focus!=layer && Native.IsCodex(focus)) {host=focus; CheckLaunch();}
            if (focus==Handle && host==IntPtr.Zero) {
                foreach(var name in new[]{"ChatGPT","Codex"}) foreach(var process in Process.GetProcessesByName(name)) {
                    using(process) {
                        var candidate=process.MainWindowHandle;
                        if(candidate!=IntPtr.Zero && Native.IsCodex(candidate)) host=candidate;
                    }
                    if(host!=IntPtr.Zero) break;
                }
            }
            if(expanded && lastFocus==Handle && focus==host) SetPage(false);
            lastFocus=focus;
        }
        bool hostVisible=Native.IsDisplayed(host);
        if((opened!=null || pendingName!=null) && (!settings.Enabled || settings.Current==null || !Native.IsWindow(host))) StopLayer();
        if(!hostVisible) {
            if(Visible) Hide();
            if(layer!=IntPtr.Zero && Native.IsWindowVisible(layer)) Native.ShowWindow(layer,0);
            wasVisible=false; return;
        }
        var bounds=Native.ClientBounds(host);
        if(bounds.Width<40 || bounds.Height<40) return;
        ProbeChat();
        if(library.Engine==null && clock.ElapsedMilliseconds>=nextEngineCheck) {
            nextEngineCheck=clock.ElapsedMilliseconds+5000; LoadLibrary(!System.IO.File.Exists(settingsFile));
        }
        if(!expanded && !decoding && preview.Image==null) {
            var initial=library.Items.Find(i=>i.Path==settings.Current);
            if(initial!=null && initial.Preview!=null && (previewPath!=initial.Preview || !primed)) {primed=true; RequestPreview(initial.Preview);}
        }
        LoadVisibleThumb();
        bool resized=bounds!=lastBounds;
        if(resized) { lastBounds=bounds; LayoutPanel(); }
        if(!Visible) Show();
        if(settings.Enabled && settings.Rotate && settings.Selected.Count>1 && clock.ElapsedMilliseconds>=next) Advance();
        if(layer!=IntPtr.Zero && !Native.IsWindow(layer)) {
            layer=IntPtr.Zero; opened=activeName=null; wasVisible=false;
        }
        if(settings.Enabled && settings.Current!=null && library.Engine!=null && !failed &&
            opened!=settings.Current && pendingName==null) BeginTransition(bounds);
        if(layer!=IntPtr.Zero) {
            Native.AttachPlaybackWindow(layer,host);
            if(!wasVisible || resized || Native.NeedsAlignment(layer,bounds)) Native.Align(layer,bounds);
            if(incoming==IntPtr.Zero && (!wasVisible || lastAlpha!=settings.Opacity)) Native.Blend(layer,settings.Opacity);
            wasVisible=true; lastAlpha=settings.Opacity;
        }
        StackPlayback();
        var current=library.Items.Find(w=>w.Path==settings.Current);
        var remaining=TimeSpan.FromMilliseconds(Math.Max(0,next-clock.ElapsedMilliseconds));
        status.Text=error.Length>0 ? error : "已选 "+settings.Selected.Count+" / "+library.Items.Count+
            ((settings.Enabled && settings.Rotate && settings.Selected.Count>1)?"    下一张 "+remaining.ToString(@"m\:ss"):"")+
            Environment.NewLine+(current==null?"勾选壁纸即可开始":current.Title);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        if(intro!=null) intro.Close();
        timer.Stop(); if(hook!=IntPtr.Zero) Native.UnhookWinEvent(hook); StopLayer(); fadeTimer.Dispose(); motion.Dispose(); ClearImages(); base.OnFormClosed(e); Application.ExitThread();
    }
    [STAThread] public static void Main() {
        bool first;
        using(var mutex=new Mutex(true,"Local\\CodexWallpaperPanel",out first)) {
            if(!first) return;
            Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            using(var panel=new PanelWindow(Native.GetForegroundWindow())) { var hwnd=panel.Handle; Application.Run(); }
        }
    }
}



















