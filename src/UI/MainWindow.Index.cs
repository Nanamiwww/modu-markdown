using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Markdown;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private Window IndexWindow(string title,int width,int height,DockPanel content)
        {
            var area=DesktopLayout.WorkArea(Host);
            var w=new Window {Title=title,Owner=Host,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(width,area.Width*.94),Height=Math.Min(height,area.Height*.92),MinWidth=Math.Min(410,area.Width*.94),MinHeight=Math.Min(300,area.Height*.92),
                FontFamily=ReaderTypography.Interface,Language=ReaderTypography.Language,FontSize=13,
                Background=ReaderApp.Palette["Surface"],Foreground=ReaderApp.Palette["Text"],Content=content};
            w.PreviewKeyDown+=delegate(object s,KeyEventArgs e) { if (e.Key==Key.Escape) { e.Handled=true;w.Close(); } };
            return w;
        }

        private static TextBox IndexSearch(string title)
        {
            var field=new TextBox {Padding=new Thickness(7,4,7,4),MinWidth=140,Height=31,ToolTip=title,VerticalContentAlignment=VerticalAlignment.Center};
            field.Background=ReaderApp.Palette["Surface2"];field.Foreground=ReaderApp.Palette["Text"];
            field.BorderBrush=ReaderApp.Palette["Border"]; field.CaretBrush=ReaderApp.Palette["Accent"];
            AutomationProperties.SetName(field,title);
            return field;
        }

        private void ShowResearchIndex()
        {
            if (startPage.Visibility==Visibility.Visible) { SetStatus("请先打开文档",true);return; }
            reviewModalDepth++;
            try
            {
                string snapshot=source.Text;
                int generation=documentGeneration;
                var index=new ResearchIndex(lastMarkdown!=null && snapshot==lastMarkdownText?lastMarkdown:MarkdownParser.Parse(snapshot));
                var panel=new DockPanel {Margin=new Thickness(18)};
                var win=IndexWindow("插图、表格与公式索引",720,590,panel);
                var bar=new DockPanel { Margin=new Thickness(0,0,0,12) };
                DockPanel.SetDock(bar,Dock.Top);
                panel.Children.Add(bar);
                var type=new ComboBox {ItemsSource=new[]{"全部","插图","表格","图示","公式"},SelectedIndex=0,Width=98,VerticalContentAlignment=VerticalAlignment.Center,
                    Foreground=SystemColors.ControlTextBrush,Margin=new Thickness(0,0,10,0)};
                AutomationProperties.SetName(type,"按类型筛选");
                bar.Children.Add(type);
                var search=IndexSearch("搜索图注、表头、公式、章节或行号");
                bar.Children.Add(search);
                var foot=new WrapPanel {Margin=new Thickness(0,9,0,0)};
                DockPanel.SetDock(foot,Dock.Bottom);
                panel.Children.Add(foot);
                var list=new ListBox {Background=win.Background,Foreground=win.Foreground,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                list.SetResourceReference(ItemsControl.ItemContainerStyleProperty,"SidebarItem");
                list.BorderBrush=ReaderApp.Palette["Border"];
                VirtualizingStackPanel.SetIsVirtualizing(list,true);
                VirtualizingStackPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
                ScrollViewer.SetCanContentScroll(list,true);
                AutomationProperties.SetName(list,"图表索引结果");
                ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
                var text=new FrameworkElementFactory(typeof(TextBlock));
                text.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
                text.SetValue(TextBlock.MarginProperty,new Thickness(8,5,8,5));
                text.SetBinding(TextBlock.TextProperty,new Binding());
                list.ItemTemplate=new DataTemplate {VisualTree=text};
                panel.Children.Add(list);
                ResearchIndex.Entry selected=null;
                var pending=new ResearchFilter();
                bool expand=false,enterAfterFilter=false;
                Action<bool> choose=delegate(bool inspect)
                {
                    if (pending.Pending || !list.IsEnabled) return;
                    selected=list.SelectedItem as ResearchIndex.Entry;
                    if (selected==null) return;
                    expand=inspect;
                    win.Close();
                };
                var inspectButton=TabAction("展开查看",delegate { choose(true); });
                var jump=TabAction("跳转原文",delegate { choose(false); });
                jump.SetResourceReference(StyleProperty,"PrimaryButton");
                foot.Children.Add(jump);
                foot.Children.Add(inspectButton);
                var hint=new TextBlock {Foreground=ReaderApp.Palette["Muted"],Margin=new Thickness(0,9,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
                DockPanel.SetDock(hint,Dock.Bottom);panel.Children.Add(hint);
                Action<int> copy=delegate(int format)
                {
                    var item=list.SelectedItem as ResearchIndex.Entry;
                    if (item==null || pending.Pending) return;
                    try
                    {
                        Clipboard.SetText(format==2?item.Reference:format==1?item.NumberedCaption:item.Number);
                        hint.Text=format==2?"已复制 Markdown 引用，可粘贴到本文。":format==1?"已复制编号和题注。":"已复制 "+item.Number;
                    }
                    catch (Exception ex) {hint.Text="无法复制。"+ex.Message;}
                };
                var number=TabAction("复制编号",delegate {copy(0);});
                var captionButton=TabAction("复制题注",delegate {copy(1);});
                var reference=TabAction("复制引用",delegate {copy(2);});
                reference.ToolTip="复制带本篇跳转目标的 Markdown 编号，按同类顺序定位";
                captionButton.ToolTip="复制当前编号与图片替代文字或表头";
                foot.Children.Add(number);foot.Children.Add(captionButton);foot.Children.Add(reference);
                Action buttons=delegate
                {
                    var item=list.IsEnabled?list.SelectedItem as ResearchIndex.Entry:null;
                    jump.IsEnabled=number.IsEnabled=reference.IsEnabled=item!=null;
                    inspectButton.IsEnabled=item!=null && item.Kind!="公式";
                    captionButton.IsEnabled=item!=null && item.NumberedCaption!=null;
                };
                list.SelectionChanged+=delegate {buttons();};
                Action filter=delegate
                {
                    string q=search.Text.Trim(),k=(string)type.SelectedItem;
                    enterAfterFilter=false;
                    bool defer=index.Entries.Count>2000 && q.Length!=0;
                    if (defer) {list.IsEnabled=false;buttons();hint.Text="正在筛选…";}
                    pending.Run(defer,t=>index.Filter(k,q,t),delegate(System.Collections.Generic.List<ResearchIndex.Entry> hits)
                    {
                        list.IsEnabled=true;
                        list.ItemsSource=hits;
                        if (hits.Count>0) {list.SelectedIndex=0;list.ScrollIntoView(hits[0]);}
                        buttons();
                        hint.Text=hits.Count==0?"没有匹配项":hits.Count+" / "+index.Entries.Count+" 项  ·  双击或回车定位";
                        if (enterAfterFilter && hits.Count!=0) choose(false);
                    },error=>hint.Text="筛选失败。"+error);
                };
                search.TextChanged+=delegate {filter();};
                type.SelectionChanged+=delegate {filter();};
                list.MouseDoubleClick+=delegate(object s, MouseButtonEventArgs e)
                {
                    if (ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject)!=null) choose(false);
                };
                win.PreviewKeyDown+=delegate(object s,KeyEventArgs e)
                {
                    if (e.Key==Key.Enter && (list.IsKeyboardFocusWithin || search.IsKeyboardFocusWithin))
                    {e.Handled=true;if (pending.Pending) enterAfterFilter=true;else choose(false);}
                    else if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
                    {e.Handled=true;search.Focus();search.SelectAll();}
                    else if (e.Key==Key.Down && search.IsKeyboardFocusWithin && list.IsEnabled && list.Items.Count>0)
                    {e.Handled=true;list.Focus();list.ScrollIntoView(list.SelectedItem);}
                };
                win.Loaded+=delegate {search.Focus();};
                filter();
                using (pending) win.ShowDialog();
                if (selected==null || windowClosed || generation!=documentGeneration || source.Text!=snapshot) return;
                if (!expand) { ReviewJump(selected.Line); return; }
                if (selected.Kind=="插图")
                {
                    var target=LinkPolicy.Resolve(selected.Href,currentPath==null?null:Path.GetDirectoryName(currentPath));
                    if (target.Kind==LinkKind.LocalFile && LinkPolicy.IsImagePath(target.Path) && File.Exists(target.Path))
                    {
                        if (source.Text!=lastMarkdownText) RenderNow(true);
                        ViewPicture(target.Path);
                    }
                    else { ReviewJump(selected.Line);SetStatus("仅可展开可读取的本地图片",true); }
                }
                else InspectResearchBlock(selected.Block);
            }
            catch (Exception ex) { ThemedDialog.Inform(Host,"无法显示索引",ex.Message,DialogIcon.Warning); }
            finally { reviewModalDepth--;ResumeExternalCheck(); }
        }

        private void InspectResearchBlock(Block block)
        {
            reviewModalDepth++;
            try
            {
                if (block.Kind==BlockKind.Table) ShowTable(block);
                else if (block.Kind==BlockKind.CodeBlock) ShowDiagram(block);
            }
            catch (Exception ex) { ThemedDialog.Inform(Host,"无法展开",ex.Message,DialogIcon.Warning); }
            finally { reviewModalDepth--;ResumeExternalCheck(); }
        }

        private void ShowTable(Block block)
        {
            Window win=null;
            using (var view=new ResearchTableView(new TableData(block),ext=>PublicationPath(win,"导出表格",ext)))
            {
                win=IndexWindow("表格查看器 · 第 "+(block.SourceLine+1)+" 行",1100,710,view);
                win.Loaded+=delegate {view.Search.Focus();};
                win.ShowDialog();
            }
        }

        private void ShowDiagram(Block block)
        {
            var graph=LocalDiagram.TryRender(block.RawText,false,0,0,ReaderApp.Palette.IsDark);
            if (graph==null) { ReviewJump(block.SourceLine);SetStatus("此图示尚不支持离线绘制，已定位到原文",true);return; }
            var panel=new DockPanel {Margin=new Thickness(12)};
            var win=IndexWindow("图示查看器",1000,740,panel);
            var zoom=new Slider {Minimum=.25,Maximum=5,Value=1,Width=200,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(zoom,"图示缩放");
            var bar=new WrapPanel {Margin=new Thickness(0,0,0,8)};
            DockPanel.SetDock(bar,Dock.Top);
            panel.Children.Add(bar);
            bar.Children.Add(zoom);
            bar.Children.Add(TabAction("100%",delegate {zoom.Value=1;}));
            var view=new ScrollViewer {Content=graph,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
            bar.Children.Add(TabAction("适应窗口",delegate
            {
                double factor=Math.Min(view.ViewportWidth/Math.Max(1,graph.ActualWidth),view.ViewportHeight/Math.Max(1,graph.ActualHeight));
                zoom.Value=Math.Min(5,Math.Max(.25,factor));
            }));
            var label=new TextBlock {Text="100%",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
            bar.Children.Add(label);
            zoom.ValueChanged+=delegate
            {
                graph.LayoutTransform=new ScaleTransform(zoom.Value,zoom.Value);
                label.Text=Math.Round(zoom.Value*100)+"%";
            };
            view.PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e)
            {
                if (Keyboard.Modifiers!=ModifierKeys.Control) return;
                zoom.Value=Math.Min(5,Math.Max(.25,zoom.Value*(e.Delta>0?1.15:1/1.15)));
                e.Handled=true;
            };
            panel.Children.Add(view);
            win.ShowDialog();
        }
    }
}
