using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private bool immersive;
        private WindowState previousState;
        private ViewMode previousView;
        private WindowChrome previousChrome;
        private bool hiddenStyleDirty;
        private Border readingHint;
        private System.Windows.Threading.DispatcherTimer readingHintTimer;

        private void ShowReadingHint()
        {
            if (readingHint == null)
            {
                var text = new TextBlock { FontSize = 13 };
                text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                readingHint = new Border { Child = text, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(16, 8, 16, 8), CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 18, 0, 0), BorderThickness = new Thickness(1) };
                readingHint.SetResourceReference(Border.BackgroundProperty, "Surface");
                readingHint.SetResourceReference(Border.BorderBrushProperty, "Border");
                Grid.SetRow(readingHint, 2);
                Panel.SetZIndex(readingHint, 50);
                root.Children.Add(readingHint);
                readingHintTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                readingHintTimer.Tick += delegate { HideReadingHint(); };
            }
            ((TextBlock)readingHint.Child).Text = "按 Esc 或 " + settings.Shortcuts.Display("F11") + " 退出沉浸阅读";
            readingHint.Visibility = Visibility.Visible;
            readingHintTimer.Start();
        }

        private void HideReadingHint()
        {
            if (readingHintTimer != null) readingHintTimer.Stop();
            if (readingHint != null) readingHint.Visibility = Visibility.Collapsed;
        }

        private void ToggleImmersion()
        {
            if (!immersive && startPage.Visibility == Visibility.Visible) return;
            var window = Host;
            if (!immersive)
            {
                previousView = viewMode;
                SetViewMode(ViewMode.Preview);
                settings.View = previousView;
                settings.Save();
                if (previewFailure != null || viewMode != ViewMode.Preview) return;
                previousState = window.WindowState;
                previousChrome = WindowChrome.GetWindowChrome(window);
                immersive = true;
                window.WindowState = WindowState.Normal;
                WindowChrome.SetWindowChrome(window, null);
                window.WindowStyle = WindowStyle.None;
                window.ResizeMode = ResizeMode.NoResize;
                window.WindowState = WindowState.Maximized;
                UpdateTabFrame();
                sidebarColumn.Width = new GridLength(0);
                sidebarPanel.Visibility = sidebarResizer.Visibility = Visibility.Collapsed;
                root.RowDefinitions[0].Height = root.RowDefinitions[3].Height = new GridLength(0);
                tabBar.Visibility = Visibility.Collapsed;
                root.MouseMove += ReadingEdge;
                ShowReadingHint();
            }
            else
            {
                root.MouseMove -= ReadingEdge;
                HideReadingHint();
                immersive = false;
                root.RowDefinitions[0].Height = new GridLength(TitleBarHeight);
                root.RowDefinitions[3].Height = new GridLength(26);
                tabBar.Visibility = Visibility.Visible;
                window.WindowState = WindowState.Normal;
                window.ResizeMode = ResizeMode.CanResize;
                window.WindowStyle = WindowStyle.SingleBorderWindow;
                WindowChrome.SetWindowChrome(window,previousChrome);
                window.WindowState = previousState;
                ApplySidebarVisibility();
                if (previewFailure == null) SetViewMode(previousView);
                else if (previousView == ViewMode.Source) { viewMode = previousView; ApplyViewMode(false); }
                UpdateTabFrame();
            }
        }

        private void ReadingEdge(object sender, MouseEventArgs e)
        {
            double y = e.GetPosition(root).Y;
            if (y > 5 && y < 100) return;
            root.RowDefinitions[0].Height = new GridLength(y <= 5 ? TitleBarHeight : 0);
            tabBar.Visibility = y <= 5 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyReadingStyle(PreviewRenderOptions options)
        {
            if (settings.ReadingTypeface > 0) options.ReadingFont = ReaderTypography.PresetFont(settings.ReadingTypeface);
            if (!String.IsNullOrEmpty(settings.ReadingFamily))
                options.ReadingFont = ReaderTypography.InstalledFamily(settings.ReadingFamily, ReaderTypography.Body);
            if (!options.PrintMode) options.FontSize = settings.ReadingFontSize;
            options.LineSpacing = settings.Leading / 100.0;
            options.ParagraphGap = settings.ParagraphGap;
        }

        private void RereadStyle()
        {
            settings.Save();
            foreach (var view in ReaderApp.MainWindows)
                view.RefreshReadingStyle();
        }

        private void RefreshReadingStyle()
        {
            if (parallelReader != null) parallelReader.Restyle();
            if (windowClosed || !constructed || !Host.tabs.Contains(this) || viewMode == ViewMode.Source || lastRender == null) return;
            if (Host.activeTab != this)
            {
                hiddenStyleDirty = true;
                return;
            }
            var position = hiddenStyleDirty ? lastVisiblePosition : CaptureReadingPosition();
            hiddenStyleDirty = false;
            RenderNow(true, lastMarkdownText == source.Text ? lastMarkdown : null);
            if (!locationPending) RestoreReadingPositionWhenReady(position, readingPositionMoved);
        }

        private MenuItem ReadingChoice(string label, int[] values, string[] labels, int selected, Action<int> setter)
        {
            var choice = Item(label, null, null);
            for (int i=0; i<values.Length; ++i)
            {
                int v=values[i];
                choice.Items.Add(CheckItem(labels==null ? v.ToString() : labels[i],null,v==selected,delegate {setter(v); RereadStyle();}));
            }
            return choice;
        }

        private MenuItem ReadingMenu()
        {
            var menu = Item("阅读与排版",null,null);
            menu.Items.Add(CheckItem("沉浸阅读","F11",immersive, ToggleImmersion));
            menu.Items.Add(Item("左右并排阅读…","Ctrl+Alt+D", ShowParallelReading));
            menu.Items.Add(Item("浏览文档图片…",null, delegate { ViewPicture(null); }));
            menu.Items.Add(new Separator());
            var fonts = ReadingChoice("正文字体",new[]{0,1,2,3},new[]{"默认","微软雅黑","宋体","楷体"},
                String.IsNullOrEmpty(settings.ReadingFamily) ? settings.ReadingTypeface : -1,
                v => { settings.ReadingTypeface = v; settings.ReadingFamily = ""; });
            fonts.Items.Add(new Separator());
            fonts.Items.Add(CheckItem("自定义字体与排版…", null, !String.IsNullOrEmpty(settings.ReadingFamily), ShowPersonalization));
            menu.Items.Add(fonts);
            menu.Items.Add(ReadingChoice("行距",new[]{130,150,170,190,220},new[]{"1.3","1.5","1.7","1.9","2.2"},settings.Leading,v=>settings.Leading=v));
            menu.Items.Add(ReadingChoice("段后间距",new[]{0,8,14,20,28},null,settings.ParagraphGap,v=>settings.ParagraphGap=v));
            menu.Items.Add(ReadingChoice("左右边距",new[]{12,24,40,56,80},null,settings.PageInset,v=>settings.PageInset=v));
            menu.Items.Add(Item("恢复默认排版",null,delegate {settings.ReadingTypeface=0; settings.ReadingFamily=""; settings.ReadingFontSize=15.5; settings.Leading=170; settings.ParagraphGap=14; settings.PageInset=40; RereadStyle();}));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("页面预览与导出 PDF…","Ctrl+Shift+P",ExportPdf));
            menu.Items.Add(Item("打包离线网页与附件…",null,ExportBundle));
            return menu;
        }

        internal static int SelectedPicture(List<DocumentImage> images, string path)
        {
            if (images.Count == 0) return -1;
            return path == null ? 0 : images.FindIndex(x => String.Equals(path, x.Path, StringComparison.OrdinalIgnoreCase));
        }

        private void ViewPicture(string path)
        {
            var markdown = lastMarkdown != null && lastMarkdownText == source.Text ? lastMarkdown : Markdown.MarkdownParser.Parse(source.Text);
            var images = DocumentImages.Collect(markdown,currentPath==null?null:Path.GetDirectoryName(currentPath));
            images.RemoveAll(x=>!LinkPolicy.IsImagePath(x.Path) || !x.Current());
            if (images.Count == 0) { SetStatus("这篇文档中没有可浏览的本地图片", true); return; }
            int index = SelectedPicture(images, path);
            if (index < 0) { SetStatus("所选图片已变更或不再可用，请刷新文档后重试", true); return; }
            Rect area = DesktopLayout.WorkArea(Host);
            var dialog = new Window { Owner=Host, WindowStartupLocation=WindowStartupLocation.CenterOwner, ShowInTaskbar=false,
                Width=Math.Min(1100,area.Width*.92),Height=Math.Min(800,area.Height*.9), MinWidth=420,MinHeight=300,
                Background=ReaderApp.Palette["WindowBg"],Foreground=ReaderApp.Palette["Text"], UseLayoutRounding=true };
            var layout = new DockPanel { Background=ReaderApp.Palette["WindowBg"] };
            var controls = new WrapPanel { HorizontalAlignment=HorizontalAlignment.Center, Margin=new Thickness(4,9,4,9) };
            DockPanel.SetDock(controls,Dock.Top);
            layout.Children.Add(controls);
            var image = new Image { Stretch=Stretch.Fill, HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                SnapsToDevicePixels=true };
            var scroll = new ScrollViewer { HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Background=ReaderApp.Palette["Surface2"], Content=image,Cursor=Cursors.Hand };
            var body = new Grid { ClipToBounds=true };
            body.Children.Add(scroll);
            layout.Children.Add(body);
            int lensFactor=3;
            var magnify = new CheckBox { Content="放大镜", VerticalAlignment=VerticalAlignment.Center,Foreground=dialog.Foreground,
                ToolTip="按 M 开关放大镜，移动鼠标查看指针附近的细节", Margin=new Thickness(6,0,0,0) };
            var preferDetail=new CheckBox { Content="连续加载原像素",VerticalAlignment=VerticalAlignment.Center,Foreground=dialog.Foreground,
                ToolTip="本次浏览中每次翻图都尝试加载原像素，超限保留缩略图",Margin=new Thickness(4,0,8,0)};
            var glass = new ImageBrush { ViewboxUnits=BrushMappingMode.RelativeToBoundingBox, Stretch=Stretch.Fill };
            const double diameter = 168;
            var lens = new System.Windows.Shapes.Ellipse { Width=diameter, Height=diameter,
                HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Top,
                IsHitTestVisible=false, StrokeThickness=2, Stroke=ReaderApp.Palette["Accent"], Fill=glass, Visibility=Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(lens,BitmapScalingMode.NearestNeighbor);
            body.Children.Add(lens);
            Action hideLens = delegate { lens.Visibility=Visibility.Collapsed; glass.ImageSource=null; };
            magnify.Unchecked+=delegate { hideLens(); };
            image.MouseLeave+=delegate { hideLens(); };
            dialog.Content=layout;
            double zoom=1;
            int width=1,height=1, generation=0;
            bool fit=true, decoding=false, closed=false;
            var detail = new Button { Content="加载原像素", FontSize=12.5, Height=28, Padding=new Thickness(9,0,9,0) };
            detail.SetResourceReference(StyleProperty,"GhostButton");
            detail.ToolTip="按需解码原像素，限 2,400 万像素、每边 12,000 像素，超限保留缩略图";
            Action update = delegate
            {
                hideLens();
                detail.IsEnabled=false;
                if (image.Source == null) return;
                var dpi=VisualTreeHelper.GetDpi(image);
                if (fit) zoom=Math.Min(1,Math.Min(Math.Max(1,scroll.ActualWidth-38)*dpi.DpiScaleX/width,Math.Max(1,scroll.ActualHeight-38)*dpi.DpiScaleY/height));
                image.Width=width*zoom/dpi.DpiScaleX;
                image.Height=height*zoom/dpi.DpiScaleY;
                var bitmap=(BitmapSource)image.Source;
                bool preview=bitmap.PixelWidth!=width || bitmap.PixelHeight!=height;
                detail.IsEnabled=preview && !decoding;
                detail.Content=!preview ? "已是原像素" : decoding ? "解码中…" : "加载原像素";
                RenderOptions.SetBitmapScalingMode(image,zoom>=1 && !preview ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                dialog.Title=(index+1)+" / "+images.Count+"    "+Path.GetFileName(images[index].Path)+"    "+width+" × "+height+"    "+zoom.ToString("0.#%")+
                    (preview ? "   ·   缩略解码" : "   ·   原像素");
            };
            Action requestDetail=null;
            int requestedDetail=-1;
            Action<int> load = delegate(int step)
            {
                ++generation;
                hideLens();
                if (image.IsMouseCaptured) image.ReleaseMouseCapture();
                image.Source=null;
                detail.IsEnabled=false;
                detail.Content="加载原像素";
                index=(index+step+images.Count)%images.Count;
                BitmapSource b;
                if (!images[index].Current() || !ReaderApp.Images.TryGet(images[index].Path,out b,out width,out height) ||
                    !images[index].Current())
                {
                    image.Source=null; dialog.Title="图片已变更或无法解码"; return;
                }
                image.Source=b; fit=true; update();
                scroll.ScrollToHome();
                if (preferDetail.IsChecked==true) requestDetail();
            };
            requestDetail=delegate
            {
                if (image.Source==null) return;
                if (decoding) {requestedDetail=generation;return;}
                if (!detail.IsEnabled) return;
                var entry=images[index];
                int requested=generation;
                decoding=true;
                update();
                var dispatcher=dialog.Dispatcher;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    BitmapSource original=null;
                    string message="无法解码原图，保留缩略图";
                    try { original=DetailImage.Load(entry); }
                    catch (IOException ex) { message=ex.Message; }
                    catch (Exception) { }
                    if (dispatcher.HasShutdownStarted) return;
                    dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (closed) return;
                        decoding=false;
                        if (requested!=generation)
                        {
                            update();
                            if (requestedDetail==generation) requestDetail();
                            return;
                        }
                        bool ok=original!=null && original.PixelWidth==width && original.PixelHeight==height && entry.Current();
                        if (ok) image.Source=original;
                        update();
                        if (!ok) dialog.Title=message;
                    }));
                });
            };
            detail.Click+=delegate {requestDetail();};
            preferDetail.Checked+=delegate {requestDetail();};
            preferDetail.Unchecked+=delegate {requestedDetail=-1;};
            Action<double,Point> scale = delegate(double factor,Point pointer)
            {
                if (image.Source==null) return;
                Point start=image.TranslatePoint(new Point(),scroll);
                double beforeW=image.ActualWidth,beforeH=image.ActualHeight;
                fit=false; zoom=factor==0?1:Math.Max(.000001,Math.Min(12,zoom*factor)); update();
                scroll.UpdateLayout();
                scroll.ScrollToHorizontalOffset(DetailImage.ZoomOffset(start.X,beforeW,image.ActualWidth,pointer.X,scroll.ViewportWidth));
                scroll.ScrollToVerticalOffset(DetailImage.ZoomOffset(start.Y,beforeH,image.ActualHeight,pointer.Y,scroll.ViewportHeight));
            };
            Action<double> centered = factor => scale(factor,new Point(scroll.ViewportWidth/2,scroll.ViewportHeight/2));
            controls.Children.Add(TabAction("← 上一张",delegate { load(-1); }));
            controls.Children.Add(TabAction("－",delegate {centered(.8);}));
            controls.Children.Add(TabAction("适应",delegate {fit=true;update();}));
            var actual=TabAction("1:1",delegate {centered(0);requestDetail();});
            actual.ToolTip="按 1 以原始尺寸查看，同时尝试加载原像素。超出解码上限时保留缩略图。";
            controls.Children.Add(actual);
            controls.Children.Add(TabAction("＋",delegate {centered(1.25);}));
            controls.Children.Add(detail);
            controls.Children.Add(preferDetail);
            controls.Children.Add(magnify);
            Button factorButton=null;
            factorButton=TabAction("3×",delegate
            {
                lensFactor=lensFactor==3?5:lensFactor==5?2:3;
                factorButton.Content=lensFactor+"×";
                magnify.IsChecked=true;hideLens();
            });
            factorButton.ToolTip="切换放大镜倍率，支持 2×、3×、5×";
            controls.Children.Add(factorButton);
            controls.Children.Add(TabAction("复制图片",delegate
            {
                try { if (image.Source != null) { Clipboard.SetImage((BitmapSource)image.Source); dialog.Title="图片已复制"; } }
                catch { dialog.Title="剪贴板暂不可用"; }
            }));
            controls.Children.Add(TabAction("复制原文件",delegate
            {
                if (image.Source == null || !images[index].Current()) { dialog.Title="图片已变更，请重新打开"; return; }
                try
                {
                    Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { images[index].Path });
                    dialog.Title="已复制原图文件，可粘贴到文件夹";
                }
                catch { dialog.Title="剪贴板暂不可用"; }
            }));
            controls.Children.Add(TabAction("定位原图",delegate { RevealInExplorer(images[index].Path); }));
            controls.Children.Add(TabAction("下一张 →",delegate {load(1);}));
            Point origin = new Point(); double left=0,top=0;
            image.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) {hideLens();origin=e.GetPosition(scroll);left=scroll.HorizontalOffset;top=scroll.VerticalOffset;image.CaptureMouse();};
            image.MouseLeftButtonUp+=delegate {image.ReleaseMouseCapture();};
            image.MouseMove+=delegate(object s,MouseEventArgs e)
            {
                if (image.IsMouseCaptured)
                {
                    var d=e.GetPosition(scroll)-origin;scroll.ScrollToHorizontalOffset(left-d.X);scroll.ScrollToVerticalOffset(top-d.Y);
                    return;
                }
                if (magnify.IsChecked!=true || image.Source==null || image.ActualWidth<=0 || image.ActualHeight<=0) return;
                Point p=e.GetPosition(image), cursor=e.GetPosition(body);
                double span=diameter/lensFactor;
                glass.ImageSource=image.Source;
                glass.Viewbox=new Rect((p.X-span/2)/image.ActualWidth,(p.Y-span/2)/image.ActualHeight,
                    span/image.ActualWidth,span/image.ActualHeight);
                double x=cursor.X+20+diameter>body.ActualWidth ? cursor.X-20-diameter : cursor.X+20;
                double y=Math.Max(0,Math.Min(body.ActualHeight-diameter,cursor.Y-diameter/2));
                lens.RenderTransform=new TranslateTransform(Math.Max(0,x),y);
                lens.Visibility=Visibility.Visible;
            };
            scroll.PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e)
            {
                if (Keyboard.Modifiers==ModifierKeys.Shift) load(e.Delta>0?-1:1);
                else scale(e.Delta>0?1.25:.8,e.GetPosition(scroll));
                e.Handled=true;
            };
            scroll.SizeChanged+=delegate {if (fit && image.Source!=null) update();};
            dialog.DpiChanged+=delegate {update();};
            dialog.Closed+=delegate {closed=true; hideLens(); image.Source=null;};
            dialog.PreviewKeyDown+=delegate(object s,KeyEventArgs e)
            {
                if (e.Key==Key.Escape) dialog.Close();
                else if (e.Key==Key.Left || e.Key==Key.PageUp) load(-1);
                else if (e.Key==Key.Right || e.Key==Key.PageDown) load(1);
                else if (e.Key==Key.Home || e.Key==Key.End) load((e.Key==Key.Home?0:images.Count-1)-index);
                else if (e.Key==Key.D1 || e.Key==Key.NumPad1) {centered(0);requestDetail();}
                else if (e.Key==Key.D0 || e.Key==Key.NumPad0) {fit=true;update();}
                else if (e.Key==Key.M) magnify.IsChecked=magnify.IsChecked!=true;
                else return;
                e.Handled=true;
            };
            dialog.Loaded+=delegate {load(0);};
            dialog.ShowDialog();
        }
    }
}
