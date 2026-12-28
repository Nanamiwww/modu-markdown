using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Rc2Core(string temp)
        {
            string folder = Directory.CreateDirectory(Path.Combine(temp, "check-core")).FullName;
            string file = WriteText(folder, "练习.md", "# 练习\n\n- 第一项\n");
            Check("普通磁盘路径与文件 URI 均可读", LinkPolicy.IsOrdinaryPath(file) &&
                LinkPolicy.IsOrdinaryPath(file.Replace('\\','/')) &&
                LinkPolicy.Resolve(LinkPolicy.CreateLocalFileUri(file).AbsoluteUri, folder).Kind == LinkKind.MarkdownFile);
            Check("磁盘映像、安装文件和控制台定义不作为普通附件",
                LinkPolicy.ClassifyFile("test.img")==FileSafety.Blocked &&
                LinkPolicy.ClassifyFile("test.appinstaller")==FileSafety.Blocked &&
                LinkPolicy.ClassifyFile("test.psc1")==FileSafety.Blocked &&
                LinkPolicy.ClassifyFile("test.msu")==FileSafety.Blocked);
            string plain = "份 12345 simple note";
            DecodedText decoded = TextFileCodec.Decode(Encoding.Unicode.GetBytes(plain),0);
            Check("无 BOM 的 UTF-16LE 首个汉字字节不是编码标志", decoded.Format.CodePage==1200 && !decoded.Format.LossyDecode && decoded.Text==plain);
            var doc = MarkdownParser.Parse("# Heading   ### \n\n## C#\n\n## ###\n\n### 有效 ##x\n");
            Check("标题尾部去掉独立井号，保留 C# 与非结尾标记",doc.Headings.Count==4 &&
                doc.Headings[0].Text=="Heading" && doc.Headings[1].Text=="C#" && doc.Headings[3].Text=="有效 ##x");
            var links = MarkdownParser.Parse("Test https://example.com/a(b))，下一句 http://example.org/x?! 结束。");
            string html = new HtmlExporter(null,null).Export(links,"URLs");
            Check("快捷网址保留配对括号，忽略多余句末标点",html.Contains("href=\"https://example.com/a(b)\"") &&
                   html.Contains("href=\"http://example.org/x\"") && html.Contains("下一句"));
            int visits=0;
            bool ordinary=LinkPolicy.CheckLocalPath(@"C:\Articles\Figures\Sample.png", delegate { return true; },
                delegate (string name) { visits++; return visits==1?FileAttributes.Directory|FileAttributes.ReparsePoint:FileAttributes.Normal; });
            Check("自动读取遇到目录重解析点即停止，不读取子项", !ordinary && visits==1);
            visits=0;
            ordinary=LinkPolicy.CheckLocalPath(@"Z:\Articles\readme.md", delegate { return false; },
                delegate { visits++; return FileAttributes.Normal; });
            Check("不支持的卷在首次文件属性查询前停止",!ordinary && visits==0);
            bool bounded=false;
            try { TextFileCodec.CheckedDocumentLength((long)TextFileCodec.MaxDocumentBytes+1); }
            catch (IOException) { bounded=true; }
            Check("文件大小在内存分配之前检查，接受恰好 32 MiB",bounded &&
                TextFileCodec.CheckedDocumentLength(TextFileCodec.MaxDocumentBytes)==TextFileCodec.MaxDocumentBytes);
            Check("输入法转换与候选按键留给输入法，保留显式控制键快捷操作",
                MainWindow.OwnsComposition(System.Windows.Input.Key.ImeProcessed,System.Windows.Input.ModifierKeys.None) &&
                MainWindow.OwnsComposition(System.Windows.Input.Key.ImeProcessed,System.Windows.Input.ModifierKeys.Shift) &&
                !MainWindow.OwnsComposition(System.Windows.Input.Key.ImeProcessed,System.Windows.Input.ModifierKeys.Control));
            Rc2ParseSamples(folder);
            Rc2Storage(folder);
            var saved = ReaderApp.Settings;
            MainWindow w=null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings { View=ViewMode.Source,SuppressDefaultAppReminder=true });
                ThemedDialog.TestResponder=delegate {return 1;};
                w=new MainWindow(file,null,false);
                w.SourceBoxForTest.Text="~~~\r\n- sample";w.SourceBoxForTest.CaretIndex=w.SourceBoxForTest.Text.Length;
                Check("围栏内不自动续写 Markdown 列表",!w.ListForTest());
                w.SourceBoxForTest.Text="笔记\r- item";w.SourceBoxForTest.CaretIndex=w.SourceBoxForTest.Text.Length;
                Check("普通列表在不同换行方式下继续输入", w.ListForTest() && w.SourceBoxForTest.Text.EndsWith("- "));
                w.SourceBoxForTest.Text="data 7, data 9";
                w.ReplaceForTest(@"data (\d)", "x$1", true, false);
                Check("正则替换仅使用当前完整结果", w.SourceBoxForTest.Text=="x7, x9");
                Check("单次替换遇到变化先定位，关闭查找丢弃后台结果", w.StaleReplacementForTest());
                w.CloseFindForTest();
                Rc2Publication(w,folder);
            }
            finally
            {
                if(w!=null)w.Close();
                ThemedDialog.TestResponder=null;
                ReaderApp.InitializeForTests(saved);
            }
        }

        private static void Rc2ParseSamples(string folder)
        {
            var elapsed=new System.Collections.Generic.List<string>();
            bool correct=true;
            foreach (int size in new[]{512,1024,2048,4096})
            {
                string line="## Notes "+new string('#',size)+"\n\nhttps://example.org/data"+new string(')',size)+
                    "\n\n"+new string('*',size)+"emphasis"+new string('*',size)+"\n\n## Next";
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var doc=MarkdownParser.Parse(line);
                string body=new HtmlExporter(folder,null).Export(doc,"Notes");
                elapsed.Add(size+" / "+timer.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
                correct &= doc.Headings.Count==2 && doc.Headings[0].Text=="Notes" && doc.Headings[1].Text=="Next" &&
                    body.Contains("emphasis") && body.Contains("href=\"https://example.org/data\"");
            }
            Check("四档标题、网址尾符和深层强调保留正文与后续标题",correct);
            Report.Add("  计时  定界符长度 / 解析并生成网页毫秒  "+String.Join("，",elapsed));
        }

        private static void Rc2Storage(string folder)
        {
            string before=AppSettings.TestDataDirectory,profile=AppSettings.ProfileDirectory;
            bool background=AppSettings.BackgroundWrites,wasPrivate=AppSettings.PrivateSession;
            try
            {
                AppSettings.TestDataDirectory=Directory.CreateDirectory(Path.Combine(folder,"profile")).FullName;
                string draft;
                using (var session=new DraftSession())
                {
                    session.Save(null,"尚未保存的记录",TextFormat.Default());
                    draft=session.DraftPath;
                }
                string data=File.ReadAllText(draft);
                File.WriteAllText(draft,System.Text.RegularExpressions.Regex.Replace(data,@"saved=\d+","saved=9223372036854775807"));
                var orphans=DraftSession.ClaimOrphans(null);
                Check("草稿时间无效时保留正文并退回修改时间",orphans.Count==1 && orphans[0].Text=="尚未保存的记录" &&
                    orphans[0].SavedUtc==File.GetLastWriteTimeUtc(draft));
                foreach(var orphan in orphans) orphan.Discard();
                string busy=WriteText(folder,"文件非目录","existing");
                bool failed=false;
                try { AppSettings.ConfigureStorage(busy,false,false); } catch(IOException) { failed=true; }
                Check("数据目录不可用时不修改原配置位置",failed && AppSettings.ProfileDirectory==profile);
                AppSettings.ConfigureStorage(null,false,true);
                using(var session=new DraftSession())
                    Check("临时会话不产生草稿",!session.Save(null,"临时内容",null) && !File.Exists(session.DraftPath));
                AppSettings.ConfigureStorage(Path.Combine(folder,"storage"),false,false);
                Check("可改选独立的可写目录",!AppSettings.PrivateSession && AppSettings.ProfileDirectory==Path.Combine(folder,"storage"));
                AppSettings.BackgroundWrites=true;
                var other=AppSettings.Load();
                var older=AppSettings.Load();
                other.SessionTabs="sample.md";
                other.Save();
                bool firstWrite=other.FinishWrites() && AppSettings.Load().SessionTabs=="sample.md";
                older.ClearRecent();older.Save();
                Check("较早启动的实例也能明确清空其他实例刚写入的会话",firstWrite && older.FinishWrites() && AppSettings.Load().SessionTabs=="");
                var settings=AppSettings.Load();
                settings.Theme=ThemeMode.Dark;
                bool delayed;
                using(var signal=new System.Threading.ManualResetEventSlim())
                {
                    settings.WriteFailed=delegate { signal.Set(); };
                    using (var busyLock=new FileStream(Path.Combine(AppSettings.DataDirectory,"settings.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
                    {
                        settings.Save();
                        delayed=signal.Wait(4000);
                    }
                    settings.WriteFailed=null;
                    Check("设置写入受阻后退出时可重试同一批变更", delayed && settings.FinishWrites() && AppSettings.Load().Theme==ThemeMode.Dark);
                }
            }
            finally
            {
                AppSettings.TestDataDirectory=before;
                AppSettings.ProfileDirectory=profile;
                AppSettings.PrivateSession=wasPrivate;
                AppSettings.BackgroundWrites=background;
            }
        }

        private static void Rc2Publication(MainWindow window,string folder)
        {
            foreach(string name in new[]{"README.zh.md","README.en.md"})
            {
                string text;
                using (var stream=typeof(SelfTest).Assembly.GetManifestResourceStream(name))
                using (var reader=new StreamReader(stream,Encoding.UTF8)) text=reader.ReadToEnd();
                var doc=MarkdownParser.Parse(text);
                var preview=new FlowDocumentRenderer(Options(folder)).Render(doc);
                var paper=window.CreatePaper(doc,new Size(795,1123),54,"","",true);
                string html=new HtmlExporter(folder,MathImageRenderer.RenderVector).Export(doc,"README");
                Check(name+" 嵌套图片链接在阅读、分页和网页均能渲染",
                    preview.Document.Blocks.Count>0 && paper.Count>0 && paper.Headings.Count>0 && html.Contains("</html>"));
            }
            var test=MarkdownParser.Parse("# 成果\n\n测量记录 $E=mc^2$ [@missingKey]\n\n## 结论\n\n完成");
            Func<PaperLayout> build=window.PaperFactory(test,new Size(595,842),46,"标题","页脚",true);
            bool finished=false,valid=false;
            Exception failure=null;
            using(var worker=new PublicationWorker())
            {
                worker.Post(delegate
                {
                    PaperLayout layout=build();
                    var bitmap=layout.Raster(0,1);
                    string pdf=Path.Combine(folder,"worker.pdf");
                    PortablePdf.Save(pdf,layout);
                    string page=new HtmlExporter(folder,MathImageRenderer.RenderVector).Export(test,"成果");
                    return layout.Headings.Count==2 && layout.MissingReferences==1 && bitmap.IsFrozen &&
                        new FileInfo(pdf).Length>500 && page.Contains("测量记录");
                },delegate(bool ok,Exception ex){ valid=ok;failure=ex;finished=true; });
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while(!finished && clock.ElapsedMilliseconds<10000)
                {
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
                    System.Threading.Thread.Sleep(1);
                }
            }
            if(failure!=null) throw new InvalidOperationException("后台排版失败 "+failure.ToString(),failure);
            Check("独立 STA 的分页、缺失引用、位图预览、PDF 与网页输出",finished && valid);
            var paper2=build();
            Check("空剪裁隐藏子树，普通剪裁仍输出",PortablePdf.InvisibleClip(System.Windows.Media.Geometry.Empty) &&
                PortablePdf.InvisibleClip(new System.Windows.Media.RectangleGeometry(new Rect(1,2,0,4))) &&
                !PortablePdf.InvisibleClip(new System.Windows.Media.RectangleGeometry(new Rect(1,2,2,4))) &&
                !PortablePdf.InvisibleClip(null));
            string wide=Path.Combine(folder,"wide.png");
            var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
            var imageSource=System.Windows.Media.Imaging.BitmapSource.Create(10100,3,96,96,System.Windows.Media.PixelFormats.Gray8,
                null,new byte[30300],10100);
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(imageSource));
            using (var stream=File.Create(wide)) enc.Save(stream);
            string dataUri=ExportImage.Read(wide);
            using (var stream=new MemoryStream(Convert.FromBase64String(dataUri.Substring(dataUri.IndexOf(',')+1))))
            {
                var frame=System.Windows.Media.Imaging.BitmapFrame.Create(stream);
                Check("极宽静态图按单边上限缩小，保留有效图像",frame.PixelWidth==10000 && frame.PixelHeight>0);
            }
            var special=Render("# 原生字体\n\n一段普通文字",folder);
            var tint=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(128,0,42,255));
            var tail=new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("需要透明度") { Foreground=tint });
            special.Document.Blocks.Add(tail);
            var fallbackPaper=new PaperLayout(special,new Size(595,842),46,"","",true);
            string rasterFile=Path.Combine(folder,"fallback.pdf");
            int fallbackCount=PortablePdf.Save(rasterFile,fallbackPaper);
            string raw=Encoding.ASCII.GetString(File.ReadAllBytes(rasterFile));
            Check("半透明页面回退后不残留废弃字体和字符映射",fallbackCount==1 && raw.Contains("/Subtype /Image") &&
                !raw.Contains("/Type /Font") && !raw.Contains("/ToUnicode"));
            if(folder.Length<220)
            {
                string longPath=Path.Combine(folder,new string('a', Math.Min(208,247-folder.Length))+".pdf");
                File.WriteAllText(longPath,"old");
                PortablePdf.Save(longPath,paper2);
                Check("接近 Windows 路径上限时原地替换 PDF",new FileInfo(longPath).Length>500);
            }
            string[] suffixes={"html","zip","pdf"};
            foreach(string suffix in suffixes)
            {
                string path=WriteText(folder,"保留."+suffix,"未改动");
                bool cancelled=false;
                var progress=new ExportProgress();
                progress.Changed=delegate(double percent,string message) { if(percent>0 && (suffix!="zip" || percent>73)) progress.Cancel(); };
                try
                {
                    if(suffix=="html") TextFileCodec.WriteAtomic(path,new byte[170000],false,progress);
                    else if(suffix=="pdf") PortablePdf.SaveWithProgress(path,paper2,progress);
                    else new WebBundle().SaveWithProgress(path,new string('a',170000),progress);
                }
                catch(OperationCanceledException) { cancelled=true; }
                Check(suffix+" 写入中取消保持原件且清理临时文件",cancelled && File.ReadAllText(path)=="未改动" && Directory.GetFiles(folder,"*.tmp").Length==0);
            }
            string post=WriteText(folder,"report.html","original");
            var linked=MarkdownParser.Parse("[报告](report.html#part)");
            Check("被文档链接的 HTML 不能作为输出同名覆盖",DocumentImages.References(linked,folder,post));
            var guard=new ExportProgress {Target=new ExportTarget(post)};
            File.WriteAllText(post,"someone changed this");
            bool changed=false;
            try { TextFileCodec.WriteAtomic(post,new byte[]{1,2,3},false,guard); } catch(IOException) { changed=true; }
            Check("导出期间其他程序修改目标后，保留外部版本",changed && File.ReadAllText(post)=="someone changed this");
            var image=new DocumentImage{Path=post,Length=new FileInfo(post).Length,Written=File.GetLastWriteTimeUtc(post),Inside=false};
            var list=new System.Collections.Generic.List<DocumentImage>{image};
            var approved=MainWindow.ApprovePictures(list,true);
            Check("打印和 PDF 默认跳过目录外图，确认后包含",!MainWindow.ApprovePictures(list,false)(post) && approved(post));
            File.AppendAllText(post,"updated");
            Check("打印前排除已变化的图片",!approved(post));
            string note=WriteText(folder,"entry.txt","first");
            var snapshot=new FileInfo(note);
            var chosen=new DocumentImage {Path=note,Written=snapshot.LastWriteTimeUtc,Length=snapshot.Length};
            var archive=new WebBundle();
            archive.Include(chosen);
            var savedTarget=new ExportTarget(note);
            File.WriteAllText(note,"other",new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(note,chosen.Written);
            bool refused=false;
            string zip=Path.Combine(folder,"changed.zip");
            try { archive.Save(zip,"<p>sample</p>"); } catch (IOException) { refused=true; }
            Check("相同大小与时间戳的已选附件被修改时拒绝打包",refused && !File.Exists(zip));
            Check("新内容恢复旧修改时间后仍能发现小文件目标冲突",!savedTarget.Current());
            var dirLink=LinkPolicy.Resolve(Path.GetFileName(note),folder);
            string shell;
            dirLink.Kind=LinkKind.LocalDirectory;
            Check("原文件夹已变为同名文件时不再沿用授权",!LinkPolicy.TryGetShellTarget(dirLink,out shell));
            var commit=new ExportProgress();
            commit.BeginCommit();
            Check("进入最终替换后不再错误承诺取消",!commit.Cancel());
        }
    }
}

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        internal bool StaleReplacementForTest()
        {
            regexMode.IsChecked=false;
            findBox.Text="test";
            replacement.Text="changed";
            source.Text="test-A test-B";
            RecomputeFind(true);
            source.Text="test-B";
            ReplaceSource(false);
            bool safe=source.Text=="test-B";
            regexMode.IsChecked=true;
            RecomputeFind(true);
            bool pending=searching;
            CloseFindBar();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            return safe && pending && !searching && sourceMatches.Count==0 && matchedText==null;
        }

        internal bool PreviewCurrentForTest { get { return lastMarkdownText==source.Text && !previewStale; } }
    }
}
