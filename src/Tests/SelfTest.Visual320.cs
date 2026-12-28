using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private const BindingFlags VisualAccess = BindingFlags.Instance | BindingFlags.NonPublic;
        private static T VisualField<T>(object value,string key)
        { return (T)value.GetType().GetField(key,VisualAccess).GetValue(value); }
        private static object VisualAction(object value,string key,params object[] args)
        { return value.GetType().GetMethod(key,VisualAccess).Invoke(value,args); }

        private static void Visual320(string temp)
        {
            var o = new PreviewRenderOptions { Palette=ReaderApp.Palette };
            string line="The **result** &amp;amp; *signal* ~~old~~";
            var doc=MarkdownParser.Parse(line);
            Check("可视编辑识别常用行内样式", VisualText.Supports(doc.Blocks[0]));
            string serialized=VisualText.Serialize(VisualText.Create(doc.Blocks[0]),0,"\r\n");
            Check("可视编辑保留实体及格式",serialized==line);
            foreach(string s in new[]{"Data [@lee]","[text][r]","see [^a]","x <!--kept--> y","$E=mc^2$","正文\r\n接下一行","x <mark>y</mark>"})
            {
                var b=MarkdownParser.Parse(s).Blocks.FirstOrDefault();
                Check("复杂语法保留原始源码 "+s.Replace("\r\n"," / "),!VisualText.Eligible(s,b));
            }
            string original="---\r\nid: M32\r\n---\r\n\r\n### Heading\r\n\r\n"+line+"\r\n\r\n[@lee]\r\n\r\n$$\r\nE=mc^2\r\n$$\r\n";
            var visual=new VisualEditorWindow(original,6,o);
            Check("进入可视编辑不规范化其他内容", (string)VisualAction(visual,"Assemble")==original);
            var rich=VisualField<RichTextBox>(visual,"rich");
            var first=(Run)((Paragraph)rich.Document.Blocks.FirstBlock).Inlines.FirstInline;
            first.Text="A ";
            Check("可视修改保留原文的 YAML、标题、引用和数学式",
                (bool)VisualAction(visual,"Flush") && (string)VisualAction(visual,"Assemble")==original.Replace("The ","A "));
            VisualAction(visual,"Switch");
            var code=VisualField<TextBox>(visual,"source");
            Check("可视切回源码",code.Text==line.Replace("The ","A "));
            code.Text="## Beta";VisualAction(visual,"Switch");
            Check("源码切回可视并识别标题",VisualField<ComboBox>(visual,"kind").SelectedIndex==2);
            VisualAction(visual,"Switch");code.Text=line;
            VisualAction(visual,"Flush");
            visual.Close();
            var saved=ReaderApp.Settings;
            MainWindow host=null;
            try
            {
                ReaderApp.InitializeForTests(new AppSettings {View=ViewMode.Preview,SuppressDefaultAppReminder=true});
                var body = new StringBuilder("# 开头\r\n\r\n");
                for (int i=0;i<360;i++) body.Append("内容 ").Append(i).Append(' ').Append('x',180).Append("\r\n\r\n");
                body.Append("## 最后一章\r\n\r\n末尾文字");
                string file=WriteText(temp,"progressive320.md",body.ToString());
                string small=WriteText(temp,"short320.md","# 跳转\r\n\r\n短文");
                host=new MainWindow(file,null,false);
                Check("长文先显示开头，未将局部布局当作整篇",VisualField<bool>(host,"longFlowPending") &&
                    host.PreviewDocumentForTest.Blocks.Count==17 && VisualField<bool>(host,"previewStale"));
                host.LoadFileForTest(small);
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
                Check("切换文件取消长文排版，旧回调不会覆盖短文", !VisualField<bool>(host,"longFlowPending") && host.PreviewDocumentForTest.Blocks.Count==2);
                host.LoadFileForTest(file);
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
                var page=host.PreviewDocumentForTest;
                Check("全文完成且尾段存在",!VisualField<bool>(host,"previewStale") && page.Blocks.Count==363 &&
                    new TextRange(page.ContentStart,page.ContentEnd).Text.Contains("末尾文字"));
                int version=VisualField<int>(host,"documentGeneration");
                string text=host.SourceBoxForTest.Text;
                Check("拒绝应用旧文档代次",!(bool)VisualAction(host,"ApplyVisualText",text,text+"X",version-1));
                Check("可视修改进入现有编辑器", (bool)VisualAction(host,"ApplyVisualText",text,text+"Y",version) && host.SourceBoxForTest.Text==text+"Y");
                host.SourceBoxForTest.Undo();
                Check("一次撤销恢复原文",host.SourceBoxForTest.Text==text && !host.IsDirtyForTest);
            }
            finally { if(host!=null)host.Close();ReaderApp.InitializeForTests(saved); }
        }
    }
}
