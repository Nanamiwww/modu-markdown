using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private sealed partial class LibraryExplorer
        {
            internal LibraryDocument Center;
            internal int SourceLine;
            internal Canvas Graph;
            internal Button Back, NextGroup;
            private Button previous;
            private TextBlock title, summary, pageNumber, properties;
            private WrapPanel tags;
            private readonly Stack<LibraryHit> trail = new Stack<LibraryHit>();
            private int group;
            private double nodeWidth;
            private const int PerSide = 3;
            private readonly List<LibraryDocument> incoming = new List<LibraryDocument>();
            private readonly List<LibraryDocument> outgoing = new List<LibraryDocument>();
            private readonly HashSet<LibraryDocument> reciprocal = new HashSet<LibraryDocument>();

            private FrameworkElement BuildGraph()
            {
                var stack = new StackPanel { Margin = new Thickness(16, 0, 8, 0) };
                var head = new DockPanel();
                stack.Children.Add(head);
                Back = TabAction("返回", delegate
                {
                    if (trail.Count == 0) return;
                    var last = trail.Pop();
                    Visit(last.Document, last.Line);
                });
                AutomationProperties.SetName(Back, "返回上一个关系图节点");
                DockPanel.SetDock(Back, Dock.Right);
                head.Children.Add(Back);
                title = Label("");
                title.FontWeight = FontWeights.SemiBold;
                title.FontSize = 15;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.Foreground = colors["Text"];
                head.Children.Add(title);
                summary = Label("");
                summary.Margin = new Thickness(0, 6, 0, 9);
                summary.TextWrapping = TextWrapping.Wrap;
                stack.Children.Add(summary);
                Graph = new Canvas { Height = 178, Background = colors["Surface2"], ClipToBounds = true };
                Graph.SizeChanged += delegate { if (Center != null) DrawGraph(); };
                AutomationProperties.SetName(Graph, "入链和出链关系图");
                AutomationProperties.SetAutomationId(Graph, "LibraryGraph");
                stack.Children.Add(Graph);
                var navigator = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 8) };
                previous = TabAction("上一组", delegate { group--; DrawGraph(); });
                NextGroup = TabAction("下一组", delegate { group++; DrawGraph(); });
                pageNumber = Label("");
                pageNumber.Margin = new Thickness(7, 0, 7, 0);
                navigator.Children.Add(previous);
                navigator.Children.Add(pageNumber);
                navigator.Children.Add(NextGroup);
                stack.Children.Add(navigator);
                tags = new WrapPanel();
                stack.Children.Add(tags);
                properties = Label("");
                properties.Margin = new Thickness(1, 6, 0, 0);
                properties.TextWrapping = TextWrapping.Wrap;
                properties.Foreground = colors["Text"];
                stack.Children.Add(properties);
                return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            }

            private void OpenSelected()
            {
                if (Center != null && job == null) open(Center, SourceLine);
            }

            private void SetGraphRoot(LibraryDocument doc, int line)
            {
                trail.Clear();
                Visit(doc, line);
            }

            private void Visit(LibraryDocument doc, int line)
            {
                Center = doc;
                SourceLine = line;
                group = 0;
                Back.IsEnabled = trail.Count > 0;
                Jump.IsEnabled = doc != null;
                Jump.Content = line < 0 ? "打开文档" : "定位第 " + (line + 1) + " 行";
                AutomationProperties.SetName(Jump, (string)Jump.Content);
                tags.Children.Clear();
                properties.Text = "";
                incoming.Clear();
                outgoing.Clear();
                reciprocal.Clear();
                title.ToolTip = null;
                if (doc == null)
                {
                    title.Text = "文档关系图";
                    summary.Text = job == null ? "没有匹配项，请调整检索条件。" : "正在检索…";
                    Graph.Children.Clear();
                    previous.IsEnabled = NextGroup.IsEnabled = false;
                    pageNumber.Text = "—";
                    return;
                }
                title.Text = doc.Relative;
                title.ToolTip = doc.FullPath;
                CollectNeighbors(index.Incoming, doc, incoming);
                CollectNeighbors(index.Outgoing, doc, outgoing);
                reciprocal.UnionWith(incoming);
                reciprocal.IntersectWith(outgoing);
                List<LibraryHit> problems;
                summary.Text = "入链 " + incoming.Count + " 篇   ·   出链 " + outgoing.Count + " 篇" +
                    (reciprocal.Count > 0 ? "   ·   双向 " + reciprocal.Count + " 篇" : "") +
                    (index.Problems.TryGetValue(doc.FullPath, out problems) ? "   ·   " + problems.Count + " 处链接待核对" : "") +
                    ((!doc.HasText || doc.Partial) ? "   ·   部分索引" : "");
                incoming.RemoveAll(reciprocal.Contains);
                DrawGraph();
                foreach (string tag in doc.Tags)
                {
                    string selected = tag;
                    var button = TabAction("#" + selected.Replace("_", "__"), delegate { Tag.SelectedItem = selected; });
                    button.ToolTip = "按标签 " + selected + " 筛选";
                    button.Foreground = colors["Accent"];
                    AutomationProperties.SetName(button, button.ToolTip.ToString());
                    tags.Children.Add(button);
                }
                var info = new StringBuilder();
                foreach (var property in doc.Properties)
                {
                    if (property.Key == "标签" || String.Equals(property.Key, "tag", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(property.Key, "tags", StringComparison.OrdinalIgnoreCase)) continue;
                    info.Append(property.Key).Append("   ").AppendLine(String.Join("、", property.Value));
                }
                info.Append("修改于 ").Append(doc.Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                if (problems != null)
                {
                    info.AppendLine().AppendLine();
                    for (int i = 0; i < Math.Min(5, problems.Count); i++)
                        info.Append("第 ").Append(problems[i].Line + 1).Append(" 行   ").Append(problems[i].Kind)
                            .Append("   ").AppendLine(LibraryDocument.Excerpt(problems[i].Context, 0, 100));
                    if (problems.Count > 5) info.Append("在“失效链接”中按路径筛选可查看其余项目。");
                }
                properties.Text = info.ToString();
            }

            private static void CollectNeighbors(Dictionary<string,List<LibraryHit>> map, LibraryDocument doc,
                List<LibraryDocument> output)
            {
                List<LibraryHit> hits;
                if (!map.TryGetValue(doc.FullPath, out hits)) return;
                var distinct = new HashSet<LibraryDocument>();
                foreach (var entry in hits) if (distinct.Add(entry.Document)) output.Add(entry.Document);
            }

            // A local directed graph with separate columns for incoming and outgoing links.
            // Never instantiate all nodes of a large collection on the dispatcher.
            private void DrawGraph()
            {
                int count = Math.Max(incoming.Count, outgoing.Count);
                int pages = Math.Max(1, (count + PerSide - 1) / PerSide);
                group = Math.Max(0, Math.Min(group, pages - 1));
                previous.IsEnabled = group > 0;
                NextGroup.IsEnabled = group + 1 < pages;
                pageNumber.Text = (group + 1) + " / " + pages;
                Graph.Children.Clear();
                double width = Graph.ActualWidth > 0 ? Graph.ActualWidth : 484;
                nodeWidth = Math.Max(34, (width - 60) / 3);
                DrawSide(incoming, true);
                DrawSide(outgoing, false);
                Node(Center, nodeWidth + 30, 72, true);
                if (count == 0)
                {
                    var empty = Label("本次索引未发现与其他文档的链接");
                    empty.Width = width;
                    empty.TextAlignment = TextAlignment.Center;
                    Canvas.SetTop(empty, 125);
                    Graph.Children.Add(empty);
                }
            }

            private void DrawSide(List<LibraryDocument> files, bool left)
            {
                int first = group * PerSide;
                int n = Math.Min(PerSide, files.Count - first);
                for (int i = 0; i < n; i++)
                {
                    double y = 89 + 55 * (i - (n - 1) / 2.0);
                    double join = 89 + (y - 89) * 0.2;
                    var origin = left ? new Point(6 + nodeWidth, y) : new Point(2 * nodeWidth + 30, join);
                    var end = left ? new Point(nodeWidth + 30, join) : new Point(2 * nodeWidth + 54, y);
                    Graph.Children.Add(new Line { X1 = origin.X, Y1 = origin.Y, X2 = end.X, Y2 = end.Y,
                        Stroke = colors["Accent"], StrokeThickness = 1.5, IsHitTestVisible = false });
                    Arrow(origin, end);
                    if (reciprocal.Contains(files[first + i])) Arrow(end, origin);
                    Node(files[first + i], left ? 6 : 2 * nodeWidth + 54, y - 17, false);
                }
            }

            private void Arrow(Point origin, Point end)
            {
                Vector direction = end - origin;
                direction.Normalize();
                Point tail = end - direction * 7;
                var normal = new Vector(-direction.Y, direction.X) * 3;
                Graph.Children.Add(new Polygon { Points = new PointCollection { end, tail + normal, tail - normal },
                    Fill = colors["Accent"], IsHitTestVisible = false });
            }

            private void Node(LibraryDocument file, double x, double y, bool center)
            {
                var button = TabAction(file.Name, delegate
                {
                    if (center) { OpenSelected(); return; }
                    trail.Push(new LibraryHit { Document = Center, Line = SourceLine });
                    Visit(file, -1);
                });
                button.Content = new TextBlock { Text = file.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center, Width = nodeWidth - 12 };
                button.ToolTip = file.Relative + (center ? "\n打开文档" : "\n查看此文档的链接");
                button.Tag = file;
                AutomationProperties.SetName(button, (center ? "打开文档 " : "切换关系图到 ") + file.Relative);
                button.Width = nodeWidth; button.Height = 34;
                button.Margin = new Thickness(0);
                button.Padding = new Thickness(3, 0, 3, 0);
                button.Background = center ? colors["AccentSoft"] : colors["Surface"];
                button.Foreground = center ? colors["Accent"] : colors["Text"];
                button.BorderBrush = center ? colors["Accent"] : colors["Border"];
                button.BorderThickness = new Thickness(1);
                Canvas.SetLeft(button, x);
                Canvas.SetTop(button, y);
                Graph.Children.Add(button);
            }
        }
    }
}
