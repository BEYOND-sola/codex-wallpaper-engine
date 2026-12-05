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
    Wallpaper Highlight { get { return list.SelectedItems.Count==0?null:list.SelectedItems[0].Tag as Wallpaper; } }
    readonly TextBox filter = new TextBox();
    readonly CheckBox enabled = new SlideSwitch(), rotate = new SlideSwitch();
    readonly TrackBar opacity = new TrackBar();
    readonly Label status = new Label(), displayProfile = new Label();
    readonly ComboBox imports = new ComboBox();
    readonly Capsule toggle = new Capsule {Dots=true};
    readonly Panel searchBox=new Panel();
    readonly PageCorners corners=new PageCorners();
    readonly ToolTip hints=new ToolTip();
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
    bool expanded, syncing, wasVisible;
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
        Font = new Font("Microsoft YaHei UI",9); BackColor = Color.FromArgb(31,35,43); ForeColor = Color.WhiteSmoke;
        Controls.Add(body); Controls.Add(toggle);
        DoubleBuffered=true; toggle.Text="•••"; toggle.AccessibleName="壁纸菜单"; toggle.FlatStyle=FlatStyle.Flat;
        toggle.FlatAppearance.BorderSize=0; toggle.BackColor=Color.FromArgb(44,49,58);
        toggle.Click += delegate { SetPage(!expanded); };
        body.BackColor=Color.FromArgb(21,26,32); body.AutoScroll=true;
        Add(heading,"壁纸库");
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
        Add(displayProfile,"");
        Add(status,""); status.ForeColor=Color.FromArgb(160,184,191); status.Padding=new Padding(8,4,0,0);
        body.BackColor=BackColor=Skin.Paper; ForeColor=Skin.Ink;
        foreach(Control c in body.Controls) { c.ForeColor=Skin.Ink; c.BackColor=Skin.Paper; }
        list.BackColor=Skin.Mist; list.OwnerDraw=true;
        list.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e){ e.DrawDefault=true; };
        list.DrawSubItem+=DrawWallpaperRow;
        displayProfile.ForeColor=searchLabel.ForeColor=playlistLabel.ForeColor=status.ForeColor=strengthLabel.ForeColor=Skin.Muted;
        preview.BackColor=Color.FromArgb(214,225,215);
        searchBox.BackColor=Skin.Mist; body.Controls.Add(searchBox); searchBox.Controls.Add(filter);
        filter.BorderStyle=BorderStyle.None; filter.BackColor=Skin.Mist;
        imports.FlatStyle=FlatStyle.Flat; imports.BackColor=Skin.Mist;
        toggle.BackColor=Skin.Mist; toggle.ForeColor=Skin.Pine;
        Controls.Add(back); back.Dots=true; back.Text=String.Empty; back.BackColor=Skin.Paper; back.AccessibleName="返回聊天"; hints.SetToolTip(back,"返回聊天");
        back.Visible=false;
        // Only the glyphs have a child window. The panel owns the space between them.
        using(var glyphs=new System.Drawing.Drawing2D.GraphicsPath()) {
            for(int i=-1;i<=1;i++) glyphs.AddEllipse(DotSurface.Size.Width/2+i*8-4,DotSurface.Size.Height/2-4,8,8);
            back.Region=new Region(glyphs);
        }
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
        fadeTimer.Tick+=delegate { try { AdvanceFade(); } catch(Exception ex) { RetryTransition(ex.Message); } };
        introEnabled.Checked=settings.StartupAnimation;
        introEnabled.CheckedChanged+=delegate { settings.StartupAnimation=introEnabled.Checked; Save(); };
        onShow=delegate(IntPtr h,uint ev,IntPtr window,int obj,int child,uint thread,uint ts) {
            if(obj==0 && child==0 && window!=host && Native.ClientBounds(window).Width>=320 &&
               Native.IsDisplayed(window) && Native.IsCodex(window)) AdoptHost(window);
        };
        showHook=Native.SetWinEventHook(0x8002,0x8002,IntPtr.Zero,onShow,0,0,2);
        if(settings.StartupAnimation && SystemInformation.IsMenuAnimationEnabled) GalaxyIntro.WarmUp();
        if(host!=IntPtr.Zero) CheckLaunch();
        LoadLibrary(fresh); LayoutPanel();
        timer.Tick += delegate { try { UpdateLayer(); } catch(Exception ex) { error=ex.Message; status.Text=error; } };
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
        corners.Hide();
        if(!open && !animating && body.Visible) CapturePage();
        if(dotsPresented) { DotSurface.Reset(Handle); dotsPresented=false; }
        back.Visible=false;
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
        Opacity=1; LayoutPanel();
        if(expanded) { FocusPage(); Refresh(); }
        else if(Native.IsDisplayed(host)) {
            if(Native.GetForegroundWindow()==Handle) Native.SetForegroundWindow(host);
            if(wasVisible && layer!=IntPtr.Zero) {
                Native.StackAbove(layer,host); Native.StackAbove(Handle,layer);
            } else Native.StackAbove(Handle,host);
        }
    }
    void CapturePage() {
        if(body.Width<1 || body.Height<1 || (long)body.Width*body.Height>4000000) return;
        var image=new Bitmap(ClientSize.Width,ClientSize.Height);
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
        if(!animating) { e.Graphics.Clear(BackColor); return; }
        var g=e.Graphics;
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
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
        bool layout=Bounds.Size!=frame.Size || body.Visible!=expanded || (expanded && body.Width!=frame.Width);
        MaximumSize=frame.Size; Bounds=frame;
        if(layout || !expanded) {
            toggle.Visible=!expanded; toggle.Bounds=new Rectangle(0,0,48,28);
            body.Visible=expanded;
            back.Visible=expanded;
            if(expanded) {
                back.Bounds=EntryBounds(ClientRectangle); back.BringToFront();
                body.Bounds=new Rectangle(0,0,ClientSize.Width,Math.Max(1,back.Top-4));
                LayoutPage();
            } else { corners.Hide(); Skin.Clip(this,14); }
            if(!expanded && !dotsPresented) dotsPresented=DotSurface.Show(Handle,frame.Location);
        }
        if(expanded && Visible) corners.Place(this);
    }
    bool OverReturn(Point point) {
        return expanded && !animating && back.Visible && back.Bounds.Contains(point);
    }
    protected override void OnMouseClick(MouseEventArgs e) {
        base.OnMouseClick(e);
        if(e.Button==MouseButtons.Left && OverReturn(e.Location)) back.PerformClick();
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        bool over=OverReturn(e.Location);
        Cursor=over?Cursors.Hand:Cursors.Default;
        if(over!=returnHover) {
            returnHover=over;
            hints.SetToolTip(this,over?"返回聊天":null);
        }
    }
    bool returnHover;
    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if(returnHover) { returnHover=false; Cursor=Cursors.Default; hints.SetToolTip(this,null); }
    }
    protected override void OnVisibleChanged(EventArgs e) {
        base.OnVisibleChanged(e);
        if(corners==null) return;
        if(!Visible) corners.Hide();
        else if(expanded && !animating) corners.Place(this);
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
        Point scroll=body.AutoScrollPosition;
        body.SuspendLayout();
        body.AutoScrollPosition=Point.Empty;
        int pad=Math.Max(10,Math.Min(32,body.Width/42));
        int usable=Math.Max(1,body.Width-2*pad-SystemInformation.VerticalScrollBarWidth);
        int line=Math.Max(22,Font.Height+6), button=line+8;
        bool wide=usable>=Math.Max(620,Font.Height*34);
        int left=wide?(usable-pad)*44/100:usable;
        int right=wide?usable-left-pad:usable, x=wide?pad+left+pad:pad;
        int titlePx=Math.Max(15,Math.Min(Math.Min(44,body.Height/15),usable/4));
        if(heading.Font.Unit!=GraphicsUnit.Pixel || heading.Font.Size!=titlePx) {
            var old=heading.Font;
            heading.Font=new Font(Font.FontFamily,titlePx,FontStyle.Bold,GraphicsUnit.Pixel);
            if(old!=Font) old.Dispose();
        }
        var titleSize=TextRenderer.MeasureText(heading.Text,heading.Font);
        heading.SetBounds(pad,pad,usable,titleSize.Height+4);
        int start=heading.Bottom+pad/2;
        searchLabel.SetBounds(pad,start,left,line);
        searchBox.SetBounds(pad,searchLabel.Bottom+4,left,button);
        filter.SetBounds(12,(button-filter.PreferredHeight)/2,Math.Max(1,left-24),filter.PreferredHeight);
        Skin.Clip(searchBox,button/2);
        int listTop=searchBox.Bottom+8;
        int listHeight=wide?Math.Max(180,body.Height-listTop-pad):Math.Max(145,Math.Min(265,body.Height/3));
        list.SetBounds(pad,listTop,left,listHeight);
        Skin.Clip(list,14); list.Columns[0].Width=Math.Max(1,left-SystemInformation.VerticalScrollBarWidth-4);

        bool stacked=right<Math.Max(245,Font.Height*15);
        int row=stacked?2*button+4:button;
        int y=wide?start:list.Bottom+pad;
        int textBlock=3*line;
        int fixedHeight=4*row+2*button+3*line+textBlock+4;
        int space=body.Height-pad-y-fixedHeight;
        int picture=Math.Max(105,Math.Min(Math.Max(120,right*9/16),space-8*6));
        int gap=Math.Max(6,(space-picture)/8);
        preview.SetBounds(x,y,right,picture); Skin.Clip(preview,18);
        previewTitle.SetBounds(x,preview.Bottom+4,right,line);
        y=previewTitle.Bottom+gap;
        LayoutPair(apply,nextButton,x,y,right,button,stacked); y+=row+gap;
        LayoutPair(enabled,rotate,x,y,right,button,stacked); y+=row+gap;
        int labelWidth=Math.Min(right/2,strengthLabel.PreferredWidth+10);
        strengthLabel.SetBounds(x,y,labelWidth,button); opacity.SetBounds(x+labelWidth,y,right-labelWidth,button); y+=button+gap;
        playlistLabel.SetBounds(x,y,right,line); y+=line;
        int importWidth=Math.Min(74,right/3);
        imports.SetBounds(x,y,Math.Max(1,right-importWidth-8),button);
        import.SetBounds(x+right-importWidth,y,importWidth,button); y+=button+gap;
        LayoutPair(refresh,quit,x,y,right,button,stacked); y+=row+gap;
        LayoutPair(introEnabled,introPreview,x,y,right,button,stacked); y+=row+gap;
        displayProfile.SetBounds(x,y,right,line); y+=line+gap;
        status.SetBounds(x,y,right,textBlock);
        body.AutoScrollMinSize=new Size(0,Math.Max(list.Bottom,status.Bottom)+pad);
        body.ResumeLayout(true);
        body.AutoScrollPosition=new Point(-scroll.X,-scroll.Y);
    }
    static void LayoutPair(Control first,Control second,int x,int y,int width,int height,bool stacked) {
        int part=stacked?width:(width-8)/2;
        first.SetBounds(x,y,part,height);
        if(stacked) second.SetBounds(x,first.Bottom+4,width,height);
        else second.SetBounds(first.Right+8,y,width-part-8,height);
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
        error=""; retryAt=0; retryDelay=2000;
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
        next=clock.ElapsedMilliseconds+IntervalSeconds*1000; retryAt=0; retryDelay=2000; error=""; Save();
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
        Native.StackAbove(intro==null?Handle:intro.WindowHandle,anchor);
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
        var saved=settings.WindowBounds;
        if(saved==null || saved.Length!=4 || saved[0]!=bounds.X || saved[1]!=bounds.Y || saved[2]!=bounds.Width || saved[3]!=bounds.Height) {
            settings.WindowBounds=new[]{bounds.X,bounds.Y,bounds.Width,bounds.Height}; saveBoundsAt=clock.ElapsedMilliseconds+600;
        }
        if(saveBoundsAt!=0 && clock.ElapsedMilliseconds>=saveBoundsAt) { saveBoundsAt=0; Save(); }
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
        if(activeName!=null) {
            var actual=Native.FindWindow(null,activeName);
            if(actual!=layer) { layer=actual; wasVisible=false; }
            if(actual==IntPtr.Zero) { opened=activeName=null; }
        }
        if(settings.Enabled && settings.Current!=null && library.Engine!=null && clock.ElapsedMilliseconds>=retryAt &&
            opened!=settings.Current && pendingName==null) BeginTransition(bounds);
        if(layer!=IntPtr.Zero) {
            Native.AttachPlaybackWindow(layer,host);
            if(!wasVisible || !Native.IsWindowVisible(layer) || resized || Native.NeedsAlignment(layer,bounds)) Native.Align(layer,bounds);
            Native.AlignRenderer(layer,false);
            if(incoming==IntPtr.Zero && !Native.HasOpacity(layer,settings.Opacity)) Native.Blend(layer,settings.Opacity);
            wasVisible=true;
        }
        StackPlayback();
        var current=library.Items.Find(w=>w.Path==settings.Current);
        var remaining=TimeSpan.FromMilliseconds(Math.Max(0,next-clock.ElapsedMilliseconds));
        if(expanded) displayProfile.Text=DisplayProfile.Read(host).Recommendation;
        status.Text=error.Length>0 ? error : "已选 "+settings.Selected.Count+" / "+library.Items.Count+
            ((settings.Enabled && settings.Rotate && settings.Selected.Count>1)?"    下一张 "+remaining.ToString(@"m\:ss"):"")+
            Environment.NewLine+(current==null?"勾选壁纸即可开始":current.Title);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        if(intro!=null) intro.Close();
        hints.Dispose();
        timer.Stop(); if(showHook!=IntPtr.Zero) Native.UnhookWinEvent(showHook);
        launchRequest.Dispose(); launchReady.Dispose();
        if(hook!=IntPtr.Zero) Native.UnhookWinEvent(hook); StopLayer(); fadeTimer.Dispose(); motion.Dispose(); ClearImages(); base.OnFormClosed(e); Application.ExitThread();
    }
    [STAThread] public static void Main(string[] args) {
        if(args.Length==2 && args[0]=="--launch" && File.Exists(args[1])) {
            var powershell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            using(Process.Start(new ProcessStartInfo(powershell,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+args[1]+"\" -LaunchCodex"){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})) {}
            return;
        }
        bool first;
        using(var mutex=new Mutex(true,"Local\\CodexWallpaperPanel",out first)) {
            if(!first) return;
            Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            using(var panel=new PanelWindow(Native.GetForegroundWindow())) { var hwnd=panel.Handle; Application.Run(); }
        }
    }
}



















