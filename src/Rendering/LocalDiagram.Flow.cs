using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace CodexMarkdownReader.Rendering
{
    internal sealed partial class LocalDiagram
    {
        private sealed class FlowNode
        {
            internal string Name, Shape;
            internal int Rank, Mark, Incoming;
            internal FormattedText Text;
            internal Point Center;
            internal double Width, Height;
            internal readonly List<FlowEdge> Out = new List<FlowEdge>();
        }

        private sealed class FlowEdge
        {
            internal FlowNode A, B;
            internal string Symbol;
            internal FormattedText Label;
            internal bool Back, Outside;
        }

        private static readonly Regex NodeId = new Regex(@"\G[\p{L}\p{N}_]+(?:-[\p{L}\p{N}_]+)*");

        // A terminator inside a quoted label, a nested shape or a pipe-delimited edge
        // belongs to that label. Unbalanced delimiters fall back to the source block.
        private static int FlowEnd(string row, int start, string token)
        {
            bool quoted = false, edge = false;
            var close = new Stack<char>();
            for (int i = start; i < row.Length; i++)
            {
                char c = row[i];
                if (c == '\\' && i + 1 < row.Length && row[i + 1] == '"') { i++; continue; }
                if (c == '"') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (close.Count == 0 && !edge && c == token[0] &&
                    String.CompareOrdinal(row, i, token, 0, token.Length) == 0) return i;
                if (c == '|' && close.Count == 0 && token == ";") { edge = !edge; continue; }
                if (edge) continue;
                if (c == '[' || c == '(' || c == '{') close.Push(c == '[' ? ']' : c == '(' ? ')' : '}');
                else if (c == ']' || c == ')' || c == '}') Require(close.Count > 0 && close.Pop() == c);
            }
            Require(!quoted && !edge && close.Count == 0 && token == ";");
            return row.Length;
        }

        private void Flow(DrawingContext dc, List<string> lines)
        {
            var rows = new List<string>();
            foreach (var line in lines)
            {
                int start = 0;
                while (start < line.Length)
                {
                    int end = FlowEnd(line, start, ";");
                    string part = line.Substring(start, end - start).Trim();
                    if (part.Length != 0) rows.Add(part);
                    start = end + 1;
                }
            }
            Require(rows.Count != 0);
            var header = Regex.Match(rows[0], @"^(?:flowchart|graph)\s+(TD|TB|LR|RL|BT)$");
            Require(header.Success);
            string direction = header.Groups[1].Value;
            bool horizontal = direction == "LR" || direction == "RL";
            double sign = direction == "RL" || direction == "BT" ? -1 : 1;
            var nodes = new List<FlowNode>();
            var lookup = new Dictionary<string,FlowNode>(StringComparer.Ordinal);
            var edges = new List<FlowEdge>();
            double edgeHeight = 0, edgeWidth = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                string row = rows[i];
                int pos = 0;
                var source = ParseNode(row, ref pos, nodes, lookup);
                while (pos < row.Length)
                {
                    string symbol = null, label = null;
                    foreach (string s in new[] { "-->", "---", "==>", "-.->" })
                        if (String.CompareOrdinal(row, pos, s, 0, s.Length) == 0) { symbol = s; pos += s.Length; break; }
                    if (symbol == null)
                    {
                        Require(String.CompareOrdinal(row, pos, "--", 0, 2) == 0);
                        int finish = FlowEnd(row, pos + 2, "-->");
                        Require(finish > pos + 2);
                        label = row.Substring(pos + 2, finish - pos - 2).Trim();
                        symbol = "-->";
                        pos = finish + 3;
                    }
                    SkipSpace(row, ref pos);
                    if (pos < row.Length && row[pos] == '|')
                    {
                        int end = FlowEnd(row, pos + 1, "|");
                        Require(end > pos + 1 && label == null);
                        label = row.Substring(pos + 1, end - pos - 1).Trim();
                        pos = end + 1;
                    }
                    var target = ParseNode(row, ref pos, nodes, lookup);
                    var edge = new FlowEdge { A = source, B = target, Symbol = symbol };
                    if (label != null)
                    {
                        edge.Label = Label(CleanFlowText(label), 108, 13, Ink);
                        edgeWidth = Math.Max(edgeWidth, edge.Label.Width);
                        edgeHeight = Math.Max(edgeHeight, edge.Label.Height);
                    }
                    source.Out.Add(edge);
                    edges.Add(edge);
                    Require(edges.Count <= 96);
                    source = target;
                }
            }
            Require(nodes.Count > 0);
            var ready = new Queue<FlowNode>();
            foreach (var node in nodes) if (node.Mark == 0) FindBackEdges(node);
            foreach (var edge in edges) if (!edge.Back) edge.B.Incoming++;
            foreach (var node in nodes) if (node.Incoming == 0) ready.Enqueue(node);
            while (ready.Count > 0)
            {
                var current = ready.Dequeue();
                foreach (var edge in current.Out)
                {
                    if (edge.Back) continue;
                    edge.B.Rank = Math.Max(edge.B.Rank, current.Rank + 1);
                    if (--edge.B.Incoming == 0) ready.Enqueue(edge.B);
                }
            }

            var layers = new List<List<FlowNode>>();
            double nodeWidth = 0, nodeHeight = 0;
            int widest = 0;
            foreach (var n in nodes)
            {
                while (layers.Count <= n.Rank) layers.Add(new List<FlowNode>());
                layers[n.Rank].Add(n);
                widest = Math.Max(widest, layers[n.Rank].Count);
                n.Text = Label(n.Name, 174, 15, Ink, true);
                n.Width = Math.Max(104, n.Text.Width + 36);
                n.Height = Math.Max(46, n.Text.Height + 23);
                if (n.Shape == "{")
                {
                    n.Width = Math.Max(136, n.Text.Width * 1.9 + 42);
                    n.Height = Math.Max(86, n.Text.Height * 2.1 + 26);
                }
                if (n.Shape == "((") n.Height = n.Width = Math.Max(70, Math.Max(n.Text.Width, n.Text.Height) * 1.45 + 25);
                nodeWidth = Math.Max(nodeWidth, n.Width);
                nodeHeight = Math.Max(nodeHeight, n.Height);
            }
            int lanes = 0;
            foreach (var e in edges)
            {
                e.Outside = e.Back || e.B.Rank != e.A.Rank + 1;
                if (e.Outside) lanes++;
            }
            double mainSize = horizontal ? nodeWidth : nodeHeight;
            double crossSize = horizontal ? nodeHeight : nodeWidth;
            double gap = horizontal ? Math.Max(76, edgeWidth + 40) : Math.Max(70, edgeHeight + 36);
            double laneGap = horizontal ? Math.Max(32, 2 * edgeHeight + 20 - nodeHeight) :
                Math.Max(32, 2 * edgeWidth + 22 - nodeWidth);
            double endPadding = lanes > 0 ? Math.Max(42, ((horizontal ? edgeWidth : edgeHeight) - mainSize) / 2 + 14) : 24;
            double mainLength = (mainSize + gap) * layers.Count - gap + endPadding * 2;
            double across = (crossSize + laneGap) * widest - laneGap + 48;
            double crossLength = across + (lanes > 0 ? lanes * 18 + (horizontal ? edgeHeight : edgeWidth) + 38 : 0);
            Sheet(dc, horizontal ? mainLength : crossLength, horizontal ? crossLength : mainLength);
            foreach (var layer in layers)
            {
                for (int n = 0; n < layer.Count; n++)
                {
                    var node = layer[n];
                    double axis = endPadding + mainSize / 2 + (mainSize + gap) * node.Rank;
                    if (sign < 0) axis = mainLength - axis;
                    double side = across / 2 + (n - (layer.Count - 1) / 2.0) * (crossSize + laneGap);
                    node.Center = horizontal ? new Point(axis, side) : new Point(side, axis);
                }
            }
            int lane = 0;
            foreach (var edge in edges)
            {
                Vector axis = horizontal ? new Vector(sign, 0) : new Vector(0, sign);
                Point a = edge.A.Center + axis * (horizontal ? edge.A.Width : edge.A.Height) / 2;
                Point b = edge.B.Center - axis * (horizontal ? edge.B.Width : edge.B.Height) / 2;
                var pen = Stroke(Muted, edge.Symbol == "==>" ? 3 : 1.5, edge.Symbol == "-.->");
                Point lead = edge.A.Center + axis * (mainSize / 2 + 17);
                Point tail = edge.B.Center - axis * (mainSize / 2 + 17);
                Point middle;
                if (edge.Outside)
                {
                    double track = across + 14 + lane++ * 18 + (horizontal ? edgeHeight : edgeWidth) / 2;
                    Point c = horizontal ? new Point(lead.X, track) : new Point(track, lead.Y);
                    Point d = horizontal ? new Point(tail.X, track) : new Point(track, tail.Y);
                    Poly(dc, null, pen, a, lead, c, d, tail, b);
                    middle = c + (d - c) / 2;
                }
                else
                {
                    Poly(dc, null, pen, a, lead, tail, b);
                    middle = lead + (tail - lead) / 2;
                }
                if (edge.Symbol != "---") Arrow(dc, tail, b, Muted);
                if (edge.Label != null)
                {
                    var label = edge.Label;
                    dc.DrawRoundedRectangle(Paper, Stroke(Light, 1), new Rect(middle.X - label.Width / 2 - 6,
                        middle.Y - label.Height / 2 - 2, label.Width + 12, label.Height + 4), 5, 5);
                    Center(dc, label, middle.X, middle.Y);
                }
            }
            foreach (var node in nodes)
            {
                double x = node.Center.X, y = node.Center.Y, w = node.Width, h = node.Height;
                if (node.Shape == "{") Diamond(dc, x, y, w, h, Sand, Amber);
                else if (node.Shape == "((") dc.DrawEllipse(Lavender, Stroke(Indigo), node.Center, w / 2, h / 2);
                else
                {
                    double radius = node.Shape == "([" ? h / 2 : node.Shape == "(" ? 14 : 4;
                    bool special = node.Shape == "([" || node.Shape == "(";
                    dc.DrawRoundedRectangle(special ? Lavender : Ice, Stroke(special ? Indigo : Blue),
                        new Rect(x - w / 2, y - h / 2, w, h), radius, radius);
                }
                Center(dc, node.Text, x, y);
            }
            dc.Pop();
        }

        private static void FindBackEdges(FlowNode node)
        {
            node.Mark = 1;
            foreach (var edge in node.Out)
            {
                if (edge.B.Mark == 1) edge.Back = true;
                else if (edge.B.Mark == 0) FindBackEdges(edge.B);
            }
            node.Mark = 2;
        }

        private static void SkipSpace(string row, ref int pos)
        {
            while (pos < row.Length && Char.IsWhiteSpace(row[pos])) pos++;
        }

        private static string CleanFlowText(string label)
        {
            label = label.Trim();
            if (label.Length > 1 && label[0] == '"' && label[label.Length - 1] == '"') label = label.Substring(1, label.Length - 2);
            return Regex.Replace(label.Replace("\\\"", "\""), @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        }

        private static FlowNode ParseNode(string row, ref int pos, List<FlowNode> nodes, Dictionary<string,FlowNode> lookup)
        {
            SkipSpace(row, ref pos);
            Match match = NodeId.Match(row, pos);
            Require(match.Success);
            string id = match.Value;
            Require(!Regex.IsMatch(id, @"^(?:end|subgraph|click|style|classDef|class|linkStyle|direction)$"));
            pos += match.Length;
            SkipSpace(row, ref pos);
            FlowNode node;
            if (!lookup.TryGetValue(id, out node))
            {
                Require(nodes.Count < 64);
                node = new FlowNode { Name = id };
                lookup.Add(id, node);
                nodes.Add(node);
            }
            if (pos < row.Length && "[({".IndexOf(row[pos]) >= 0)
            {
                string shape = row[pos++].ToString();
                if (shape == "(" && pos < row.Length && (row[pos] == '(' || row[pos] == '[')) shape += row[pos++];
                string close = shape == "(" ? ")" : shape == "{" ? "}" : shape == "((" ? "))" : shape == "([" ? "])" : "]";
                int end = FlowEnd(row, pos, close);
                Require(end > pos);
                node.Shape = shape;
                node.Name = CleanFlowText(row.Substring(pos, end - pos));
                pos = end + close.Length;
                SkipSpace(row, ref pos);
            }
            return node;
        }
    }
}
