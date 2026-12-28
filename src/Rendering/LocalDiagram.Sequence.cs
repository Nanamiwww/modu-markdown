using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace CodexMarkdownReader.Rendering
{
    internal sealed partial class LocalDiagram
    {
        private sealed class Participant
        {
            internal string Name;
            internal bool Actor;
            internal FormattedText Label;
            internal double X;
            internal readonly Stack<double> Active = new Stack<double>();
        }

        private sealed class SeqRow
        {
            internal string Kind, Symbol, Activation;
            internal Participant From, To;
            internal FormattedText Text;
            internal double Top, Bottom;
            internal int Depth;
            internal SeqRow Close;
        }

        private static Participant GetParticipant(string id, List<Participant> people, Dictionary<string,Participant> lookup)
        {
            id = id.Trim();
            Require(Regex.IsMatch(id, @"^[\p{L}\p{N}_\-\.]+$") && !id.EndsWith("-", StringComparison.Ordinal));
            Participant p;
            if (!lookup.TryGetValue(id, out p))
            {
                Require(people.Count < 16);
                p = new Participant { Name = id };
                people.Add(p);
                lookup.Add(id, p);
            }
            return p;
        }

        private void Sequence(DrawingContext dc, List<string> lines)
        {
            var people = new List<Participant>();
            var lookup = new Dictionary<string, Participant>();
            var messages = new List<SeqRow>();
            var groups = new Stack<SeqRow>();
            bool number = false, sideNote = false, actors = false;
            int serial = 0, depth = 0;
            for (int i = 1; i < lines.Count; ++i)
            {
                string row = lines[i];
                if (row == "autonumber") { number = true; continue; }
                Match m = Regex.Match(row, @"^(participant|actor)\s+(\S+)(?:\s+as\s+(.+))?$");
                if (m.Success)
                {
                    var person = GetParticipant(m.Groups[2].Value, people, lookup);
                    if (m.Groups[3].Success) person.Name = m.Groups[3].Value;
                    person.Actor = m.Groups[1].Value == "actor";
                    if (person.Actor) actors = true;
                    continue;
                }
                var item = new SeqRow { Depth = groups.Count };
                messages.Add(item);
                m = Regex.Match(row, @"^(activate|deactivate)\s+(\S+)$");
                if (m.Success)
                {
                    item.Kind = m.Groups[1].Value;
                    item.From = item.To = GetParticipant(m.Groups[2].Value, people, lookup);
                    continue;
                }
                m = Regex.Match(row, @"^(loop|alt|opt|par|else|and|critical|break)(?:\s+(.+))?$");
                if (m.Success)
                {
                    string kind = m.Groups[1].Value;
                    if (kind == "else" || kind == "and")
                    {
                        Require(groups.Count > 0 && groups.Peek().Symbol == (kind == "else" ? "alt" : "par"));
                        item.Kind = "divide";
                        item.Depth--;
                    }
                    else
                    {
                        item.Kind = "group";
                        item.Symbol = kind;
                        groups.Push(item);
                        depth = Math.Max(depth, groups.Count);
                        Require(depth <= 6);
                    }
                    item.Text = Label(kind + "   " + CleanFlowText(m.Groups[2].Value), 180, 13, Blue, true);
                    continue;
                }
                if (row == "end")
                {
                    Require(groups.Count > 0);
                    item.Kind = "end";
                    groups.Pop().Close = item;
                    continue;
                }
                m = Regex.Match(row, @"^Note\s+(over|left of|right of)\s+([^:]+):\s*(.+)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string[] ids = m.Groups[2].Value.Split(',');
                    item.Kind = "note";
                    item.Symbol = m.Groups[1].Value.ToLowerInvariant();
                    Require(ids.Length == 1 || ids.Length == 2 && item.Symbol == "over");
                    if (item.Symbol != "over") sideNote = true;
                    item.From = GetParticipant(ids[0], people, lookup);
                    item.To = GetParticipant(ids[ids.Length - 1], people, lookup);
                    item.Text = Label(CleanFlowText(m.Groups[3].Value), 146, 13, Ink);
                    continue;
                }
                m = Regex.Match(row, @"^([\p{L}\p{N}_.\-]+?)\s*(--?>>?)([+\-]?)\s*([\p{L}\p{N}_.\-]+)\s*:\s*(.+)$");
                Require(m.Success);
                item.Kind = "message";
                item.From = GetParticipant(m.Groups[1].Value, people, lookup);
                item.To = GetParticipant(m.Groups[4].Value, people, lookup);
                item.Symbol = m.Groups[2].Value;
                item.Activation = m.Groups[3].Value;
                if (item.From == item.To) sideNote = true;
                item.Text = Label((number ? (++serial).ToString() + ".  " : "") + CleanFlowText(m.Groups[5].Value), 164, 14, Ink);
            }
            Require(people.Count > 0 && messages.Count > 0 && groups.Count == 0);
            double left = (sideNote ? 205 : 112) + depth * 10;
            double width = 2 * left + 206 * (people.Count - 1);
            double header = 43;
            for (int i = 0; i < people.Count; ++i)
            {
                var p = people[i];
                p.Label = Label(CleanFlowText(p.Name), 150, 15, Indigo, true);
                p.X = left + 206 * i;
                header = Math.Max(header, p.Label.Height + 19);
            }
            double top = actors ? 60 : 20;
            double y = top + header + 12;
            foreach (var item in messages)
            {
                item.Top = y;
                y += item.Text == null ? 13 : item.Text.Height +
                    (item.Kind == "message" ? (item.From == item.To ? 54 : 34) : item.Kind == "note" ? 32 : 19);
                item.Bottom = y;
            }
            Sheet(dc, width, y + 24);
            foreach (var p in people)
            {
                dc.DrawLine(Stroke(Muted, 1, true), new Point(p.X, top + header), new Point(p.X, y + 6));
                dc.DrawRoundedRectangle(Lavender, Stroke(Indigo), new Rect(p.X - 88, top, 176, header), 7, 7);
                Center(dc, p.Label, p.X, top + header / 2);
                if (p.Actor)
                {
                    dc.DrawEllipse(Lavender, Stroke(Indigo), new Point(p.X, 21), 7, 7);
                    dc.DrawLine(Stroke(Indigo), new Point(p.X, 28), new Point(p.X, 41));
                    dc.DrawLine(Stroke(Indigo), new Point(p.X - 10, 33), new Point(p.X + 10, 33));
                    Poly(dc, null, Stroke(Indigo), new Point(p.X - 9, 52), new Point(p.X, 41), new Point(p.X + 9, 52));
                }
            }
            var bars = new List<Rect>();
            foreach (var item in messages)
            {
                double at = item.Bottom - 16;
                if (item.Kind == "activate" || item.Activation == "+")
                {
                    Require(item.To.Active.Count < 8);
                    item.To.Active.Push(at);
                }
                if (item.Kind == "deactivate" || item.Activation == "-")
                {
                    Require(item.From.Active.Count > 0);
                    double start = item.From.Active.Pop();
                    bars.Add(new Rect(item.From.X - 5 + 5 * item.From.Active.Count, start, 10, at - start));
                }
            }
            foreach (var person in people)
                while (person.Active.Count > 0)
                {
                    double start = person.Active.Pop();
                    bars.Add(new Rect(person.X - 5 + 5 * person.Active.Count, start, 10, y - start));
                }
            for (int i = bars.Count - 1; i >= 0; i--) dc.DrawRectangle(Ice, Stroke(Blue, 1), bars[i]);
            foreach (var item in messages)
            {
                double center = (item.Top + item.Bottom) / 2;
                if (item.Kind == "group" || item.Kind == "divide")
                {
                    double pad = 15 + 10 * item.Depth;
                    if (item.Kind == "group")
                        dc.DrawRoundedRectangle(null, Stroke(Blue, 1), new Rect(pad, item.Top, width - 2 * pad,
                            item.Close.Bottom - item.Top - 4), 6, 6);
                    else dc.DrawLine(Stroke(Blue, 1, true), new Point(pad, item.Top), new Point(width - pad, item.Top));
                    dc.DrawRoundedRectangle(Ice, null, new Rect(pad + 3, item.Top + 3, item.Text.Width + 16, item.Text.Height + 9), 4, 4);
                    dc.DrawText(item.Text, new Point(pad + 11, item.Top + 7));
                }
                else if (item.Kind == "note")
                {
                    double x = (item.From.X + item.To.X) / 2 + (item.Symbol == "over" ? 0 : item.Symbol == "left of" ? -102 : 102);
                    dc.DrawRoundedRectangle(Sand, Stroke(Amber, 1), new Rect(x - 85, center - item.Text.Height / 2 - 6,
                        170, item.Text.Height + 12), 5, 5);
                    Center(dc, item.Text, x, center);
                }
                else if (item.Kind == "message")
                {
                    double a = item.From.X, b = item.To.X, rowY = item.Bottom - 16;
                    Pen pen = Stroke(Blue, 1.6, item.Symbol.StartsWith("--", StringComparison.Ordinal));
                    bool self = item.From == item.To;
                    double sign = b > a ? 1 : -1;
                    var start = new Point(a + 5 * sign, rowY);
                    var end = new Point(b - 6 * sign, rowY);
                    if (self)
                    {
                        start = new Point(a + 60, rowY);
                        Poly(dc, null, pen, new Point(a + 5, rowY - 20), new Point(a + 60, rowY - 20), start, end);
                    }
                    else dc.DrawLine(pen, start, end);
                    Arrow(dc, start, end, Blue, !item.Symbol.EndsWith(">>", StringComparison.Ordinal));
                    double textX = self ? a + 94 : (a + b) / 2;
                    double textY = item.Top + item.Text.Height / 2 + 8;
                    dc.DrawRectangle(Paper, null, new Rect(textX - item.Text.Width / 2 - 3,
                        textY - item.Text.Height / 2, item.Text.Width + 6, item.Text.Height));
                    Center(dc, item.Text, textX, textY);
                }
            }
            dc.Pop();
        }
    }
}
