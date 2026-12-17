using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;
using Imaging=System.Drawing.Imaging;

internal sealed partial class PanelWindow {
    // The tray entry and playback stay in WinForms. The glass sheet uses one
    // composited WPF window for a rounded outline, its shadow and all controls.
    sealed class GlassPage : Window {
        readonly PanelWindow panel;
        readonly FrameworkElement root;
        readonly Viewbox viewport;
        readonly Grid card,columns;
        readonly ListBox list,sources;
        readonly RadioButton picked;
        readonly TextBox search;
        readonly Slider strength;
        readonly MatrixTransform motion=new MatrixTransform();
        readonly Border outside;
        double Progress { get; set; }
        double motionFrom,elapsed,duration;
        TimeSpan? lastFrame;
        Vector entryOffset;
        double entryScale;
        bool moving;
        GlassMotion compositor;
        readonly DispatcherTimer finish=new DispatcherTimer();
        readonly System.Diagnostics.Stopwatch playback=new System.Diagnostics.Stopwatch();
        Drawing.Rectangle origin;
        readonly List<WallpaperRow> rows=new List<WallpaperRow>();
        readonly Dictionary<string,BitmapSource> photos=new Dictionary<string,BitmapSource>();
        readonly Queue<string> recent=new Queue<string>();
        string activePath,shownPath;
        int libraryGeneration;
        bool loadingPreview,renderingGlass;
        BitmapSource tintSource;
        int tintWidth,tintHeight;
        GifPreview animation;
        bool previewPaused;
        readonly TranslateTransform glint=new TranslateTransform();
        readonly Queue<WallpaperRow> thumbnails=new Queue<WallpaperRow>();
        int workers;
        bool pumpScheduled;
        string active,previewPath;
        long nextStatus;
        bool closing,disposed;
        internal readonly IntPtr WindowHandle;
        internal void StackAbove(IntPtr anchor) {
            // Keep the actual input window in position even while DWM cloaks
            // it. Retiring the animated copy must reveal the page, not Codex.
            Native.StackAbove(WindowHandle,anchor);
            if(compositor!=null && compositor.Visible) Native.StackAbove(compositor.Handle,WindowHandle);
        }
        WallpaperRow Selection { get { return list.SelectedItem as WallpaperRow; } }
        T Part<T>(string name) where T:class { return (T)root.FindName(name); }
        Button ActionButton(string name) { return Part<Button>(name); }

