using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;
using MdBlock = CodexMarkdownReader.Markdown.Block;
using MdInline = CodexMarkdownReader.Markdown.Inline;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void ShowVisualEditor()
        {
            if (startPage.Visibility == Visibility.Visible) NewDocument();
            string snapshot = source.Text;
            int generation = documentGeneration;
            int line = viewMode == ViewMode.Preview && lastMarkdownText == snapshot ?
                Math.Max(0, FirstPreviewParagraph()) : LogicalLineOf(source.SelectionStart);
            var options = new PreviewRenderOptions { Palette = ReaderApp.Palette, Bibliography = CurrentBibliography };
            ApplyReadingStyle(options);
            var edit = new VisualEditorWindow(snapshot, line, options) { Owner = Host };
            if (edit.ShowDialog() != true || edit.Result == snapshot) return;
            if (!ApplyVisualText(snapshot, edit.Result, generation))
            {
                // An external reload while the dialog was open must not discard either edit.
                NewTab();
                var target = Host.activeTab;
                if (target != null && target != this && String.IsNullOrEmpty(target.source.Text) && target.currentPath==null)
                {
                    target.ChangeRange(0,0,edit.Result,false);
                    target.SetStatus("原文已变化，可视编辑结果已保留为新文档。",true);
                }
                return;
            }
            SetStatus("已应用可视编辑，按 Ctrl+Z 可撤销，Ctrl+S 保存",true);
        }

        private bool ApplyVisualText(string before, string after, int generation)
        {
            if (generation != documentGeneration || source.Text != before) return false;
            if (before == after) return true;
            int a=0,b=0;
            while(a<before.Length && a<after.Length && before[a]==after[a]) a++;
            if (a>0 && (Char.IsHighSurrogate(before[a-1]) || before[a-1]=='\r')) a--;
            while(b<before.Length-a && b<after.Length-a && before[before.Length-b-1]==after[after.Length-b-1]) b++;
            if (b>0 && (Char.IsLowSurrogate(before[before.Length-b]) || before[before.Length-b]=='\n')) b--;
            ChangeRange(a,before.Length-a-b,after.Substring(a,after.Length-a-b),false);
            return true;
        }
    }

    internal sealed class VisualEditorWindow : Window
    {
        private sealed class Piece
        {
            internal string Raw, Label;
            internal int Start, Length;
            public override string ToString() { return Label; }
        }
        private readonly List<Piece> pieces = new List<Piece>();
        private readonly ListBox list = new ListBox();
        private readonly RichTextBox rich = new RichTextBox { BorderThickness = new Thickness(0), AcceptsReturn = true,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, AllowDrop=false };
        private readonly TextBox source = new TextBox { AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12),FontSize=15 };
        private readonly FlowDocumentScrollViewer sample = new FlowDocumentScrollViewer { IsToolBarVisible=false };
        private readonly Grid grid = new Grid();
        private readonly ComboBox kind = new ComboBox { Width=95, Margin=new Thickness(0,0,8,0), VerticalAlignment=VerticalAlignment.Center };
        private readonly TextBlock paragraphInfo = new TextBlock { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,0,10), FontSize=13,FontWeight=FontWeights.SemiBold };
        private readonly TextBlock hint = new TextBlock { TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        private readonly Button toggle = new Button(), bold = new Button(), italic = new Button(), strike = new Button();
        private readonly PreviewRenderOptions style;
        private readonly string original, newline;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(210) };
        private Piece current;
        private bool loading, visual, dirty, accepted;
        private string originalForm;
        internal string Result { get; private set; }

        internal VisualEditorWindow(string text, int line, PreviewRenderOptions options)
        {
            original=text;
            newline=text.Contains("\r\n")?"\r\n":"\n";
            style=options;
            Title="墨读 · 可视编辑";
            Width=Math.Min(1000,SystemParameters.WorkArea.Width-32);
            Height=Math.Min(680,SystemParameters.WorkArea.Height-32);
            MinWidth=Math.Min(590, Width); MinHeight=Math.Min(380,Height);
            ShowInTaskbar=false; WindowStartupLocation=WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty,"Surface"); SetResourceReference(ForegroundProperty,"Text");
            var root=new DockPanel { Margin=new Thickness(18) };Content=root;
            var header=new WrapPanel { Margin=new Thickness(0,0,0,14) };
            DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
            var title=new TextBlock { Text="可视编辑", FontSize=18, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,23,0), VerticalAlignment=VerticalAlignment.Center };
            header.Children.Add(title);
            kind.SetResourceReference(StyleProperty,"ChoiceBox");
            foreach (var item in new[]{"正文","标题 1","标题 2","标题 3","标题 4","标题 5","标题 6"}) kind.Items.Add(item);
            kind.SelectionChanged+=delegate { if (!loading && visual) { StyleRich();dirty=true; } };
            header.Children.Add(kind);
            Add(header,bold,"加粗",delegate { EditingCommands.ToggleBold.Execute(null,rich);rich.Focus(); });
            Add(header,italic,"斜体",delegate { EditingCommands.ToggleItalic.Execute(null,rich);rich.Focus(); });
            Add(header,strike,"删除线",ToggleStrike);
            Add(header,toggle,"切换到源码",Switch);
            var footer=new DockPanel { Margin=new Thickness(0,14,0,0) };
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            var actions=new WrapPanel();DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);
            Add(actions,new Button(),"取消",Close);
            var apply=new Button();Add(actions,apply,"应用到文稿",Apply);apply.SetResourceReference(StyleProperty,"PrimaryButton");
            hint.SetResourceReference(TextBlock.ForegroundProperty,"Muted");footer.Children.Add(hint);
            bold.FontWeight=FontWeights.Bold; italic.FontStyle=FontStyles.Italic;
            list.SetResourceReference(StyleProperty,"SidebarList");
            list.Width=Math.Min(238,Width*.27);
            list.Margin=new Thickness(0,0,12,0);
            list.SetResourceReference(BackgroundProperty,"Sidebar");list.SetResourceReference(ForegroundProperty,"Text");
            list.SetResourceReference(BorderBrushProperty,"Border");
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(list,true);
            var sidebar = new DockPanel();
            DockPanel.SetDock(sidebar,Dock.Left); root.Children.Add(sidebar);
            var nav = new TextBlock { Text="文稿段落", Margin = new Thickness(6,0,0,10), FontSize=13, FontWeight=FontWeights.SemiBold };
            nav.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(nav,Dock.Top); sidebar.Children.Add(nav);sidebar.Children.Add(list);
            var paper=new DockPanel();
            root.Children.Add(paper);
            DockPanel.SetDock(paragraphInfo,Dock.Top);
            paragraphInfo.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            paper.Children.Add(paragraphInfo);
            var frame = new Border { Child=grid, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(1) };
            frame.SetResourceReference(Border.BorderBrushProperty,"Border");
            frame.SetResourceReference(Border.BackgroundProperty,"PreviewBg");
            paper.Children.Add(frame);
            grid.RowDefinitions.Add(new RowDefinition());grid.RowDefinitions.Add(new RowDefinition());
            foreach(Control c in new Control[]{rich,source,sample})
            {
                c.SetResourceReference(Control.BackgroundProperty,c==source?"EditorBg":"PreviewBg"); c.SetResourceReference(Control.ForegroundProperty,"Text");
                c.SetResourceReference(Control.BorderBrushProperty,"Border"); grid.Children.Add(c);
            }
            rich.Padding=new Thickness(23,17,23,17);
            Grid.SetRowSpan(rich,2);Grid.SetRow(sample,1);
            sample.Margin=new Thickness(0,10,0,0);
            source.FontFamily=ReaderTypography.Code;
            rich.TextChanged+=delegate { if (!loading && visual) dirty=true; };
            DataObject.AddPastingHandler(rich,delegate(object s,DataObjectPastingEventArgs e)
            {
                if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText)) e.CancelCommand();
                else e.FormatToApply=DataFormats.UnicodeText;
            });
            rich.PreviewKeyDown += delegate(object s,KeyEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control)!=0 && (e.Key==Key.U || e.Key==Key.L || e.Key==Key.R ||
                    e.Key==Key.E || e.Key==Key.J || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && (e.Key==Key.N || e.Key==Key.L))) e.Handled=true;
            };
            source.TextChanged+=delegate { if (!loading && !visual) {dirty=true;timer.Stop();timer.Start();} };
            timer.Tick+=delegate { timer.Stop(); PreviewSource(); };
            int selected=BuildIndex(line);
            list.ItemsSource=pieces;
            list.SelectionChanged+=delegate
            {
                if (loading || list.SelectedIndex<0) return;
                if (!Flush()) {loading=true;list.SelectedItem=current;loading=false;return;}
                current=pieces[list.SelectedIndex]; LoadPiece(true);
            };
            list.SelectedIndex=selected;
            Loaded+=delegate {list.ScrollIntoView(list.SelectedItem);if(visual)rich.Focus(); else source.Focus();};
            PreviewKeyDown+=delegate(object s,KeyEventArgs e)
            {
                if (e.Key==Key.Escape){e.Handled=true;Close();}
                if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.Enter){e.Handled=true; Apply();}
            };
            Closing+=ConfirmClose; Closed+=delegate {timer.Stop();};
        }
        private int BuildIndex(int line)
        {
            var lines=new List<int>{0};
            for(int i=0;i<original.Length;i++)
            {
                if(original[i]=='\r' && i+1<original.Length && original[i+1]=='\n') i++;
                if(original[i]=='\r'||original[i]=='\n') lines.Add(i+1);
            }
            int selected=0,last=0;
            foreach (var b in MarkdownParser.Parse(original).Blocks)
            {
                if(b.SourceLine<0 || b.SourceLine>=lines.Count || b.SourceEndLine>=lines.Count || b.SourceEndLine<b.SourceLine) continue;
                int a=lines[b.SourceLine], end=b.SourceEndLine+1<lines.Count?lines[b.SourceEndLine+1]:original.Length;
                while (end>a && (original[end-1]=='\r'||original[end-1]=='\n')) end--;
                if (a<last || end<=a) continue;
                string label=original.Substring(a,Math.Min(52,end-a)).Split('\r','\n')[0].Trim();
                switch(b.Kind)
                {
                    case BlockKind.Heading: label=MdInline.PlainText(b.Inlines);break;
                    case BlockKind.MathBlock: label="数学公式";break;
                    case BlockKind.Table: label="表格";break;
                    case BlockKind.CodeBlock: label=(label.Contains("mermaid")?"流程图":"代码块");break;
                    case BlockKind.Paragraph: label=MdInline.PlainText(b.Inlines);break;
                }
                if (label.Length>32) label=label.Substring(0,31)+"…";
                if (line>=b.SourceLine) selected=pieces.Count;
                pieces.Add(new Piece { Start=a, Length=end-a, Raw=original.Substring(a,end-a), Label=(b.SourceLine+1)+"   "+label });
                last=end;
            }
            if(pieces.Count==0) pieces.Add(new Piece { Raw=original, Length=original.Length, Label="1   文稿" });
            return selected;
        }
        private static void Add(Panel panel,Button button,string caption,Action action)
        {
            button.Content=caption;button.Margin=new Thickness(3,2,3,2);
            button.SetResourceReference(StyleProperty,"TextButton");button.Click+=delegate{action();};panel.Children.Add(button);
        }
        private void ToggleStrike()
        {
            if(rich.Selection.IsEmpty) {hint.Text="请先选中要加删除线的文字。";return;}
            var old=rich.Selection.GetPropertyValue(System.Windows.Documents.Inline.TextDecorationsProperty) as TextDecorationCollection;
            rich.Selection.ApplyPropertyValue(System.Windows.Documents.Inline.TextDecorationsProperty,old!=null&&old.Count>0 ? new TextDecorationCollection() : TextDecorations.Strikethrough);
            rich.Focus();
        }
        private void StyleRich()
        {
            rich.Document.FontFamily=style.ReadingFont ?? ReaderTypography.Body;
            rich.Document.FontSize=style.FontSize*(kind.SelectedIndex>0 ? Math.Max(1.04,1.78-kind.SelectedIndex*.13) : 1);
            rich.Document.LineHeight=rich.Document.FontSize*style.LineSpacing;
            rich.Document.Foreground=style.Palette[kind.SelectedIndex>0 ? "Accent":"Text"];
        }
        private void LoadPiece(bool requestVisual)
        {
            timer.Stop(); loading=true;
            var doc=MarkdownParser.Parse(current.Raw);
            MdBlock block=doc.Blocks.Count==1 ? doc.Blocks[0] : null;
            bool safe=VisualText.Eligible(current.Raw,block);
            visual=requestVisual && safe;
            toggle.Content=visual?"切换到源码":"切换到可视";
            paragraphInfo.Text=(visual?"段落编辑":"源码与预览")+"    ·    "+(list.SelectedIndex+1)+" / "+pieces.Count;
            toggle.IsEnabled=safe || !visual;
            kind.IsEnabled=bold.IsEnabled=italic.IsEnabled=strike.IsEnabled=visual;
            rich.Visibility=visual?Visibility.Visible:Visibility.Collapsed;
            sample.Visibility=source.Visibility=visual?Visibility.Collapsed:Visibility.Visible;
            if (visual)
            {
                kind.SelectedIndex=block!=null && block.Kind==BlockKind.Heading ? block.Level:0;
                rich.Document=VisualText.Create(block);StyleRich();
                originalForm=VisualText.Serialize(rich.Document,kind.SelectedIndex,newline);
                hint.Text="逐段编辑，支持加粗、斜体和删除线。Ctrl+Enter 应用全部改动。";
            }
            else
            {
                kind.SelectedIndex=0;source.Text=current.Raw;source.CaretIndex=0;
                hint.Text=safe?"上方编辑源码，下方预览当前段落。":"此段包含复杂结构，请直接编辑上方源码。下方预览仅显示当前段。";
                PreviewSource();
            }
            dirty=false;loading=false;
        }
        private void PreviewSource()
        {
            try { sample.Document=new FlowDocumentRenderer(style).Render(MarkdownParser.Parse(source.Text)).Document; }
            catch(Exception) { sample.Document=new FlowDocument(new Paragraph(new Run("暂时无法预览，源码已保留。"))); }
        }
        private bool Flush()
        {
            if(current==null||!dirty)return true;
            if(visual)
            {
                string formatted;
                try {formatted=VisualText.Serialize(rich.Document,kind.SelectedIndex,newline);}
                catch(InvalidOperationException e) { hint.Text=e.Message;return false; }
                if(formatted!=originalForm)
                {
                    // Adjacent delimiters can change Markdown meaning. Compare the
                    // round trip before committing, never silently flatten styling.
                    if (!CanRoundTrip(formatted))
                    {
                        current.Raw=formatted;
                        LoadPiece(false);
                        hint.Text="请核对转换后的源码和预览。此处的格式无法无损转换，确认后再应用。";
                        return false;
                    }
                    current.Raw=formatted;
                }
            }
            else current.Raw=source.Text;
            dirty=false;return true;
        }
        private bool CanRoundTrip(string formatted)
        {
            if (String.IsNullOrEmpty(formatted)) return true;
            var chunks = MarkdownParser.Parse(formatted).Blocks;
            if (chunks.Count==0) return false;
            var result=new StringBuilder();
            foreach(var block in chunks)
            {
                if(!VisualText.Supports(block)) return false;
                if(result.Length>0) result.Append(newline).Append(newline);
                result.Append(VisualText.Serialize(VisualText.Create(block),block.Kind==BlockKind.Heading ? block.Level : 0,newline));
            }
            return result.ToString()==formatted;
        }
        private void Switch()
        {
            if(!Flush())return;
            LoadPiece(!visual);
            if(visual)rich.Focus();else source.Focus();
        }
        private string Assemble()
        {
            var output=new StringBuilder(original.Length);int from=0;
            foreach(var piece in pieces)
            {
                output.Append(original,from,piece.Start-from);output.Append(piece.Raw);
                from=piece.Start+piece.Length;
            }
            output.Append(original,from,original.Length-from);return output.ToString();
        }
        private void Apply()
        {
            if(!Flush())return;
            Result=Assemble();accepted=true;DialogResult=true;
        }
        private void ConfirmClose(object sender,CancelEventArgs e)
        {
            if(accepted)return;
            if((!Flush() || Assemble()!=original) && MessageBox.Show(this,"放弃可视编辑中还没有应用的修改？",
                "墨读 · 可视编辑",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
        }
    }
}
