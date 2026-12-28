using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;
using MarkdownDocument = CodexMarkdownReader.Markdown.MarkdownDocument;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private HtmlExporter SaveHtml(MarkdownDocument document, string target, WebBundle bundle = null, ExportTarget targetBeforeOptions = null)
        {
            string root = String.IsNullOrEmpty(currentPath) ? null : Path.GetDirectoryName(currentPath);
            var destination = targetBeforeOptions ?? new ExportTarget(target);
            var images = PublicationImages(document);
            var allowed = new Dictionary<string, DocumentImage>(StringComparer.OrdinalIgnoreCase);
            var boxes = new List<CheckBox>();
            var dialog = new Window { Owner = Host, Title = bundle == null ? "导出 HTML" : "分享离线压缩包", Width = 680, MaxWidth = DesktopLayout.WorkArea(Host).Width,
                MaxHeight = DesktopLayout.WorkArea(Host).Height * .9, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Foreground = ReaderApp.Palette["Text"], Background = ReaderApp.Palette["Surface"], FontSize = 14 };
            var panel = new StackPanel { Margin = new Thickness(22) };
            var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            dialog.Content = scroll;
            panel.Children.Add(new TextBlock { Text = "分享前检查", FontSize = 21, FontWeight = FontWeights.SemiBold });
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 12) };
            panel.Children.Add(status);
            var paths = new StackPanel();
            var previewImage = new Image { MaxHeight = 110, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            Action recount = delegate
            {
                int used = 0, occurrences = 0;
                double bytes = 0;
                for (int i = 0; i < boxes.Count; i++) if (boxes[i].IsChecked == true)
                {
                    used++;
                    occurrences += images[i].Occurrences;
                    bytes += images[i].Length;
                }
                status.Text = images.Count == 0 ? "没有需要确认的本地图片。远程图片仅保留为链接。" :
                    "已选 " + used + " / " + images.Count + " 张本地图片，共引用 " + occurrences + " 次，原图合计 " +
                    (bytes / 1048576.0).ToString("0.##") + " MiB。文档目录外的图片默认跳过。画面内容仍会保留，清理元数据后的体积可能变化。";
            };
            foreach (DocumentImage entry in images)
            {
                DocumentImage file = entry;
                var row = new DockPanel { Margin = new Thickness(0, 4, 8, 4) };
                var look = new Button { Content = "预览", Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
                look.SetResourceReference(StyleProperty, "GhostButton");
                look.Click += delegate
                {
                    BitmapSource b; int w,h;
                    var previewCache=new ImageCache {VerifyDecode=delegate { return file.Current(); }};
                    if (file.SealPicture(null) && previewCache.TryGet(file.Path, out b, out w, out h)) previewImage.Source = b;
                    else { previewImage.Source = null; status.Text = "预览不可用，文件可能已变更。"; }
                };
                DockPanel.SetDock(look, Dock.Right);
                row.Children.Add(look);
                var check = new CheckBox { IsChecked = file.Inside, Foreground = dialog.Foreground,
                    Content = new TextBlock { Text = (file.Inside ? "" : "目录外  ·  ") + file.Path + "  × " + file.Occurrences,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5, 0, 8, 0), MaxWidth = 485 } };
                check.Click += delegate { recount(); };
                boxes.Add(check);
                row.Children.Add(check);
                paths.Children.Add(row);
            }
            recount();
            if (images.Count != 0)
            {
                panel.Children.Add(new ScrollViewer { Content = paths, MaxHeight = 194, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                panel.Children.Add(previewImage);
            }
            Func<string,bool,CheckBox> option = delegate(string name, bool selected)
            {
                var box = new CheckBox { Content = name, IsChecked = selected, Foreground = dialog.Foreground, Margin = new Thickness(0, 9, 0, 2) };
                panel.Children.Add(box);
                return box;
            };
            var sidecar = option("图片另存到同目录的新文件夹，重复引用只存一份", false);
            var photos = option("压缩 JPEG 照片（有损，科研线图建议保持关闭）", false);
            if (images.Count == 0) sidecar.Visibility = photos.Visibility = Visibility.Collapsed;
            var vector = option("公式用 SVG 矢量图，无法转换时自动使用 PNG", true);
            var english = option("将网页语言标记为英语", false);
            if (bundle != null)
            {
                sidecar.Visibility = Visibility.Collapsed;
                sidecar.IsChecked = true;
                panel.Children.Add(bundle.ChooseAttachments(document,root,target));
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,18,0,0) };
            var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 82, Margin = new Thickness(0,0,12,0) };
            var ok = new Button { Content = "导出", IsDefault = true, MinWidth = 82 };
            cancel.SetResourceReference(StyleProperty, "GhostButton");
            ok.SetResourceReference(StyleProperty, "PrimaryButton");
            ok.Click += delegate { dialog.DialogResult = true; };
            buttons.Children.Add(cancel); buttons.Children.Add(ok); panel.Children.Add(buttons);
            Host.Cursor = null;
            if (dialog.ShowDialog() != true) return null;
            Host.Cursor = System.Windows.Input.Cursors.Wait;
            for (int i = 0; i < boxes.Count; i++) if (boxes[i].IsChecked == true) allowed[images[i].Path] = images[i];
            Func<string, bool, MathImage> render = MathImageRenderer.Render;
            if (vector.IsChecked == true) render = MathImageRenderer.RenderVector;
            var exporter = new HtmlExporter(root, render);
            exporter.Bibliography = CurrentBibliography;
            exporter.ApproveImage = delegate(string path)
            {
                DocumentImage image;
                return allowed.TryGetValue(path,out image) && image.IsSelectedImage();
            };
            exporter.VerifyImage = delegate(string path)
            {
                DocumentImage image;
                return allowed.TryGetValue(path,out image) && image.Current();
            };
            exporter.CompactPhotos = photos.IsChecked == true;
            exporter.English = english.IsChecked == true;
            string output = Path.GetDirectoryName(target);
            string folder = "modu-images-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            string folderPath = Path.Combine(output, folder);
            List<string> written = new List<string>();
            bool created = false;
            if (bundle != null)
            {
                bundle.Prepare();
                exporter.BundleLink = bundle.Link;
                exporter.StoreImage = bundle.Image;
            }
            else if (sidecar.IsChecked == true)
                exporter.StoreImage = delegate(string original, string data)
                {
                    if (!created)
                    {
                        if (Directory.Exists(folderPath)) throw new IOException("图片目录已存在，请重试。");
                        Directory.CreateDirectory(folderPath);
                        created = true;
                    }
                    string suffix = data.StartsWith("data:image/gif;") ? ".gif" : data.StartsWith("data:image/jpeg;") ? ".jpg" : ".png";
                    string name = "image-" + (written.Count + 1) + suffix;
                    string file = Path.Combine(folderPath, name);
                    byte[] bytes = Convert.FromBase64String(data.Substring(data.IndexOf(',') + 1));
                    using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        written.Add(file);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    return folder + "/" + name;
                };
            string title = DocumentTitle(document);
            Host.Cursor = null;
            try
            {
                using (var worker = new PublicationWorker())
                {
                    return worker.Run(Host, bundle==null?"正在导出 HTML":"正在打包", delegate(ExportProgress progress)
                    {
                        progress.Target = destination;
                        exporter.Progress = progress;
                        try
                        {
                            foreach (var selected in allowed.Values)
                            {
                                progress.Check();
                                if (LinkPolicy.IsImagePath(selected.Path))
                                    selected.SealPicture(n=>progress.Report(0,"正在核对所选图片"));
                            }
                            if (bundle!=null) bundle.SealSelected(progress);
                            string html = exporter.Export(document, title, output);
                            progress.Check();
                            if (bundle != null) bundle.SaveWithProgress(target,html,progress);
                            else
                            {
                                var contents=new UTF8Encoding(false).GetBytes(html);
                                exporter.WrittenHash=TextFileCodec.Hash(contents);
                                TextFileCodec.WriteAtomic(target,contents,false,progress);
                            }
                            if (created) exporter.ResourceDirectory = folder;
                            return exporter;
                        }
                        finally { exporter.Progress = null; }
                    });
                }
            }
            catch
            {
                foreach (string file in written) try { File.Delete(file); } catch { }
                if (created) try { Directory.Delete(folderPath, false); } catch { }
                throw;
            }
        }
    }
}
