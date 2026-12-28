using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.Rendering;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        // Restrict WPF column creation to one group. DataGrid column virtualization
        // only limits visible cells, not the cost of creating thousands of columns.
        internal sealed class ResearchTableView : DockPanel, IDisposable
        {
            private const int PageSize=96;
            private readonly TableData model;
            private readonly ResearchFilter filter=new ResearchFilter();
            internal readonly DataGrid Grid=new DataGrid();
            internal readonly TextBox Search=IndexSearch("筛选行，支持所有列");
            internal readonly ComboBox Scope=new ComboBox();
            private readonly CheckBox freeze=new CheckBox();
            private readonly TextBlock status=new TextBlock(),range=new TextBlock();
            private readonly Button previous,next,copy,csv,excel;
            private readonly Func<string,ExportTarget> select;
            private readonly Style cell;
            private List<string[]> rows;
            private string applied="";
            private int appliedColumn=-1,first;
            internal bool Pending {get {return filter.Pending;}}

            internal ResearchTableView(TableData data,Func<string,ExportTarget> selectPath)
            {
                model=data;
                select=selectPath;
                rows=data.Rows;
                Margin=new Thickness(14);
                var bar=new DockPanel {Margin=new Thickness(0,0,0,7)};
                SetDock(bar,Dock.Top);Children.Add(bar);
                var options=new List<string>{"全部列"};
                for (int i=0;i<model.Header.Length;i++)
                {
                    string header=model.Header[i];
                    if (header.Length>96) header=header.Substring(0,Char.IsHighSurrogate(header[95])?95:96)+"…";
                    options.Add(TableWorkbook.ColumnName(i)+"  "+header);
                }
                Scope.ItemsPanel=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
                VirtualizingStackPanel.SetIsVirtualizing(Scope,true);
                VirtualizingStackPanel.SetVirtualizationMode(Scope,VirtualizationMode.Recycling);
                Scope.Width=128;Scope.Margin=new Thickness(0,0,8,0);
                Scope.Foreground=SystemColors.ControlTextBrush;
                Scope.VerticalContentAlignment=VerticalAlignment.Center;
                Scope.ItemsSource=options;Scope.SelectedIndex=0;
                Scope.ToolTip="选择筛选列，同时定位到这一列";
                AutomationProperties.SetName(Scope,"筛选列并定位");
                bar.Children.Add(Scope);
                var clear=TabAction("清空",delegate {Search.Clear();Search.Focus();});
                SetDock(clear,Dock.Right);bar.Children.Add(clear);
                Search.MinWidth=48;bar.Children.Add(Search);
                var actions=new WrapPanel { Margin=new Thickness(0,0,0,7) };
                SetDock(actions,Dock.Top);Children.Add(actions);
                freeze.Content="固定首列";freeze.IsEnabled=model.Header.Length>1;freeze.IsChecked=freeze.IsEnabled;
                freeze.VerticalAlignment=VerticalAlignment.Center;freeze.Foreground=ReaderApp.Palette["Text"];
                freeze.Margin=new Thickness(0,0,7,0);
                actions.Children.Add(freeze);
                copy=TabAction("复制到 Excel",CopyRows);
                copy.ToolTip="复制表头和筛选结果。需保留前导零时请导出 XLSX。";
                csv=TabAction("导出 CSV…",delegate { Export(true); });
                csv.ToolTip="UTF-8 逗号分隔，公式型文本前加单引号";
                excel=TabAction("导出 XLSX…",delegate { Export(false); });
                excel.ToolTip="导出表头及筛选结果，保留前导零，公式型内容按文字写入";
                excel.SetResourceReference(StyleProperty,"PrimaryButton");
                actions.Children.Add(copy);actions.Children.Add(csv);actions.Children.Add(excel);
                previous=TabAction("前一组列",delegate {ShowPage(first-PageSize);});
                next=TabAction("后一组列",delegate {ShowPage(first+PageSize);});
                range.VerticalAlignment=VerticalAlignment.Center;
                range.Foreground=ReaderApp.Palette["Muted"];
                if (model.Header.Length>PageSize)
                {
                    var pager=new StackPanel {Orientation=Orientation.Horizontal};
                    pager.Children.Add(previous);pager.Children.Add(range);pager.Children.Add(next);
                    actions.Children.Add(pager);
                }
                status.Foreground=ReaderApp.Palette["Muted"];
                status.Margin=new Thickness(0,8,0,0);
                status.TextTrimming=TextTrimming.CharacterEllipsis;
                status.SetBinding(ToolTipProperty,new Binding("Text"){Source=status});
                SetDock(status,Dock.Bottom);Children.Add(status);
                cell=ConfigureGrid();
                Children.Add(Grid);
                ShowPage(0);
                Apply(rows,"",-1);
                freeze.Click+=delegate {ShowPage(first);};
                Grid.SizeChanged+=delegate {LimitFrozenWidth();};
                Search.TextChanged+=delegate {Filter();};
                Scope.SelectionChanged+=delegate
                {
                    Scope.ToolTip=Scope.SelectedItem;
                    int selected=Scope.SelectedIndex-1;
                    if (selected>=0 && selected/PageSize*PageSize!=first) ShowPage(selected/PageSize*PageSize);
                    Filter();
                };
                PreviewKeyDown+=delegate(object sender,KeyEventArgs e)
                {
                    if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
                    { e.Handled=true;Search.Focus();Search.SelectAll(); }
                    else if (e.Key==Key.Down && Search.IsKeyboardFocusWithin && !Pending && rows.Count!=0)
                    { e.Handled=true; Grid.SelectedIndex=0;Grid.Focus();Grid.ScrollIntoView(rows[0]); }
                };
            }

            private Style ConfigureGrid()
            {
                Grid.IsReadOnly=true;Grid.AutoGenerateColumns=false;Grid.CanUserAddRows=false;Grid.CanUserDeleteRows=false;
                Grid.CanUserSortColumns=false;Grid.CanUserReorderColumns=false;Grid.EnableRowVirtualization=true;Grid.EnableColumnVirtualization=true;
                Grid.Background=Grid.RowBackground=ReaderApp.Palette["Surface"];
                Grid.AlternatingRowBackground=ReaderApp.Palette["Surface2"];Grid.Foreground=ReaderApp.Palette["Text"];
                Grid.BorderBrush=Grid.HorizontalGridLinesBrush=Grid.VerticalGridLinesBrush=ReaderApp.Palette["Border"];
                Grid.HeadersVisibility=DataGridHeadersVisibility.Column;Grid.ColumnHeaderHeight=36;Grid.RowHeight=32;
                Grid.ClipboardCopyMode=DataGridClipboardCopyMode.None;
                VirtualizingPanel.SetVirtualizationMode(Grid,VirtualizationMode.Recycling);
                AutomationProperties.SetName(Grid,"筛选结果");
                var head=new Style(typeof(DataGridColumnHeader));
                head.Setters.Add(new Setter(Control.BackgroundProperty,ReaderApp.Palette["TableHeaderBg"]));
                head.Setters.Add(new Setter(Control.ForegroundProperty,Grid.Foreground));
                head.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(9,4,9,4)));
                head.Setters.Add(new Setter(ToolTipProperty,new Binding("Content"){RelativeSource=RelativeSource.Self}));
                Grid.ColumnHeaderStyle=head;
                var style=new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(MarginProperty,new Thickness(9,0,9,0)));
                style.Setters.Add(new Setter(VerticalAlignmentProperty,VerticalAlignment.Center));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(ToolTipProperty,new Binding("Text"){RelativeSource=RelativeSource.Self}));
                return style;
            }

            private void AddColumn(int i)
            {
                Grid.Columns.Add(new DataGridTextColumn {Header=model.Header[i],Binding=new Binding("["+i+"]"){Mode=BindingMode.OneWay},
                    Width=new DataGridLength(Math.Min(280,model.ColumnWidth(i)*7.5+10)),MinWidth=64,ElementStyle=cell});
            }
            private void ShowPage(int start)
            {
                first=start;
                int end=Math.Min(model.Header.Length,first+PageSize);
                Grid.FrozenColumnCount=0;
                Grid.Columns.Clear();
                if (first!=0 && freeze.IsChecked==true) AddColumn(0);
                for (int i=first;i<end;i++) AddColumn(i);
                Grid.FrozenColumnCount=freeze.IsChecked==true?1:0;
                LimitFrozenWidth();
                previous.IsEnabled=first>0;next.IsEnabled=end<model.Header.Length;
                range.Text=(first+1)+"–"+end+" 列";
                if (rows.Count!=0 && Grid.IsLoaded) Grid.ScrollIntoView(rows[0],Grid.Columns[Grid.FrozenColumnCount]);
            }
            private void LimitFrozenWidth()
            {
                if (Grid.FrozenColumnCount!=0 && Grid.ActualWidth>0)
                    Grid.Columns[0].MaxWidth=Math.Max(64,Grid.ActualWidth*.45);
            }
            private void EnableActions(bool enabled)
            {
                copy.IsEnabled=csv.IsEnabled=excel.IsEnabled=enabled;
            }
            private void Filter()
            {
                string key=Search.Text.Trim();
                int column=Scope.SelectedIndex-1;
                var candidates=column==appliedColumn && key.StartsWith(applied,StringComparison.OrdinalIgnoreCase)?rows:model.Rows;
                bool deferred=model.Large && key.Length!=0;
                if (deferred)
                {
                    status.Text="正在筛选…";
                    EnableActions(false);
                }
                filter.Run(deferred,t=>model.Filter(key,column,candidates,t),matches=>Apply(matches,key,column),
                    error=>status.Text="筛选失败，请调整条件。"+error);
            }
            private void Apply(List<string[]> matches,string key,int column)
            {
                rows=matches;applied=key;appliedColumn=column;
                Grid.ItemsSource=rows;
                if (rows.Count>0 && Grid.IsLoaded)
                {
                    int local=column-first+(first!=0 && freeze.IsChecked==true?1:0);
                    if (column>=first && local<Grid.Columns.Count) Grid.ScrollIntoView(rows[0],Grid.Columns[local]);
                    else Grid.ScrollIntoView(rows[0]);
                }
                EnableActions(true);
                status.Text=rows.Count+" / "+model.Rows.Count+" 行  ·  "+model.Header.Length+" 列    复制和导出包含表头及筛选结果的全部列。";
            }
            private void CopyRows()
            {
                try
                {
                    var snapshot=rows;
                    string text;
                    if (model.Large)
                        using (var worker=new PublicationWorker())
                            text=worker.Run(Window.GetWindow(this),"准备复制",p=>model.Delimited(snapshot,'\t',p));
                    else text=model.Delimited(snapshot,'\t');
                    Clipboard.SetText(text);
                    status.Text="已复制表头与 "+snapshot.Count+" 行数据。公式型文本前已加单引号。";
                }
                catch (OperationCanceledException) {status.Text="已取消复制。";}
                catch (Exception ex) {status.Text="无法复制。"+ex.Message;}
            }
            private void Export(bool asCsv)
            {
                try
                {
                    var snapshot=rows;
                    var target=select(asCsv?"csv":"xlsx");
                    if (target==null) return;
                    using (var worker=new PublicationWorker()) worker.Run(Window.GetWindow(this),"导出表格",delegate(ExportProgress p)
                    {
                        p.Target=target;
                        TableWorkbook.Save(target.Destination,model,snapshot,p,asCsv);
                        return true;
                    });
                    status.Text="已导出 "+snapshot.Count+" 行到 "+Path.GetFileName(target.Destination);
                }
                catch (OperationCanceledException) {status.Text="已取消，原文件保留。";}
                catch (Exception ex) {status.Text="无法导出。"+ex.Message;}
            }
            public void Dispose() {filter.Dispose();}
        }
    }
}