        internal GlassPage(PanelWindow owner) {
            panel=owner;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            Title="Codex-Wallpaper";
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Glass.xaml"))
                root=(FrameworkElement)XamlReader.Load(stream);
            Content=root;
            viewport=Part<Viewbox>("Viewport");
            card=Part<Grid>("Card");
            card.Children.Insert(0,new SheetShadow());
            var highlight=Part<Border>("Glint");
            highlight.RenderTransform=glint;
            card.MouseMove+=delegate(object sender,MouseEventArgs e) {
                if(moving || !SystemParameters.ClientAreaAnimation || closing) return;
                var p=e.GetPosition(card);
                double range=Math.Max(0,card.ActualWidth-highlight.Width-70);
                glint.X=range*(p.X/Math.Max(1,card.ActualWidth)-.5);
                highlight.Opacity=1-.65*Math.Min(1,p.Y/Math.Max(1,card.ActualHeight));
            };
            columns=Part<Grid>("Columns");
            search=Part<TextBox>("Search");
            picked=Part<RadioButton>("Picked");
            list=Part<ListBox>("Library");
            sources=Part<ListBox>("Sources");
            strength=Part<Slider>("Strength");
            viewport.RenderTransform=motion;
            outside=Part<Border>("Outside");
            search.TextChanged+=delegate {
                Part<TextBlock>("Hint").Visibility=VisibleWhen(search.Text.Length==0);
                ActionButton("Clear").Visibility=VisibleWhen(search.Text.Length>0);
                Filter();
            };
            ActionButton("Clear").Click+=delegate { search.Clear(); search.Focus(); };
            picked.Checked+=delegate { Filter(); };
            Part<RadioButton>("All").Checked+=delegate { Filter(); };
            list.SelectionChanged+=delegate { PreviewSelection(); };
            IsVisibleChanged+=delegate { SyncAnimation(); };
            Part<Grid>("Stage").SizeChanged+=delegate { FitPreview(); };
            ActionButton("Playback").Click+=delegate {
                if(animation==null) return;
                animation.Paused=previewPaused=!animation.Paused;
                UpdatePlayback();
            };
            ActionButton("Reload").Click+=delegate { panel.LoadLibrary(false); };
            ActionButton("Return").Click+=delegate { Dismiss(); };
            ActionButton("Settings").Click+=delegate { OpenSheet(false); };
            ActionButton("Playlists").Click+=delegate { OpenSheet(true); };
            ActionButton("Dismiss").Click+=delegate { CloseSheet(); };
            Part<Border>("Shade").MouseLeftButtonDown+=delegate { CloseSheet(); };
            outside.MouseLeftButtonDown+=delegate { Dismiss(); };
            ActionButton("Apply").Click+=delegate {
                var row=Selection;
                if(row==null) return;
                row.Picked=true;
                panel.settings.Current=row.Item.Path;
                Part<CheckBox>("Enabled").IsChecked=true;
                panel.Changed();
            };
            ActionButton("Next").Click+=delegate {
                panel.Advance();
                search.Clear();
                SelectCurrent();
            };
            ActionButton("Import").Click+=delegate {
                var name=sources.SelectedItem as string;
                if(name==null || !panel.playlists.ContainsKey(name)) return;
                panel.settings.Selected=new List<string>(panel.playlists[name]);
                panel.settings.Current=panel.settings.Selected.FirstOrDefault();
                search.Clear();
                panel.Changed();
                RefreshLibrary();
                CloseSheet();
            };
            ActionButton("Demo").Click+=delegate { CloseSheet(); Collapse(); panel.PlayIntro(true); };
            ActionButton("Quit").Click+=delegate { panel.Close(); };
            Switch("Enabled",panel.settings.Enabled,delegate(bool value) { panel.settings.Enabled=value; panel.Changed(); });
            Switch("Rotate",panel.settings.Rotate,delegate(bool value) { panel.settings.Rotate=value; panel.Changed(); });
            Switch("Intro",panel.settings.StartupAnimation,delegate(bool value) { panel.settings.StartupAnimation=value; panel.Save(); });
            strength.Value=panel.settings.Opacity;
            Part<TextBlock>("Percent").Text=panel.settings.Opacity+"%";
            strength.ValueChanged+=delegate {
                panel.settings.Opacity=(int)strength.Value;
                Part<TextBlock>("Percent").Text=panel.settings.Opacity+"%";
                panel.Save();
            };
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Escape) {
                    if(Part<Grid>("Dialog").Visibility==Visibility.Visible) CloseSheet(); else Dismiss();
                    e.Handled=true;
                }
            };
            Closing+=delegate(object sender,CancelEventArgs e) {
                if(!disposed) { e.Cancel=true; Dismiss(); }
            };
            root.SizeChanged+=delegate { LayoutCard(); };
            WindowHandle=new WindowInteropHelper(this).EnsureHandle();
            if(!GalaxyIntro.UseGpu)
                HwndSource.FromHwnd(WindowHandle).CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
            else if((RenderCapability.Tier>>16)>0) {
                try { compositor=new GlassMotion(WindowHandle); }
                catch(Exception ex) { DisableCompositor(ex); }
            }
            finish.Tick+=delegate { CompleteMotion(); };
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
            RefreshLibrary();
        }
        internal void Prepare() {
            // Create templates, virtualized rows and previews without showing
            // a window, taking focus, or starting GIF playback.
            AlignToHost();
            var bounds=panel.lastBounds;
            if(compositor!=null) compositor.Align(bounds);
            var dpi=HwndSource.FromHwnd(WindowHandle).CompositionTarget.TransformFromDevice;
            var size=new Size(bounds.Width*dpi.M11,bounds.Height*dpi.M22);
            UpdateState();
            root.Measure(size);
            root.Arrange(new Rect(size));
            LayoutCard();
            root.UpdateLayout();
        }
        static Visibility VisibleWhen(bool value) { return value?Visibility.Visible:Visibility.Collapsed; }
        void Switch(string name,bool initial,Action<bool> change) {
            var control=Part<CheckBox>(name);
            control.IsChecked=initial;
            control.Checked+=delegate { change(true); };
            control.Unchecked+=delegate { change(false); };
        }
        internal void Release() {
            disposed=true; EndMotion(); StopAnimation(); thumbnails.Clear();
            if(compositor!=null) compositor.Dispose();
            Close();
        }
        void DisableCompositor(Exception ex) {
            System.Diagnostics.Trace.WriteLine(ex);
            if(compositor!=null) compositor.Dispose();
            compositor=null;
        }
        void OpenSheet(bool playlist) {
            Part<TextBlock>("Resolution").Text=DisplayProfile.Read(panel.host).Recommendation;
            Part<TextBlock>("DialogTitle").Text=playlist?"导入播放列表":"插件设置";
            Part<StackPanel>("ImportPane").Visibility=VisibleWhen(playlist);
            Part<StackPanel>("Preferences").Visibility=VisibleWhen(!playlist);
            Part<Grid>("Interior").IsEnabled=false;
            Part<Grid>("Dialog").Visibility=Visibility.Visible;
            SyncAnimation();
            ActionButton("Dismiss").Focus();
        }
        void CloseSheet() {
            Part<Grid>("Dialog").Visibility=Visibility.Collapsed;
            Part<Grid>("Interior").IsEnabled=true;
            SyncAnimation();
        }
        internal void AlignToHost() {
            var bounds=panel.lastBounds;
            if(bounds.IsEmpty) return;
            if(Part<Grid>("Dialog").IsVisible) Part<TextBlock>("Resolution").Text=DisplayProfile.Read(panel.host).Recommendation;
            if(Native.NeedsPlacement(WindowHandle,bounds))
                Native.SetWindowPos(WindowHandle,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x14);
            LayoutCard();
            if(moving && IsVisible) {
                if(compositor!=null) compositor.Align(bounds);
                LocateEntry(panel.EntryOnScreen());
            }
        }
        void LayoutCard() {
            if(root.ActualWidth<=0 || root.ActualHeight<=0) return;
            // Normalize against both the available pixels and the current monitor's DPI.
            double w=root.ActualWidth*.80, h=root.ActualHeight*.80;
            double scale=Math.Max(.86,Math.Min(w/1100,h/610));
            scale=Math.Min(scale,w/470);
            double cw=w/scale,ch=h/scale;
            bool compact=cw<830;
            card.Width=cw; card.Height=ch;
            UpdateGlass();
            viewport.Width=w; viewport.Height=h;
            Part<Grid>("Interior").Margin=compact?new Thickness(14):new Thickness(24,18,24,24);
            Part<TextBlock>("Count").Visibility=VisibleWhen(cw>615);
            Part<TextBlock>("PlaylistText").Visibility=VisibleWhen(cw>540);
            ActionButton("Playlists").Padding=cw>540?new Thickness(16,0,16,0):new Thickness(9,0,9,0);
            var sheet=Part<Border>("Sheet");
            sheet.Width=Math.Min(420,cw-32); sheet.MaxHeight=Math.Max(100,ch-32);
            var details=Part<Grid>("Details");
            columns.ColumnDefinitions[0].Width=new GridLength(compact?1:37,GridUnitType.Star);
            columns.ColumnDefinitions[1].Width=new GridLength(compact?0:18);
            columns.ColumnDefinitions[2].Width=compact?new GridLength(0):new GridLength(63,GridUnitType.Star);
            Grid.SetColumn(details,compact?0:2); Grid.SetRow(details,compact?1:0);
            details.Margin=compact?new Thickness(0,14,0,0):new Thickness(0);
            var pane=Part<Border>("LibraryPane");
            pane.Height=compact?Math.Max(215,Math.Min(380,(ch-100)*.4)):double.NaN;
            details.Height=compact?Math.Max(335,ch-100-pane.Height):double.NaN;
            Part<TextBlock>("Countdown").Visibility=VisibleWhen(compact?cw>510:cw>920);
            bool tight=compact?cw<560:cw<975;
            Part<TextBlock>("NextText").Visibility=VisibleWhen(!tight);
            ActionButton("Next").Padding=new Thickness(tight?12:15,0,tight?12:15,0);
            var scroll=Part<ScrollViewer>("Scroll");
            columns.Height=compact?double.NaN:Math.Max(375,ch-98);
            scroll.VerticalScrollBarVisibility=compact || ch<473 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        }
        internal void Open(Drawing.Rectangle entry) {
            closing=false;
            moving=true;
            Progress=0;
            if(compositor!=null && SystemParameters.ClientAreaAnimation) {
                try { compositor.Cloak(); }
                catch(Exception ex) { DisableCompositor(ex); }
            }
            if(compositor==null) root.Opacity=0;
            AlignToHost();
            CloseSheet(); search.Clear(); SelectCurrent();
            UpdateState();
            Show(); AlignToHost(); root.UpdateLayout();
            LocateEntry(entry);
            root.Opacity=1;
            Activate();
            Animate(true);
            search.Focus();
        }
        void LocateEntry(Drawing.Rectangle entry) {
            origin=entry;
            // The WinForms dots use physical screen pixels. Convert both their
            // centre and the width of the ink to the glass window's local DIPs.
            var centre=root.PointFromScreen(new Point(entry.Left+entry.Width*.5,entry.Top+entry.Height*.5));
            entryOffset=centre-new Point(root.ActualWidth*.5,root.ActualHeight*.5);
            var device=HwndSource.FromHwnd(WindowHandle).CompositionTarget;
            entryScale=Math.Min(1,DotSurface.InkWidth*device.TransformFromDevice.M11/Math.Max(1,viewport.Width));
            if(compositor==null) SetPose(Progress);
        }
        void SetPose(double progress) {
            // Viewport's render origin is its centre. Interpolate the centre
            // and the extent with the very same clock, in either direction.
            Progress=progress;
            double remaining=1-progress;
            double scale=entryScale*remaining+progress;
            motion.Matrix=new Matrix(scale,0,0,scale,entryOffset.X*remaining,entryOffset.Y*remaining);
            outside.Opacity=progress;
        }
        void Animate(bool open) {
            moving=true;
            CompositionTarget.Rendering-=RenderMotion;
            motionFrom=Progress;
            double distance=open?1-motionFrom:motionFrom;
            if(!SystemParameters.ClientAreaAnimation || entryScale>=1 || distance<.001) {
                CompleteMotion();
                return;
            }
            duration=(open?460:400)*Math.Sqrt(distance);
            if(compositor!=null) {
                try {
                    compositor.Play(panel.lastBounds,origin,entryScale,entryScale+(1-entryScale)*motionFrom,
                        open?1:entryScale,duration/1000);
                    playback.Restart();
                    finish.Interval=TimeSpan.FromMilliseconds(duration+12);
                    finish.Start();
                    return;
                } catch(Exception ex) { DisableCompositor(ex); SetPose(motionFrom); }
            }
            elapsed=0;
            lastFrame=null;
            CompositionTarget.Rendering+=RenderMotion;
        }
        void RenderMotion(object sender,EventArgs args) {
            // Start at the first rendered frame. A cold layout or thumbnail
            // upload must not skip the small end of the transition.
            if(!moving || disposed) return;
            if(elapsed>=duration) { CompleteMotion(); return; }
            var now=((RenderingEventArgs)args).RenderingTime;
            if(lastFrame.HasValue)
                elapsed+=Math.Min(32,Math.Max(0,(now-lastFrame.Value).TotalMilliseconds));
            lastFrame=now;
            double t=Math.Min(1,elapsed/duration);
            double eased=.5-.5*Math.Cos(Math.PI*t);
            SetPose(motionFrom+((closing?0:1)-motionFrom)*eased);
        }
        void CompleteMotion() {
            if(closing) { Collapse(); return; }
            // Activation and a wallpaper change can both reorder the windows
            // between timer ticks. Repair the stack before the handoff.
            if(compositor!=null && compositor.Visible) panel.StackPlayback();
            EndMotion();
            SyncAnimation();
        }
        void EndMotion() {
            finish.Stop();
            playback.Reset();
            if(compositor!=null) compositor.Restore();
            CompositionTarget.Rendering-=RenderMotion;
            moving=false;
            SetPose(1);
            if(!disposed) ScheduleThumbnails();
        }
        internal void Dismiss() {
            if(closing || !IsVisible) return;
            if(playback.IsRunning) {
                finish.Stop();
                double t=Math.Min(1,playback.Elapsed.TotalMilliseconds/duration);
                Progress=motionFrom+(1-motionFrom)*GalaxyScene.Ease(t);
            }
            closing=true;
            if(animation!=null) animation.Paused=true;
            LocateEntry(panel.EntryOnScreen());
            Animate(false);
        }
        internal void Collapse() {
            closing=false;
            bool restore=IsActive;
            Hide();
            EndMotion();
            panel.expanded=false;
            panel.nextProbe=0;
            panel.RestoreEntry(restore);
        }
        internal void RefreshLibrary() {
            StopAnimation();
            libraryGeneration++;
            thumbnails.Clear(); photos.Clear(); recent.Clear(); rows.Clear();
            active=previewPath=activePath=shownPath=null;
            tintSource=null;
            nextStatus=0;
            Part<Border>("Tint").Background=null;
            foreach(var item in panel.library.Items) rows.Add(new WallpaperRow(this,item));
            sources.ItemsSource=panel.playlists.Keys.ToArray();
            sources.SelectedIndex=sources.Items.Count>0?0:-1;
            ActionButton("Import").IsEnabled=sources.Items.Count>0;
            Part<TextBlock>("ImportNote").Text=sources.Items.Count>0?"导入将替换当前勾选的轮换列表。":"暂未找到可导入的列表，请在 Wallpaper Engine 中保存播放列表后刷新。";
            Filter();
        }
        void Filter() {
            var previous=Selection;
            string query=search.Text.Trim();
            var items=rows.Where(r=>(picked.IsChecked!=true || r.Picked) &&
                r.Title.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
            list.ItemsSource=items;
            Part<TextBlock>("Empty").Text=items.Count>0?"":query.Length>0?"没有匹配的壁纸":"暂无壁纸";
            if(previous!=null && items.Contains(previous)) {
                list.SelectedItem=previous;
                list.ScrollIntoView(previous);
            }
            else SelectCurrent();
            PreviewSelection();
        }
        void SelectCurrent() {
            var current=list.Items.Cast<WallpaperRow>().FirstOrDefault(r=>r.Item.Path==panel.settings.Current);
            if(current!=null) list.SelectedItem=current;
            else if(list.Items.Count>0) list.SelectedIndex=0;
            if(list.SelectedItem!=null) list.ScrollIntoView(list.SelectedItem);
        }
        internal void Tick() {
            if(moving) return;
            if(panel.clock.ElapsedMilliseconds>=nextStatus || panel.error!=Part<TextBlock>("ErrorText").Text)
                UpdateState();
        }
        internal void UpdateState() {
            nextStatus=panel.clock.ElapsedMilliseconds+1000;
            var settings=panel.settings;
            Part<TextBlock>("Count").Text="已选 "+settings.Selected.Count+" / "+rows.Count;
            bool rotating=settings.Enabled && settings.Rotate && settings.Selected.Count>1;
            var remaining=TimeSpan.FromMilliseconds(Math.Max(0,panel.next-panel.clock.ElapsedMilliseconds));
            Part<TextBlock>("Countdown").Text=rotating?remaining.ToString(@"m\:ss"):"";
            Part<TextBlock>("ErrorText").Text=panel.error;
            Part<Border>("ErrorBox").Visibility=VisibleWhen(panel.error.Length>0);
            ActionButton("Next").IsEnabled=settings.Selected.Count>1;
            if(active!=settings.Current) {
                bool follow=active!=null && Selection!=null && Selection.Item.Path==active;
                active=settings.Current;
                var playing=rows.Find(r=>r.Item.Path==active);
                activePath=playing==null?null:playing.Item.Preview;
                if(follow && playing!=null && list.Items.Contains(playing)) SelectCurrent();
                UpdateImages();
            }
            UpdateActions();
        }
        void UpdateActions() {
            bool current=Selection!=null && Selection.Item.Path==panel.settings.Current && panel.settings.Enabled;
            Part<Border>("Playing").Visibility=VisibleWhen(current);
            ActionButton("Apply").Visibility=VisibleWhen(!current);
            ActionButton("Apply").IsEnabled=Selection!=null;
            ActionButton("Next").Margin=new Thickness(current?0:10,0,0,0);
        }
        void PreviewSelection() {
            var row=Selection;
            var title=Part<TextBlock>("Title");
            title.Text=row==null?"":row.Title;
            title.ToolTip=title.Text;
            previewPath=row==null?null:row.Item.Preview;
            UpdateImages(); UpdateActions();
        }
        void UpdateImages() {
            BitmapSource photo=null,back=null;
            bool ready=previewPath==null || photos.TryGetValue(previewPath,out photo);
            if(shownPath!=previewPath || photo==null) {
                StopAnimation();
                shownPath=photo==null?null:previewPath;
                previewPaused=!SystemParameters.ClientAreaAnimation;
                // Reuse the visible row while its full-size still is being read.
                BitmapSource poster=ready?photo:Selection.Thumbnail;
                Part<Border>("Photo").Background=poster==null?null:new ImageBrush(poster){Stretch=Stretch.Uniform};
                FitPreview();
                Part<Border>("Bleed").Background=poster==null?null:
                    new ImageBrush(GlassMaterial.Diffuse(poster,26)){Stretch=Stretch.UniformToFill};
                Part<TextBlock>("Missing").Visibility=VisibleWhen(ready && photo==null);
                Part<TextBlock>("Format").Text=photo==null?"":Path.GetExtension(previewPath).TrimStart('.').ToUpperInvariant();
                Part<TextBlock>("Format").ToolTip=previewPath;
                SyncAnimation();
            }
            bool haveBack=activePath==null || photos.TryGetValue(activePath,out back);
            if(haveBack && tintSource!=back) {
                tintSource=back;
                tintWidth=0;
                if(back==null) Part<Border>("Tint").Background=null;
                else UpdateGlass();
            }
            // Coalesce rapid selections. After each decode, re-evaluate both
            // destinations so a background request cannot replace a preview.
            if(!loadingPreview && (!ready || !haveBack)) RequestImage(!ready?previewPath:activePath);
        }
        // Bound GIF invalidations to the actual picture, especially on 4K
        // monitors where most workshop previews occupy only the middle third.
        void FitPreview() {
            var stage=Part<Grid>("Stage");
            var photo=Part<Border>("Photo");
            var brush=photo.Background as ImageBrush;
            if(brush==null || stage.ActualWidth<1 || stage.ActualHeight<1) return;
            var image=brush.ImageSource;
            double scale=Math.Min(stage.ActualWidth/image.Width,stage.ActualHeight/image.Height);
            photo.Width=image.Width*scale; photo.Height=image.Height*scale;
            double radius=Math.Max(0,21-Math.Max(stage.ActualWidth-photo.Width,stage.ActualHeight-photo.Height)*.5);
            photo.CornerRadius=new CornerRadius(radius,radius,0,0);
        }
        void UpdateGlass() {
            if(tintSource==null || renderingGlass || disposed || card.Width<=0 || card.Height<=0) return;
            double scale=512/Math.Max(card.Width,card.Height);
            int w=Math.Max(8,(int)Math.Round(card.Width*scale/8)*8);
            int h=Math.Max(8,(int)Math.Round(card.Height*scale/8)*8);
            if(w==tintWidth && h==tintHeight) return;
            var photo=tintSource;
            renderingGlass=true;
            ThreadPool.QueueUserWorkItem(delegate {
                var glass=GlassMaterial.Refract(photo,w,h,Math.Max(1,32*scale));
                Dispatcher.BeginInvoke((Action)delegate {
                    renderingGlass=false;
                    if(disposed) return;
                    if(tintSource==photo) {
                        tintWidth=w; tintHeight=h;
                        Part<Border>("Tint").Background=new ImageBrush(glass){Stretch=Stretch.Fill};
                    }
                    UpdateGlass();
                });
            });
        }
        void StopAnimation() {
            if(animation==null) return;
            animation.Dispose();
            animation=null;
            ActionButton("Playback").Visibility=Visibility.Collapsed;
            BitmapSource still;
            if(shownPath!=null && photos.TryGetValue(shownPath,out still) && still!=null)
                Part<Border>("Photo").Background=new ImageBrush(still){Stretch=Stretch.Uniform};
        }
        void SyncAnimation() {
            if(!IsVisible || disposed || closing || Part<Grid>("Dialog").Visibility==Visibility.Visible) {
                StopAnimation();
                return;
            }
            if(moving || animation!=null || shownPath==null || !String.Equals(Path.GetExtension(shownPath),".gif",StringComparison.OrdinalIgnoreCase)) return;
            animation=new GifPreview(shownPath,delegate(WriteableBitmap bitmap) {
                Part<Border>("Photo").Background=new ImageBrush(bitmap){Stretch=Stretch.Uniform};
                ActionButton("Playback").Visibility=Visibility.Visible;
                UpdatePlayback();
            });
            animation.Paused=previewPaused;
        }
        void UpdatePlayback() {
            bool paused=animation.Paused;
            Part<FrameworkElement>("PlayIcon").Visibility=VisibleWhen(paused);
            Part<FrameworkElement>("PauseIcon").Visibility=VisibleWhen(!paused);
            string label=paused?"播放预览":"暂停预览";
            ActionButton("Playback").ToolTip=label;
            System.Windows.Automation.AutomationProperties.SetName(ActionButton("Playback"),label);
        }
        // The list and the optical backing only need a still, even for GIFs.
        static BitmapSource Decode(string path,int limit) {
            try {
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var source=Drawing.Image.FromStream(input)) {
                    double scale=Math.Min(1,limit/(double)Math.Max(source.Width,source.Height));
                    int w=Math.Max(1,(int)Math.Round(source.Width*scale));
                    int h=Math.Max(1,(int)Math.Round(source.Height*scale));
                    using(var tile=new Drawing.Bitmap(w,h,Imaging.PixelFormat.Format32bppPArgb)) {
                        using(var g=Drawing.Graphics.FromImage(tile)) {
                            g.InterpolationMode=Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(source,new Drawing.Rectangle(0,0,w,h));
                        }
                        var data=tile.LockBits(new Drawing.Rectangle(0,0,w,h),Imaging.ImageLockMode.ReadOnly,tile.PixelFormat);
                        try {
                            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,data.Scan0,data.Stride*h,data.Stride);
                            image.Freeze();
                            return image;
                        } finally { tile.UnlockBits(data); }
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
              catch(OutOfMemoryException) {} catch(System.Runtime.InteropServices.ExternalException) {}
            return null;
        }
        void RequestImage(string path) {
            loadingPreview=true;
            int generation=libraryGeneration;
            var bounds=panel.lastBounds;
            int width=Math.Max(960,Math.Min(1920,(int)(bounds.Width*.52)));
            ThreadPool.QueueUserWorkItem(delegate {
                var image=Decode(path,width);
                Dispatcher.BeginInvoke((Action)delegate {
                    loadingPreview=false;
                    if(disposed) return;
                    if(generation==libraryGeneration) {
                        photos[path]=image; recent.Enqueue(path);
                        while(recent.Count>4) photos.Remove(recent.Dequeue());
                    }
                    UpdateImages();
                });
            });
        }
        void ScheduleThumbnails() {
            if(pumpScheduled) return;
            pumpScheduled=true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)PumpThumbnails);
        }
        void PumpThumbnails() {
            pumpScheduled=false;
            if(moving || disposed) return;
            while(workers<2 && thumbnails.Count>0) {
                var row=thumbnails.Dequeue();
                if(list.ItemContainerGenerator.ContainerFromItem(row)==null) {
                    row.ResetRequest();
                    continue;
                }
                workers++;
                ThreadPool.QueueUserWorkItem(delegate {
                    var image=Decode(row.Item.Preview,180);
                    Dispatcher.BeginInvoke((Action)delegate {
                        workers--;
                        if(disposed) return;
                        row.SetImage(image); PumpThumbnails();
                    },DispatcherPriority.Background);
                });
            }
        }
        sealed class WallpaperRow : INotifyPropertyChanged {
            readonly GlassPage page;
            internal readonly Wallpaper Item;
            bool requested;
            BitmapSource thumbnail;
            public event PropertyChangedEventHandler PropertyChanged;
            internal WallpaperRow(GlassPage page,Wallpaper item) { this.page=page; Item=item; }
            public string Title { get { return Item.Title; } }
            public string Kind {
                get {
                    switch((Item.Type??"").ToLowerInvariant()) {
                        case "scene":return "场景";
                        case "web":return "网页";
                        case "video":return "视频";
                        default:return "壁纸";
                    }
                }
            }
            public bool Picked {
                get { return page.panel.settings.Selected.Contains(Item.Path); }
                set {
                    if(Picked==value) return;
                    if(value) page.panel.settings.Selected.Add(Item.Path);
                    else page.panel.settings.Selected.Remove(Item.Path);
                    page.panel.Changed();
                    if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs("Picked"));
                    if(page.picked.IsChecked==true) page.Dispatcher.BeginInvoke((Action)page.Filter);
                }
            }
            public BitmapSource Thumbnail {
                get {
                    if(!requested && Item.Preview!=null) {
                        requested=true; page.thumbnails.Enqueue(this); page.ScheduleThumbnails();
                    }
                    return thumbnail;
                }
            }
            internal void ResetRequest() { requested=false; }
            internal void SetImage(BitmapSource image) {
                thumbnail=image;
                if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs("Thumbnail"));
            }
        }
    }
}

