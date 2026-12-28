using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal MenuItem ParallelMenuForTest()
        {
            foreach (object child in ReadingMenu().Items)
            {
                var item = child as MenuItem;
                if (item != null && item.InputGestureText == "Ctrl+Alt+D") return item;
            }
            return null;
        }
    }
}

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void ParallelLayout(MainWindow.ParallelReader reader)
        {
            var panel = (FrameworkElement)reader.Content;
            var size = new Size(960, 560);
            var watch = Stopwatch.StartNew();
            do
            {
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                panel.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                panel.UpdateLayout();
                if (watch.ElapsedMilliseconds > 6500) throw new TimeoutException("等待读取并排快照超时");
                if (reader.First.Busy || reader.Second.Busy) System.Threading.Thread.Sleep(2);
            }
            while (reader.First.Busy || reader.Second.Busy);
        }

        private static string ParallelText(MainWindow.ParallelPane pane)
        {
            var doc = pane.Viewer.Document;
            return new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        }

        private static void Parallel310(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "parallel")).FullName;
            DetailImage310(folder);
            string sample = String.Concat(Enumerable.Range(0, 40).Select(i => "第 " + i + " 段记录。\r\n\r\n"));
            string a = WriteText(folder, "文稿甲.md", "# 第一篇\r\n\r\n" + sample + "## 实验\r\n\r\n" + sample);
            string b = WriteText(folder, "文稿乙.md", "# 第二篇\r\n\r\n" + sample + sample + sample + "$x^2$\r\n\r\n- [ ] 核对");
            string disk = WriteText(folder, "对照.txt", "# 对照\r\n\r\n磁盘版本");
            var previous = ReaderApp.Settings;
            MainWindow host = null;
            try
            {
                var settings = new AppSettings { View = ViewMode.Split, ReopenTabs = false };
                ReaderApp.InitializeForTests(settings);
                ThemedDialog.TestResponder = AuditResponder;
                host = new MainWindow(a,null,true);
                host.SourceBoxForTest.AppendText("甲的未保存内容");
                host.OpenStartupTab(b);
                var active = host.ActiveTabForTest;
                active.SourceBoxForTest.AppendText("\r\n\r\n乙的未保存内容");
                string history = String.Join("|",settings.RecentFiles);
                var menu = active.ParallelMenuForTest();
                Check("阅读菜单提供并排阅读入口及快捷键", menu != null && menu.IsEnabled && menu.Header.ToString().Contains("并排阅读"));
                var reader = new MainWindow.ParallelReader(host);
                ParallelLayout(reader);
                var left = reader.First;
                var right = reader.Second;
                Check("活动标签和另一份未保存文稿各自在新预览中渲染", ParallelText(left).Contains("乙的未保存内容") &&
                    ParallelText(right).Contains("甲的未保存内容") && left.Viewer.Document != active.PreviewDocumentForTest &&
                    right.Viewer.Document != host.PreviewDocumentForTest && left.Rendered.Formulas.Count == 1 &&
                    left.Notice.Text.Contains("未保存") && left.CanScroll && right.CanScroll);
                Check("默认独立滚动且不改变任务状态", reader.Sync.IsChecked != true &&
                    FindLogical<Button>(left.Viewer.Document) == null && active.SourceBoxForTest.Text.Contains("- [ ] 核对"));
                left.Scroller.ScrollToVerticalOffset(.42 * left.Scroller.ScrollableHeight);
                ParallelLayout(reader);
                Check("仅滚动左侧时右侧停在篇首", Math.Abs(left.Ratio - .42) < .01 && right.Ratio == 0);
                reader.Sync.IsChecked = true;
                ParallelLayout(reader);
                Check("启用同步后对齐不同文长的段落进度", Math.Abs(left.Ratio - right.Ratio) < .01 && left.Ratio > .4);
                right.Scroller.ScrollToVerticalOffset(.74 * right.Scroller.ScrollableHeight);
                ParallelLayout(reader);
                Check("右侧滚动可反向驱动左侧，比例稳定", Math.Abs(left.Ratio - .74) < .01 && Math.Abs(right.Ratio - .74) < .01);
                right.ZoomBy(30);
                ParallelLayout(reader);
                Check("同步期间调整缩放，双方比例保持一致", Math.Abs(left.Ratio - right.Ratio) < .01 &&
                    Math.Abs(right.Ratio - .74) < .02);
                right.ZoomBy(0);
                ParallelLayout(reader);
                reader.Sync.IsChecked = false;
                right.ZoomBy(30);
                ParallelLayout(reader);
                var chapter = right.Rendered.Headings[1].Value;
                right.Jump(chapter);
                ParallelLayout(reader);
                Check("单侧缩放及标题定位不改变另一侧和主窗口缩放", right.Viewer.Zoom == 130 &&
                    Math.Abs(PreviewScrolling.ViewTop(chapter) - 20.8) < 8 && left.Viewer.Zoom == 100 &&
                    Math.Abs(left.Ratio - .74) < .01 && settings.Zoom == 100);
                reader.Swap();
                ParallelLayout(reader);
                Check("交换左右保留视图、章节位置和缩放", reader.First == right && reader.Second == left &&
                    Grid.GetColumn(right.Panel) == 0 && right.Viewer.Zoom == 130 && Math.Abs(PreviewScrolling.ViewTop(chapter) - 20.8) < 8);
                active.SourceBoxForTest.AppendText("新输入");
                left.CheckSource();
                Check("未刷新时保留快照并提示文稿更新", !ParallelText(left).Contains("新输入") && left.Notice.Text.Contains("F5"));
                left.Refresh();
                ParallelLayout(reader);
                Check("主动刷新可见最新正文，保留进度及编辑撤销栈", ParallelText(left).Contains("新输入") &&
                    Math.Abs(left.Ratio - .74) < .02 && active.SourceBoxForTest.Undo() && !active.SourceBoxForTest.Text.Contains("新输入"));
                right.ReadFile(a, false);
                ParallelLayout(reader);
                Check("磁盘版本与未保存标签快照明确分开", right.Notice.Text.Contains("磁盘") &&
                    !ParallelText(right).Contains("甲的未保存内容") && host.SourceBoxForTest.Text.Contains("甲的未保存内容"));
                right.ReadFile(disk, false);
                ParallelLayout(reader);
                File.WriteAllText(disk, "已重新读取");
                right.Refresh();
                ParallelLayout(reader);
                Check("从磁盘刷新不新建标签、写入最近记录或切换主窗口视图", ParallelText(right).Contains("已重新读取") &&
                    settings.View == ViewMode.Split && host.ActiveTabForTest == active && host.TabCountForTest == 2 &&
                    String.Join("|", settings.RecentFiles) == history && host.IsDirtyForTest && active.IsDirtyForTest);
                using (File.Open(disk, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    right.Refresh();
                    ParallelLayout(reader);
                    Check("并发写入时拒绝刷新并保留原先成功读取的内容", ParallelText(right).Contains("已重新读取") && right.Notice.Text.Contains("保留原快照"));
                }
                right.ReadFile(@"\\offline\share\文稿.md", false);
                ParallelLayout(reader);
                Check("并排窗口拒绝网络路径且保留原快照", right.Notice.Text.Contains("本地") && ParallelText(right).Contains("已重新读取"));
                active.OpenNewForTest();
                var blank = host.ActiveTabForTest;
                blank.SourceBoxForTest.Text = "# 未命名\r\n\r\n仅存在于编辑器";
                right.ReadFile(a, false);
                right.ReadTab(blank, false);
                ParallelLayout(reader);
                Check("快速切换不接受过期读取，未命名标签可用", ParallelText(right).Contains("仅存在于编辑器") && right.Notice.Text.Contains("未保存"));
                blank.CloseTabForTest();
                right.Refresh();
                ParallelLayout(reader);
                Check("原标签关闭后不会以其他文档替代其快照", right.Notice.Text.Contains("保留原快照") && ParallelText(right).Contains("仅存在于编辑器"));
                Check("并排阅读不写入原文档也不清除撤销记录", !File.ReadAllText(a).Contains("未保存") &&
                    !File.ReadAllText(b).Contains("未保存") && host.SourceBoxForTest.CanUndo && active.SourceBoxForTest.CanUndo);
                left.ReadFile(disk, false);
                host.Close();
                host = null;
                ParallelLayout(reader);
                Check("关闭主窗口时取消并排窗口的待处理读取", !left.Busy && ParallelText(left).Contains("乙的未保存内容"));
            }
            finally
            {
                ThemedDialog.TestResponder = AuditResponder;
                CloseQuietly(host);
                ThemedDialog.TestResponder = null;
                ReaderApp.InitializeForTests(previous);
            }
        }

        private static void DetailImage310(string folder)
        {
            string path = Path.Combine(folder,"fine.png");
            WritePng(path, 3000, 60);
            var info = new FileInfo(path);
            var entry = new DocumentImage { Path = path, Length = info.Length, Written = info.LastWriteTimeUtc };
            var images = new System.Collections.Generic.List<DocumentImage> { entry, new DocumentImage { Path = "other.png" } };
            Check("从菜单浏览默认第一张，指定图片失效时拒绝误开其他图片", MainWindow.SelectedPicture(images,null) == 0 &&
                MainWindow.SelectedPicture(images,"OTHER.PNG") == 1 && MainWindow.SelectedPicture(images,"missing.png") < 0);
            var cache = new ImageCache();
            System.Windows.Media.Imaging.BitmapSource thumbnail;
            int width, height;
            bool ok = cache.TryGet(path, out thumbnail, out width, out height);
            long cached = cache.CachedBytes;
            var original = DetailImage.Load(entry);
            bool released;
            using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) released = file.Length == info.Length;
            Check("原像素解码不污染缩略缓存，释放文件句柄", ok && thumbnail.PixelWidth < width && original.PixelWidth == width &&
                original.PixelHeight == height && width == 3000 && original.IsFrozen && cached == cache.CachedBytes && released);
            Check("原像素单边、总像素及高位深内存限制", DetailImage.WithinBudget(6000,4000,32) &&
                !DetailImage.WithinBudget(6000,4000,64) && !DetailImage.WithinBudget(6001,4000,32) &&
                !DetailImage.WithinBudget(12001,1,8) && !DetailImage.WithinBudget(-2,2,8));
            bool changed = false, oversize = false;
            File.AppendAllText(path, "modified");
            try { DetailImage.Load(entry); }
            catch (IOException) { changed = true; }
            WritePng(path,12001,4);
            info.Refresh();
            try { DetailImage.Load(new DocumentImage { Path = path, Length = info.Length, Written = info.LastWriteTimeUtc }); }
            catch (IOException ex) { oversize = ex.Message.Contains("上限"); }
            Check("图片内容变化或超过单边上限时不加载原像素", changed && oversize);
            Check("鼠标缩放保留像素位置，兼容居中和边缘钳制",
                Math.Abs(DetailImage.ZoomOffset(-150, 1000, 1250, 250, 520) - 250) < .01 &&
                Math.Abs(DetailImage.ZoomOffset(100, 400, 800, 300, 600) - 100) < .01 &&
                DetailImage.ZoomOffset(100, 400, 800, 540, 600) == 200 &&
                DetailImage.ZoomOffset(0, 400, 300, 240, 450) == 0);
        }
    }
}
