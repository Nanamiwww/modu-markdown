using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CodexMarkdownReader.Rendering;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private void ShowBatchPublishing()
        {
            reviewModalDepth++;
            try
            {
                var panel=new DockPanel {Margin=new Thickness(18)};
                var win=IndexWindow("批量导出与合并",820,640,panel);
                win.MinHeight=Math.Min(win.Height,460);
                var paths=new ObservableCollection<string>();
                var actions=new WrapPanel {Margin=new Thickness(0,0,0,9)};
                DockPanel.SetDock(actions,Dock.Top);panel.Children.Add(actions);
                var list=new ListBox {ItemsSource=paths,Background=win.Background,Foreground=win.Foreground,
                    BorderBrush=ReaderApp.Palette["Border"],HorizontalContentAlignment=HorizontalAlignment.Stretch};
                list.SetResourceReference(ItemsControl.ItemContainerStyleProperty,"SidebarItem");
                AutomationProperties.SetName(list,"文稿处理顺序");
                VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
                var output=new StackPanel {Margin=new Thickness(0,10,0,0)};
                DockPanel.SetDock(output,Dock.Bottom);panel.Children.Add(output);
                var hint=new TextBlock {Foreground=ReaderApp.Palette["Muted"],TextWrapping=TextWrapping.Wrap};
                output.Children.Add(hint);
                var web=new CheckBox {Content="保留明确写入的网页与邮件链接",Foreground=win.Foreground,Margin=new Thickness(0,8,0,0)};
                output.Children.Add(web);
                var buttons=new WrapPanel {Margin=new Thickness(0,10,0,9)};
                output.Children.Add(buttons);
                var result=new TextBox { IsReadOnly=true,Height=94,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(8),
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,BorderBrush=ReaderApp.Palette["Border"],
                    Background=ReaderApp.Palette["Surface2"],Foreground=win.Foreground,Text="按列表顺序处理磁盘上的文稿，原文件不变。"};
                AutomationProperties.SetName(result,"逐项处理结果");
                output.Children.Add(result);
                panel.Children.Add(list);
                string last=null;
                var mode=new ComboBox {ItemsSource=new[]{"逐篇导出 PDF","逐篇导出 HTML","合并为 Markdown"},
                    SelectedIndex=0,Width=158,Height=30,VerticalContentAlignment=VerticalAlignment.Center,Foreground=SystemColors.ControlTextBrush,
                    Margin=new Thickness(0,0,8,3)};
                AutomationProperties.SetName(mode,"批量处理方式");buttons.Children.Add(mode);
                var start=TabAction("选择输出目录…",delegate { });
                start.SetResourceReference(StyleProperty,"PrimaryButton");buttons.Children.Add(start);
                var reveal=TabAction("显示结果文件",delegate {if (last!=null) RevealInExplorer(last);});
                reveal.IsEnabled=false;buttons.Children.Add(reveal);
                var count=new TextBlock {VerticalAlignment=VerticalAlignment.Center,Foreground=ReaderApp.Palette["Muted"],Margin=new Thickness(8,0,0,0)};
                Action<int> move=delegate(int offset)
                {
                    int from=list.SelectedIndex,to=from+offset;
                    if (from<0 || to<0 || to>=paths.Count) return;
                    paths.Move(from,to);list.SelectedIndex=to;list.ScrollIntoView(paths[to]);
                };
                var up=TabAction("上移",delegate {move(-1);});
                var down=TabAction("下移",delegate {move(1);});
                var remove=TabAction("移除",delegate
                {
                    int index=list.SelectedIndex;
                    if (index<0) return;
                    paths.RemoveAt(index);
                    list.SelectedIndex=Math.Min(index,paths.Count-1);
                });
                remove.ToolTip="从处理列表移除，保留磁盘文件";
                var clear=TabAction("清空",delegate {paths.Clear();});
                Action refresh=delegate
                {
                    int i=list.SelectedIndex;
                    up.IsEnabled=i>0;down.IsEnabled=i>=0 && i+1<paths.Count;
                    remove.IsEnabled=i>=0;clear.IsEnabled=paths.Count!=0;
                    count.Text=paths.Count+" 篇";
                    var format=(BatchFormat)mode.SelectedIndex;
                    start.Content=format==BatchFormat.Markdown?"另存合并文稿…":"选择输出目录…";
                    AutomationProperties.SetName(start,(string)start.Content);
                    start.IsEnabled=paths.Count>=(format==BatchFormat.Markdown?2:1);
                    web.Visibility=format==BatchFormat.Pdf?Visibility.Collapsed:Visibility.Visible;
                    hint.Text=format==BatchFormat.Markdown?
                        "至少选择两篇。省略 YAML 文头，按新位置换算本地相对链接。正文、裸网址和代码仍保留，无法安全保留的链接用 # 占位。":
                        "只内嵌文稿目录内的本地图片。已有同名文件自动加序号。"+
                        (format==BatchFormat.Pdf?"A4 纵向，保留页码，省略标题书签与页眉页脚。":"批次内的文稿链接指向新网页，其他本地链接仅保留文字。");
                };
                list.SelectionChanged+=delegate {refresh();};
                paths.CollectionChanged+=delegate {refresh();};
                mode.SelectionChanged+=delegate {refresh();};
                Action<IEnumerable<string>> add=delegate(IEnumerable<string> additions)
                {
                    var unique=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
                    int before=paths.Count;
                    foreach (string file in additions)
                        if (!String.IsNullOrEmpty(file) && LinkPolicy.IsMarkdownPath(file) && unique.Add(file)) paths.Add(file);
                    if (paths.Count>before) {list.SelectedIndex=before;list.ScrollIntoView(paths[before]);}
                    result.Text="本次加入 "+(paths.Count-before)+" 篇。仅读取磁盘文件，修改中的文稿请先保存。";
                };
                actions.Children.Add(TabAction("添加文件…",delegate
                {
                    var choose=new OpenFileDialog {Title="添加文稿",Multiselect=true,CheckFileExists=true,
                        Filter="Markdown 和文本文件|*.md;*.markdown;*.mdown;*.mkd;*.mkdn;*.txt"};
                    if (LinkPolicy.IsOrdinaryPath(currentPath)) choose.InitialDirectory=Path.GetDirectoryName(currentPath);
                    if (choose.ShowDialog(win)==true) add(choose.FileNames);
                }));
                actions.Children.Add(TabAction("加入当前窗口",delegate
                {
                    var open=new List<string>();
                    foreach (var page in Host.tabs) if (page.currentPath!=null) open.Add(page.currentPath);
                    add(open);
                }));
                actions.Children.Add(up);actions.Children.Add(down);actions.Children.Add(remove);actions.Children.Add(clear);actions.Children.Add(count);
                start.Click+=delegate
                {
                    try
                    {
                        var files=new List<string>(paths);
                        var format=(BatchFormat)mode.SelectedIndex;
                        bool allowWeb=web.IsChecked==true;
                        string destination;
                        if (format==BatchFormat.Markdown)
                        {
                            var choose=new SaveFileDialog {Title="另存合并文稿",FileName="合并文稿.md",Filter="Markdown 文件|*.md",
                                AddExtension=true,DefaultExt=".md",OverwritePrompt=false};
                            if (choose.ShowDialog(win)!=true) return;
                            destination=choose.FileName;
                        }
                        else using (var choose=new Forms.FolderBrowserDialog {Description="选择输出目录。保留所有已有文件，同名自动加序号。"})
                        {
                            if (choose.ShowDialog(new FolderOwner(win))!=Forms.DialogResult.OK) return;
                            destination=choose.SelectedPath;
                        }
                        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var selected=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
                        foreach (var window in ReaderApp.MainWindows)
                            foreach (var page in window.Host.tabs)
                                if (page.currentPath!=null)
                                {
                                    if (page.IsDirty && selected.Contains(page.currentPath))
                                        throw new IOException(Path.GetFileName(page.currentPath)+" 有未保存的修改。请先保存或从列表中移除。");
                                    reserved.Add(page.currentPath);
                                }
                        BatchReport report;
                        using (var worker=new PublicationWorker())
                            report=worker.Run(win,"批量导出与合并",p=>BatchPublishing.Run(files,format,destination,allowWeb,p,reserved));
                        result.Text=report.Summary+Environment.NewLine+String.Join(Environment.NewLine,report.Details);
                        result.ScrollToHome();
                        last=report.LastFile;reveal.IsEnabled=last!=null;
                    }
                    catch (OperationCanceledException) {result.Text="已取消处理。";}
                    catch (Exception ex) {result.Text="无法完成处理。"+ex.Message;}
                };
                refresh();
                win.ShowDialog();
            }
            catch (Exception ex) {ThemedDialog.Inform(Host,"无法显示批量处理",ex.Message,DialogIcon.Warning);}
            finally {reviewModalDepth--;ResumeExternalCheck();}
        }
    }
}
