using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        // Timings are reported for comparison on the same machine, never used as a pass/fail
        // gate. Both paths perform the same edit and synchronous preview layout.
        private static void LongDocument300(string temp)
        {
            string folder=Path.Combine(temp,"benchmark");
            Directory.CreateDirectory(folder);
            var article=new StringBuilder();
            for (int i=0;i<1000;i++)
            {
                if (i%50==0) article.Append("## ").Append(i/50+1).Append("  研究记录\r\n\r\n");
                article.Append("段落 ").Append(i.ToString("D4")).Append("  观察结果与样品状态在此记录。本行用于测试增量预览和完整排版，符号与单位见下文。\r\n\r\n");
                if (i%20==0) article.Append("$$I(t)=I_0 e^{-t/\\tau}$$\r\n\r\n");
            }
            string path=WriteText(folder,"长篇记录.md",article.ToString());
            var previous=ReaderApp.Settings;
            MainWindow view=null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings{ View=ViewMode.Split, SidebarVisible=false });
                ThemedDialog.TestResponder=delegate{return 1;};
                var sw=Stopwatch.StartNew();
                view=new MainWindow(path,null,false);
                var preview=LayoutReadingWindow(view);
                double open=sw.Elapsed.TotalMilliseconds;
                var editor=view.SourceBoxForTest;
                int at=editor.Text.IndexOf("段落 0003",StringComparison.Ordinal)+8;
                var patch=new List<double>();
                var rebuild=new List<double>();
                bool correct=true;
                for (int i=0;i<8;i++)
                {
                    editor.Select(at,1);
                    string mark=(i%2==0)?"甲":"乙";
                    editor.SelectedText=mark;
                    var flow=preview.Document;
                    sw.Restart();
                    if (i%2==0)
                    {
                        bool ok=view.PatchForTest();
                        preview.UpdateLayout();
                        patch.Add(sw.Elapsed.TotalMilliseconds);
                        correct &= ok && Object.ReferenceEquals(flow,preview.Document);
                    }
                    else
                    {
                        view.RenderForTest();
                        preview.UpdateLayout();
                        rebuild.Add(sw.Elapsed.TotalMilliseconds);
                        correct &= !Object.ReferenceEquals(flow,preview.Document);
                    }
                    var text=new TextRange(preview.Document.ContentStart,preview.Document.ContentEnd).Text;
                    correct &= text.Contains("段落 0003 "+mark);
                }
                Check("千段长文连续编辑，增量与全量均准确显示最新字符",correct);
                patch.Sort();rebuild.Sort();
                Report.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "  计时  1000 段 + 20 个标题 + 50 个公式，窗口初次排版 {0:F1} ms，单段增量预览中位数 {1:F2} ms，完整刷新中位数 {2:F2} ms（各 4 次，不计输入防抖，当前进程私有内存 {3:F1} MiB）",
                    open,(patch[1]+patch[2])/2,(rebuild[1]+rebuild[2])/2,Process.GetCurrentProcess().PrivateMemorySize64/1048576.0));
                var latencies=new List<double>();
                bool caughtUp=true;
                long peak=0;
                using(var process=Process.GetCurrentProcess())
                {
                    for (int i=0;i<20;i++)
                    {
                        string mark=i%2==0?"丙":"丁";
                        editor.Select(at,1);
                        sw.Restart();
                        editor.SelectedText=mark;
                        while (!view.PreviewCurrentForTest && sw.ElapsedMilliseconds<5000)
                        {
                            view.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(delegate{}));
                            System.Threading.Thread.Sleep(2);
                        }
                        preview.UpdateLayout();
                        latencies.Add(sw.Elapsed.TotalMilliseconds);
                        process.Refresh();
                        peak=Math.Max(peak,process.WorkingSet64);
                        caughtUp &= view.PreviewCurrentForTest && new TextRange(preview.Document.ContentStart,preview.Document.ContentEnd).Text.Contains("段落 0003 "+mark);
                        if (!caughtUp) break;
                    }
                }
                Check("实际输入经防抖和调度后，20 次预览排版均显示最后一次修改",caughtUp && latencies.Count==20);
                if (latencies.Count==20)
                {
                    latencies.Sort();
                    Report.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "  计时  20 次独立输入到预览布局完成（含防抖，无显示器刷新），中位数 {0:F1} ms，P95 {1:F1} ms，采样工作集峰值 {2:F1} MiB",
                        (latencies[9]+latencies[10])/2,latencies[18],peak/1048576.0));
                }
            }
            finally
            {
                if(view!=null)view.Close();
                ThemedDialog.TestResponder=null;
                ReaderApp.InitializeForTests(previous);
            }
        }
    }
}
