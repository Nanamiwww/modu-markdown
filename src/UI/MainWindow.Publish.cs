using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    internal sealed class WebBundle
    {
        private readonly Dictionary<DocumentImage,CheckBox> choices=new Dictionary<DocumentImage,CheckBox>();
        private readonly Dictionary<string,DocumentImage> selected=new Dictionary<string,DocumentImage>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<KeyValuePair<string,byte[]>> images=new List<KeyValuePair<string,byte[]>>();
        private const long AttachmentLimit=512L*1024*1024;
        private long bytes,attachmentBytes;
        internal int Count {get{return selected.Count;}}
        internal int Omitted {get{return choices.Count-Count;}}
        internal FrameworkElement ChooseAttachments(MarkdownDocument document,string root,string output)
        {
            var list=new StackPanel {Margin=new Thickness(0,14,0,0)};
            list.Children.Add(new TextBlock{Text="其他附件须手动勾选。勾选后会原样复制，可能含元数据或私人内容。未选文件及文件夹链接保留文字。",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,4)});
            var rows = new StackPanel();
            var summary=new TextBlock {TextWrapping=TextWrapping.Wrap};
            Action update=delegate
            {
                long total=0;
                int count=0;
                foreach (var pair in choices)
                    if (pair.Value.IsChecked==true) { total+=pair.Key.Length; count++; }
                summary.Text="已选 "+count+" 个原始附件，合计 "+(total/1048576.0).ToString("0.##")+" MiB / 512 MiB。处理后的插图另计，最多 192 MiB。"+
                    (total>AttachmentLimit?"请减少所选附件。":"");
            };
            list.Children.Add(summary);
            foreach(var file in DocumentImages.Collect(document,root,true))
            {
                if (String.Equals(output,file.Path,StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择不同的压缩包名称，避免覆盖引用的附件。");
                var option=new CheckBox {Foreground=ReaderApp.Palette["Text"],Margin=new Thickness(0,5,0,5),
                    Content=new TextBlock{Text=file.Path+"  ·  "+(file.Length/1024.0).ToString("0.#")+" KiB",TextWrapping=TextWrapping.Wrap,MaxWidth=530}};
                option.Click+=delegate { update(); };
                choices.Add(file,option);rows.Children.Add(option);
            }
            update();
            if (choices.Count!=0) list.Children.Add(new ScrollViewer{Content=rows,MaxHeight=145,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            return list;
        }
        internal void Prepare()
        {
            foreach (var pair in choices) if(pair.Value.IsChecked==true) SelectFile(pair.Key);
        }
        internal void Include(DocumentImage file) { SelectFile(file); file.SealAttachment(); }
        internal void SealSelected(ExportProgress progress)
        {
            foreach (var file in selected.Values)
                file.SealChecked(delegate(long n) { progress.Report(0,"核对附件 "+(n/1048576)+" / "+((file.Length+1048575)/1048576)+" MiB"); });
        }
        private void SelectFile(DocumentImage file)
        {
            if (!file.Current()) throw new IOException("附件在确认后发生变化，请重新检查。");
            if (selected.ContainsKey(file.Path)) return;
            if (file.Length>AttachmentLimit-attachmentBytes) throw new IOException("原始附件合计不能超过 512 MiB，请减少勾选的附件。");
            attachmentBytes+=file.Length;
            selected[file.Path]=file;
            string suffix=Path.GetExtension(file.Path);
            if (!System.Text.RegularExpressions.Regex.IsMatch(suffix,@"^\.[a-zA-Z0-9]{1,12}$")) suffix=".dat";
            names[file.Path]="attachments/file-"+selected.Count+suffix;
        }
        internal string Link(LinkTarget target)
        {
            string name;
            return target.Kind!=LinkKind.LocalDirectory && names.TryGetValue(target.Path,out name)?name:null;
        }
        internal string Image(string original,string data)
        {
            string suffix=data.StartsWith("data:image/gif;")?".gif":data.StartsWith("data:image/jpeg;")?".jpg":".png";
            string name="images/figure-"+(images.Count+1)+suffix;
            byte[] cleaned=Convert.FromBase64String(data.Substring(data.IndexOf(',')+1));
            bytes+=cleaned.Length;
            if (bytes>192L*1024*1024) throw new IOException("处理后的图片总量超过 192 MiB，请减少勾选的图片。");
            images.Add(new KeyValuePair<string,byte[]>(name,cleaned));
            return name;
        }
        private static void Entry(ZipArchive archive,string path,Stream input,ExportProgress progress,ref long processed,long total)
        {
            var buffer=new byte[81920];
            using (var output=archive.CreateEntry(path).Open())
            {
                int read;
                while ((read=input.Read(buffer,0,buffer.Length))>0)
                {
                    progress.Report(.73+.26*processed/total,"正在打包文件");
                    output.Write(buffer,0,read);
                    processed+=read;
                }
            }
        }

        internal void Save(string path,string html) { SaveWithProgress(path,html,new ExportProgress()); }

        internal void SaveWithProgress(string path,string html,ExportProgress progress)
        {
            progress.Report(.73,"正在生成离线分享包");
            string temp=TextFileCodec.TemporaryBeside(path);
            byte[] index=new UTF8Encoding(false).GetBytes(html);
            long processed=0,total=Math.Max(1,bytes+attachmentBytes+index.Length);
            bool created=false;
            try
            {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    using (var archive=new ZipArchive(file,ZipArchiveMode.Create,true))
                    {
                        using(var input=new MemoryStream(index,false)) Entry(archive,"index.html",input,progress,ref processed,total);
                        foreach(var im in images)
                            using(var input=new MemoryStream(im.Value,false)) Entry(archive,im.Key,input,progress,ref processed,total);
                        foreach(var pair in selected)
                        {
                            progress.Check();
                            long before=processed;
                            using (var output=archive.CreateEntry(names[pair.Key]).Open())
                                pair.Value.CopyVerified(output,delegate(long n)
                                {
                                    progress.Report(.73+.26*(before+n)/total,"正在打包并复核附件");
                                });
                            processed+=pair.Value.Length;
                        }
                    }
                    file.Flush(true);
                }
                progress.Publish(temp,path);
            }
            finally { try { if(created && File.Exists(temp)) File.Delete(temp); } catch { } }
        }
    }

    public sealed partial class MainWindow
    {
        private List<DocumentImage> PublicationImages(MarkdownDocument doc)
        {
            var images=DocumentImages.Collect(doc,currentPath==null?null:Path.GetDirectoryName(currentPath));
            images.RemoveAll(x=>!LinkPolicy.IsImagePath(x.Path));
            return images;
        }

        internal static Func<string,bool> ApprovePictures(List<DocumentImage> images,bool includeOutside)
        {
            var snapshots=new Dictionary<string,DocumentImage>(StringComparer.OrdinalIgnoreCase);
            foreach (var image in images)
                if ((image.Inside || includeOutside) && image.SealPicture(null)) snapshots[image.Path]=image;
            return delegate(string path)
            {
                DocumentImage file;
                return snapshots.TryGetValue(path,out file) && file.Current();
            };
        }

        private ExportTarget PublicationPath(Window owner,string label,string extension)
        {
            string folder=currentPath==null?null:Path.GetDirectoryName(currentPath);
            var doc=lastMarkdown!=null && lastMarkdownText==source.Text?lastMarkdown:MarkdownParser.Parse(source.Text);
            var dialog=new SaveFileDialog{ Title=label, Filter=label+" (*."+extension+")|*."+extension,
                DefaultExt="."+extension,FileName=Path.GetFileNameWithoutExtension(currentPath??SuggestFileName())+"."+extension };
            if(LinkPolicy.IsOrdinaryPath(currentPath)) dialog.InitialDirectory=Path.GetDirectoryName(currentPath);
            else if(LinkPolicy.IsOrdinaryPath(settings.LastDirectory)) dialog.InitialDirectory=settings.LastDirectory;
            if(dialog.ShowDialog(owner)!=true) return null;
            string name=dialog.FileName;
            if(!String.Equals(Path.GetExtension(name),"."+extension,StringComparison.OrdinalIgnoreCase)) throw new IOException("请使用 ."+extension+" 扩展名。");
            if (name.IndexOf(':',Path.GetPathRoot(name).Length)>=0)
                throw new IOException("请选择普通文件路径。");
            foreach (var window in ReaderApp.MainWindows)
                foreach (var page in window.Host.tabs)
                    if (String.Equals(name,page.currentPath,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请另选文件名，避免覆盖已打开的文档。");
            var destination=new ExportTarget(name,null,delegate(Func<ExportProgress,string> hash)
            {
                using (var worker=new PublicationWorker())
                    return worker.Run(owner,"核对目标文件",hash);
            });
            if (DocumentImages.References(doc,folder,name))
                throw new IOException("请另选文件名，避免覆盖本文引用的文件。");
            return destination;
        }
        private void ExportBundle()
        {
            reviewModalDepth++;
            try
            {
                var destination=PublicationPath(Host,"离线分享包","zip");
                if(destination==null)return;
                string target=destination.Destination;
                var bundle=new WebBundle();
                var exporter=SaveHtml(MarkdownParser.Parse(source.Text),target,bundle,destination);
                if(exporter==null)return;
                string summary="解压后打开 index.html。已打包 "+exporter.SavedResources+" 张图片、"+bundle.Count+" 个原始附件，跳过 "+bundle.Omitted+" 个可选附件。"+
                    exporter.FormulaSummary;
                int skipped=exporter.MissingImageCount+exporter.RemoteImageCount;
                if (skipped>0) summary+=" 另有 "+skipped+" 张图片未随包发送。";
                if (exporter.MissingCitationCount>0) summary+=" 未找到的引用键 "+exporter.MissingCitationCount+" 个。";
                ShowInfoBar(skipped+exporter.MissingCitationCount+exporter.FormulaFallbackCount>0?DialogIcon.Warning:DialogIcon.Info,summary,
                    new InfoAction("显示文件",delegate{RevealInExplorer(target);}));
            }
            catch(OperationCanceledException){ ShowInfoBar(DialogIcon.Info,"已取消打包，原文件保留。"); }
            catch(Exception ex){ThemedDialog.Inform(Host,"打包失败",ex.Message,DialogIcon.Warning);}
            finally { reviewModalDepth--; Host.Cursor=null; ResumeExternalCheck(); }
        }

        internal PaperLayout CreatePaper(MarkdownDocument document,Size size,double margin,string header,string footer,bool number)
        {
            return PaperFactory(document,size,margin,header,footer,number)();
        }

        internal Func<PaperLayout> PaperFactory(MarkdownDocument document,Size size,double margin,string header,string footer,bool number,Func<string,bool> approved=null)
        {
            var options=new PreviewRenderOptions { Palette=Palette.Create(false),PrintMode=true,FontSize=14,ApprovePrintImage=approved,
                PrintWidth=size.Width-margin*2-4,PrintHeight=size.Height-2*Math.Max(56,margin)-24,Images=new ImageCache {VerifyDecode=approved},
                BaseDirectory=currentPath==null?null:Path.GetDirectoryName(currentPath),Bibliography=CurrentBibliography };
            ApplyReadingStyle(options);
            return delegate
            {
                var print=new FlowDocumentRenderer(options).Render(document);
                return new PaperLayout(print,size,margin,header,footer,number);
            };
        }

        internal Func<PaperLayout> PdfFactory(MarkdownDocument document,Size size,double margin,string header,string footer,
            bool numbers,List<DocumentImage> images,bool outside,bool privacy)
        {
            Func<string,bool> verify=null;
            var make=PaperFactory(document,size,margin,privacy?"":header,privacy?"":footer,numbers,path=>verify(path));
            return delegate
            {
                verify=ApprovePictures(images,outside && !privacy);
                var layout=make();
                if (privacy) layout.Headings.Clear();
                return layout;
            };
        }

        private void ExportPdf()
        {
            reviewModalDepth++;
            try { using (var worker=new PublicationWorker()) PreviewAndSavePdf(worker); }
            catch (Exception ex) { ThemedDialog.Inform(Host,"无法预览 PDF",ex.Message,DialogIcon.Warning); }
            finally { reviewModalDepth--; ResumeExternalCheck(); }
        }

        private void PreviewAndSavePdf(PublicationWorker worker)
        {
            var markdown=MarkdownParser.Parse(source.Text);
            var dialog=new Window {Owner=Host,Title="页面预览与导出 PDF",ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(1080,DesktopLayout.WorkArea(Host).Width*.95),Height=Math.Min(850,DesktopLayout.WorkArea(Host).Height*.95),
                MinHeight=430,MinWidth=640,Foreground=ReaderApp.Palette["Text"],Background=ReaderApp.Palette["Surface"]};
            var panel=new DockPanel();
            var side=new StackPanel {Margin=new Thickness(19,20,19,20), Width=240};
            var options=new ScrollViewer {Content=side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            DockPanel.SetDock(options,Dock.Right);panel.Children.Add(options);
            var previewPage=new Image{Stretch=Stretch.Uniform};
            panel.Children.Add(new Border{Child=previewPage,Padding=new Thickness(20),Background=ReaderApp.Palette["Surface2"]});
            var caption=new TextBlock {FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8),Text="导出 PDF"};
            side.Children.Add(caption);
            Action<string> label=s=>side.Children.Add(new TextBlock{Text=s,Margin=new Thickness(0,12,0,5)});
            label("纸张");
            var paper=new ComboBox {ItemsSource=new[]{"A4","A5","Letter"},SelectedIndex=0,Height=28,Foreground=SystemColors.ControlTextBrush};
            side.Children.Add(paper);
            var landscape=new CheckBox{Content="横向",Margin=new Thickness(0,10,0,0),Foreground=dialog.Foreground};
            side.Children.Add(landscape);
            label("页边距");
            var margins=new ComboBox{ItemsSource=new[]{"窄 · 12 mm","标准 · 18 mm","宽 · 24 mm"},SelectedIndex=1,Height=28,Foreground=SystemColors.ControlTextBrush};
            side.Children.Add(margins);
            label("页眉");
            var header=new TextBox{Text=markdown.FirstHeadingText()??"",Padding=new Thickness(6),MaxLength=150,MaxLines=1};
            side.Children.Add(header);
            label("页脚");
            var footer=new TextBox{Padding=new Thickness(6),MaxLength=150,MaxLines=1};
            side.Children.Add(footer);
            foreach (var field in new[]{header,footer})
            {
                field.Background=ReaderApp.Palette["Surface2"];field.Foreground=dialog.Foreground;
                field.BorderBrush=ReaderApp.Palette["Border"];field.CaretBrush=ReaderApp.Palette["Accent"];
            }
            var numbers=new CheckBox{Content="显示页码和总页数",IsChecked=true,Margin=new Thickness(0,12,0,10),Foreground=dialog.Foreground};
            side.Children.Add(numbers);
            var images=PublicationImages(markdown);
            var outside=images.FindAll(x=>!x.Inside);
            var external=new CheckBox {Foreground=dialog.Foreground,
                Content=new TextBlock { Text="包括文档目录外的 "+outside.Count+" 张图片", TextWrapping=TextWrapping.Wrap }};
            if (outside.Count>0)
            {
                side.Children.Add(external);
                side.Children.Add(new ScrollViewer {MaxHeight=84,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    Content=new TextBlock {Text=String.Join(Environment.NewLine,outside.ConvertAll(x=>x.Path)),TextWrapping=TextWrapping.Wrap}});
            }
            var privacy=new CheckBox {Margin=new Thickness(0,12,0,0),Foreground=dialog.Foreground,Content="隐私模式"};
            side.Children.Add(privacy);
            side.Children.Add(new TextBlock {Text="省略页眉、页脚、标题书签和目录外图片。正文与目录内图片仍会保留。",TextWrapping=TextWrapping.Wrap,
                Foreground=ReaderApp.Palette["Muted"],Margin=new Thickness(0,5,0,0)});
            int index=0;
            PaperLayout layout=null;
            var status=new TextBlock {Margin=new Thickness(0,12,0,8),TextWrapping=TextWrapping.Wrap};
            var pager=new StackPanel{Orientation=Orientation.Horizontal};
            var count=new TextBlock{VerticalAlignment=VerticalAlignment.Center,MinWidth=75,TextAlignment=TextAlignment.Center};
            var save=new Button{Content="保存 PDF…",Margin=new Thickness(0,12,0,0),IsEnabled=false,Height=36};
            save.SetResourceReference(StyleProperty,"PrimaryButton");
            int revision=0;
            Action show=delegate
            {
                if(layout==null) return;
                var current=layout;
                int ticket=System.Threading.Interlocked.Increment(ref revision);
                index=Math.Min(current.Count-1,Math.Max(0,index));
                int requested=index;
                count.Text=(index+1)+" / "+current.Count;
                save.IsEnabled=false;
                previewPage.Source=null;
                status.Text="正在生成第 "+(index+1)+" 页预览…";
                worker.Post(delegate
                {
                    return ticket==System.Threading.Volatile.Read(ref revision)?current.Raster(requested,1.35):null;
                }, delegate(System.Windows.Media.Imaging.BitmapSource bitmap, Exception ex)
                {
                    if (ticket!=revision) return;
                    if (ex!=null) { status.Text="预览失败，"+ex.Message; return; }
                    previewPage.Source=bitmap;
                    save.IsEnabled=true;
                    status.Text=(current.MissingReferences>0?"有 "+current.MissingReferences+" 个引用键缺失。":"")+
                        (current.OmittedImages>0?current.OmittedImages+" 处图片未包含。":"")+(current.Unrendered>0?current.Unrendered+" 个公式未排版。":"")+(current.Oversize>0?current.Oversize+" 个公式将大幅缩小。":"")+
                        current.Headings.Count+" 个标题书签。请检查图片、页眉和页脚中是否有私人信息。";
                });
            };
            Action invalidate=delegate
            {
                System.Threading.Interlocked.Increment(ref revision);
                layout=null;save.IsEnabled=false;previewPage.Source=null;count.Text="";
                status.Text="设置已更改，请更新预览。";
            };
            Action refresh=delegate
            {
                invalidate();
                int ticket=revision;
                status.Text="正在排版…";
                try
                {
                    double k=96/25.4;
                    var size=paper.SelectedIndex==2?new Size(816,1056):paper.SelectedIndex==1?new Size(148*k,210*k):new Size(210*k,297*k);
                    if (landscape.IsChecked==true) size=new Size(size.Height,size.Width);
                    var build=PdfFactory(markdown,size,(12+margins.SelectedIndex*6)*k,header.Text,footer.Text,numbers.IsChecked==true,images,external.IsChecked==true,privacy.IsChecked==true);
                    worker.Post(delegate { return ticket==System.Threading.Volatile.Read(ref revision)?build():null; },delegate(PaperLayout value,Exception error)
                    {
                        if(ticket!=revision) return;
                        if(error!=null) { status.Text="无法分页，"+error.Message; return; }
                        layout=value;
                        show();
                    });
                }
                catch(Exception ex) {status.Text="无法分页，"+ex.Message;}
            };
            side.Children.Add(TabAction("更新预览",refresh));
            pager.Margin=new Thickness(0,12,0,0);
            pager.Children.Add(TabAction("上一页",delegate{if(layout!=null){index--;show();}}));
            pager.Children.Add(count);
            pager.Children.Add(TabAction("下一页",delegate{if(layout!=null){index++;show();}}));
            side.Children.Add(pager);side.Children.Add(status);side.Children.Add(save);
            header.TextChanged+=delegate{invalidate();};footer.TextChanged+=delegate{invalidate();};
            privacy.Checked+=delegate { header.IsEnabled=footer.IsEnabled=external.IsEnabled=false; header.Opacity=footer.Opacity=.45;refresh(); };
            privacy.Unchecked+=delegate { header.IsEnabled=footer.IsEnabled=external.IsEnabled=true; header.Opacity=footer.Opacity=1;refresh(); };
            external.Click+=delegate{refresh();};
            landscape.Click+=delegate{refresh();};numbers.Click+=delegate{refresh();};
            paper.SelectionChanged+=delegate{refresh();};margins.SelectionChanged+=delegate{refresh();};
            save.Click+=delegate
            {
                if(layout==null)return;
                try
                {
                    var destination=PublicationPath(dialog,"保存 PDF","pdf");
                    if(destination==null)return;
                    string target=destination.Destination;
                    dialog.Cursor=Cursors.Wait;
                    int raster=worker.Run(dialog,"正在导出 PDF",delegate(ExportProgress p)
                    {
                        p.Target=destination;
                        return PortablePdf.SaveWithProgress(target,layout,p);
                    });
                    dialog.Close();
                    ShowInfoBar(layout.MissingReferences>0?DialogIcon.Warning:DialogIcon.Info,"已保存 "+layout.Count+" 页 PDF，含 "+layout.Headings.Count+" 个书签。"+(layout.MissingReferences>0?layout.MissingReferences+" 个引用键缺失。":"")+(raster>0?raster+" 页使用高清位图。":""),
                        new InfoAction("显示文件",delegate{RevealInExplorer(target);}));
                }
                catch(OperationCanceledException) {status.Text="已取消导出，原文件保留。";}
                catch(Exception ex) {status.Text="导出失败："+ex.Message;}
                finally{dialog.Cursor=null;}
            };
            dialog.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape)dialog.Close();};
            dialog.Closed+=delegate { System.Threading.Interlocked.Increment(ref revision); };
            dialog.Content=panel;dialog.Loaded+=delegate {refresh();};dialog.ShowDialog();
        }
    }
}
