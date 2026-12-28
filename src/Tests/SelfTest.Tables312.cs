using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows;
using System.Xml;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static XmlDocument ReadTableSheet(string path)
        {
            using (var file=File.OpenRead(path))
            using (var zip=new ZipArchive(file,ZipArchiveMode.Read))
            using (var stream=zip.GetEntry("xl/worksheets/sheet1.xml").Open())
            {
                var document=new XmlDocument {XmlResolver=null};
                document.Load(stream);
                return document;
            }
        }

        private static void Tables312(string temp)
        {
            string longName=new string('a',160)+"末列名称";
            var doc=MarkdownParser.Parse("# "+longName+"标题\n\n!["+longName+"](image.png)\n\n"+
                "| 编号 | 吸收 | 备注 | 样品 | 长编号 | 稀释 | 日期 | "+longName+" |\n"+
                "| --- | --- | --- | --- | --- | --- | --- | --- |\n"+
                "| 0012 | -1.60e-3 | =1+2 | NDI | 1234567890123456 | 0.500 | 2026-03-04 | [甲&乙](secret.md) |\n"+
                "| 0008 | 5 | @A1 | **NdI** | 0 | 3.00 | +cmd | "+(char)96+"_x0041_"+(char)96+" |\n"+
                "| NDI | 8 | 过滤这行 | 其他 | 5 | 0 | 1 | 2 |");
            var index=new ResearchIndex(doc);
            Check("索引搜索完整表头、图注和章节，编号与题注保留完整内容",index.Filter("表格","末列名称",CancellationToken.None).Count==1 &&
                index.Entries[0].Matches("插图","标题") && index.Entries[0].NumberedCaption=="图 1　"+longName &&
                index.Entries[1].Number=="表 1" && index.Entries[1].NumberedCaption.EndsWith("末列名称"));
            var refs=MarkdownParser.Parse("# modu-fig-1\n\n![A](a.png)\n\n参见 [图 1](#modu:fig:1) 与 $x$。\n\n"+
                "| 公式 | 图 |\n| --- | --- |\n| $y$ | ![B](b.png) |\n\n~~~mermaid\ngraph LR\nA-->B\n~~~\n\n$$\nz\n$$\n\n注[^a]\n\n[^a]: $w$");
            var targets=new ResearchIndex(refs);
            var renderer=new FlowDocumentRenderer(Options(temp));
            var rendered=renderer.BeginFlow(refs);
            while (!renderer.ContinueFlow(1)) { }
            var exporter=new HtmlExporter(temp,null);
            string html=exporter.Export(refs,"引用");
            Check("编号引用保留用户标题，预览分片和网页的表格、插图、公式、图示与脚注锚点一致",
                targets.Entries.Count==8 && targets.Entries[0].Reference=="[图 1](#modu:fig:1)" &&
                rendered.Anchors.ContainsKey("modu-fig-1") && html.Contains("href=\"#modu%3Afig%3A1\"") &&
                targets.Entries.TrueForAll(entry=>rendered.Anchors.ContainsKey(entry.Anchor) && html.Contains("id=\""+entry.Anchor+"\"")));
            Check("重复渲染从当前文稿重新编号",renderer.Render(refs).Anchors.ContainsKey("modu:fig:1") &&
                exporter.Export(refs,"引用").Contains("id=\"modu:fig:1\""));
            var table=new TableData(index.Entries[1].Block);
            var rows=table.Filter(" ndi ",3,table.Rows,CancellationToken.None);
            Check("单列与全列筛选保留原顺序，增量匹配和清空结果正确",rows.Count==2 && table.Filter("ndi").Count==3 &&
                table.Filter("NDI",3,table.Filter("N"),CancellationToken.None).Count==2 &&
                table.Filter("",3,rows,CancellationToken.None)==table.Rows && rows[0]==table.Rows[0] && rows[1]==table.Rows[1]);
            bool cancelled=false;
            try { table.Filter("a",-1,table.Rows,new CancellationToken(true)); } catch (OperationCanceledException) {cancelled=true;}
            Check("大表请求被替换时允许中止筛选",cancelled);
            Check("Excel 列编号边界",TableWorkbook.ColumnName(0)=="A" && TableWorkbook.ColumnName(25)=="Z" &&
                TableWorkbook.ColumnName(26)=="AA" && TableWorkbook.ColumnName(701)=="ZZ" && TableWorkbook.ColumnName(16383)=="XFD");
            int style;
            double value;
            Check("小数、正负号和科学计数法为数值，保留小数显示位",TableWorkbook.Numeric("+.50",out value,out style) && value==.5 && style==4 &&
                TableWorkbook.Numeric("-1.60E-3",out value,out style) && value==-.0016 && style==20 &&
                TableWorkbook.Numeric("123456789012345",out value,out style) && value==123456789012345d);
            bool safe=true;
            foreach (string s in new[]{"00","+01","-0012","1234567890123456","=1+1","=SUM(A1)","+cmd"," -3","＠A1","@x","-x","3e","1e500","4e-310",
                "1e-999","NaN","Infinity","2026-12-13","1,25","1.000000000000001","3\0","0x10"})
                if (TableWorkbook.Numeric(s,out value,out style)) safe=false;
            Check("长编号、前导零、越界数、日期和公式型文本均不转数值",safe);
            string folder=Directory.CreateDirectory(Path.Combine(temp,"table312")).FullName;
            string path=Path.Combine(folder,"data.xlsx"),csv=Path.Combine(folder,"data.csv");
            TableWorkbook.Save(path,table,rows,new ExportProgress());
            var sheet=ReadTableSheet(path);
            var ns=new XmlNamespaceManager(sheet.NameTable);
            ns.AddNamespace("s",sheet.DocumentElement.NamespaceURI);
            Func<string,XmlNode> cell=id=>sheet.SelectSingleNode("//s:c[@r='"+id+"']",ns);
            Check("工作表冻结表头，可筛选，范围恰含标题和命中行",sheet.SelectSingleNode("//s:pane[@state='frozen' and @ySplit='1']",ns)!=null &&
                sheet.SelectSingleNode("//s:autoFilter[@ref='A1:H3']",ns)!=null && sheet.SelectNodes("//s:row",ns).Count==3 &&
                !sheet.InnerText.Contains("过滤这行") && !sheet.InnerText.Contains("secret.md"));
            Check("XLSX 按文本写入编号、公式和日期，无可执行的公式节点",cell("A2").InnerText=="0012" &&
                cell("C2").InnerText=="=1+2" && cell("E2").InnerText=="1234567890123456" && cell("G2").InnerText=="2026-03-04" &&
                cell("C2").Attributes["t"].Value=="inlineStr" && cell("A2").Attributes["t"].Value=="inlineStr" && sheet.GetElementsByTagName("f").Count==0);
            Check("工作表保留数值、显示精度和链接可见文字",cell("B2").Attributes["t"].Value=="n" &&
                cell("B2").InnerText=="-0.0016" && cell("F2").Attributes["s"].Value=="5" && cell("H2").InnerText=="甲&乙");
            rows[1][7]=" _x0041_ <&> \u0001\r 🧪 ";
            TableWorkbook.Save(path,table,rows,new ExportProgress());
            sheet=ReadTableSheet(path);
            Check("XML 文本、控制符、空格及字面转义序列安全写入",cell("H3").InnerText==" _x005F_x0041_ <&> _x0001__x000D_ 🧪 ");
            TableWorkbook.Save(csv,table,rows,new ExportProgress(),true);
            Check("流式 CSV 与原 UTF-8 BOM 版逐字节相同",TextFileCodec.Hash(File.ReadAllBytes(csv))==TextFileCodec.Hash(table.Csv(rows)));
            TableWorkbook.Save(path,table,table.Filter("不存在"),new ExportProgress());
            Check("无命中时仅导出表头",ReadTableSheet(path).GetElementsByTagName("row").Count==1);
            string hash=TextFileCodec.Hash(File.ReadAllBytes(path));
            bool stopped=false;
            rows[0][7]=new string('x',32768);
            try {TableWorkbook.Save(path,table,rows,new ExportProgress());} catch(IOException ex){stopped=ex.Message.Contains("H2");}
            Check("单元格超长时给出位置，不截断或覆盖既有工作表",stopped && TextFileCodec.Hash(File.ReadAllBytes(path))==hash);
            rows[0][7]="ok";
            var cancel=new ExportProgress {Target=new ExportTarget(path)};
            cancel.Changed=delegate {cancel.Cancel();};
            stopped=false;
            try {TableWorkbook.Save(path,table,rows,cancel);} catch(OperationCanceledException){stopped=true;}
            Check("取消 XLSX 导出保留旧工作表",stopped && TextFileCodec.Hash(File.ReadAllBytes(path))==hash);
            var initial=new ExportProgress {Target=new ExportTarget(path)};
            File.WriteAllText(path,"changed");
            stopped=false;
            try {TableWorkbook.Save(path,table,rows,initial);} catch(IOException){stopped=true;}
            Check("目标冲突后保留外部内容并清理临时文件",stopped && File.ReadAllText(path)=="changed" && Directory.GetFiles(folder,"*.tmp").Length==0);

            var source=new System.Text.StringBuilder();
            for (int i=0;i<200;i++) source.Append("|列").Append(i);
            source.Append("|\n");
            for (int i=0;i<200;i++) source.Append("|---");
            source.Append("|\n");
            for (int r=0;r<90;r++)
            {
                for (int i=0;i<200;i++) source.Append("|").Append(i==199 && r==70?"靶标":"值");
                source.Append("|\n");
            }
            var wide=new TableData(MarkdownParser.Parse(source.ToString()).Blocks[0]);
            using (var view=new MainWindow.ResearchTableView(wide,null))
            {
                view.Measure(new Size(390,268));view.Arrange(new Rect(0,0,390,268));
                Check("窄窗下保留数据区域和筛选框，首列可固定，宽表分组创建列",view.Grid.ActualHeight>60 && view.Search.ActualWidth>60 &&
                    view.Grid.Columns.Count==96 && view.Grid.FrozenColumnCount==1 && view.Grid.EnableColumnVirtualization && view.Grid.EnableRowVirtualization);
                view.Scope.SelectedIndex=200;
                view.Search.Text="无命中";
                view.Search.Text="靶";
                view.Search.Text="靶标";
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while (view.Pending && clock.ElapsedMilliseconds<3000)
                {
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    view.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(delegate {frame.Continue=false;}));
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    Thread.Sleep(10);
                }
                Check("宽表自动定位末列，快速输入仅展示最后结果",!view.Pending && view.Grid.Columns.Count==9 &&
                    (string)view.Grid.Columns[8].Header=="列199" && view.Grid.Items.Count==1 && view.Grid.Items[0]==wide.Rows[70]);
                view.Search.Text="无命中";
                view.Search.Clear();
                Check("清空筛选立即恢复全表并撤销待处理请求",!view.Pending && view.Grid.Items.Count==90);
            }
        }
    }
}