// Draw the shadow from eight reusable slices. A live blur over the entire card
// would need screen-sized intermediate textures during every size transition.
internal sealed class SheetShadow : FrameworkElement {
    const int Radius=32, Blur=36, Edge=Radius+Blur;
    static readonly BitmapSource[] tiles=CreateTiles();
    static BitmapSource[] CreateTiles() {
        const int span=Edge*2+2;
        var opacity=new byte[span*span*4];
        for(int y=0;y<span;y++) {
            for(int x=0;x<span;x++) {
                double dx=Math.Max(0,Math.Abs(x+.5-span*.5)-1);
                double dy=Math.Max(0,Math.Abs(y+.5-span*.5)-1);
                double distance=Math.Sqrt(dx*dx+dy*dy)-Radius;
                double shade=.44/(1+Math.Exp(distance/7))+.19/(1+Math.Exp(distance/2));
                // Fade the inside edge to zero so it cannot show through the sheet.
                double inner=GalaxyScene.Ease((distance+18)/10);
                opacity[(y*span+x)*4+3]=(byte)Math.Round(255*shade*inner);
            }
        }
        var source=BitmapSource.Create(span,span,96,96,PixelFormats.Pbgra32,null,opacity,span*4);
        source.Freeze();
        var result=new BitmapSource[9];
        int[] corners={0,Edge,Edge+2,span};
        for(int i=0;i<9;i++) {
            if(i==4) continue;
            int x=i%3,y=i/3;
            result[i]=new CroppedBitmap(source,new Int32Rect(corners[x],corners[y],
                corners[x+1]-corners[x],corners[y+1]-corners[y]));
            result[i].Freeze();
        }
        return result;
    }
    protected override void OnRender(DrawingContext dc) {
        if(ActualWidth<2*Radius || ActualHeight<2*Radius) return;
        double[] xs={-Blur,Radius,ActualWidth-Radius,ActualWidth+Blur};
        double[] ys={-Blur+8,Radius+8,ActualHeight-Radius+8,ActualHeight+Blur+8};
        for(int i=0;i<tiles.Length;i++) {
            if(tiles[i]==null) continue;
            int x=i%3,y=i/3;
            dc.DrawImage(tiles[i],new Rect(xs[x],ys[y],xs[x+1]-xs[x],ys[y+1]-ys[y]));
        }
    }
}
