using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace CodexMarkdownReader.Rendering
{
    internal sealed partial class LocalDiagram
    {
        private sealed class GanttRow
        {
            internal FormattedText Text;
            internal DateTime Start, End;
            internal bool Section, Done, Active, Critical, Milestone;
            internal double Top, Height;
        }

        private static bool GanttDate(string input, string format, out DateTime result)
        {
            return DateTime.TryParseExact(input, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
        }

        private static DateTime AddDuration(DateTime start, string value, bool milestone)
        {
            var m = Regex.Match(value, @"^(\d{1,5})([dw])$");
            Require(m.Success);
            int days = Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value == "d" ? 1 : 7);
            Require(!milestone || days == 0);
            return start.AddDays(days);
        }

        private void Gantt(DrawingContext dc, List<string> lines)
        {
            var tasks = new Dictionary<string,GanttRow>(StringComparer.Ordinal);
            var rows = new List<GanttRow>();
            string format = "yyyy-MM-dd", axis = null;
            bool previousSet = false;
            FormattedText title = null;
            DateTime min = DateTime.MaxValue, max = DateTime.MinValue, previous = DateTime.MinValue;
            for (int i = 1; i < lines.Count; i++)
            {
                string row = lines[i];
                var command = Regex.Match(row, @"^(title|dateFormat|axisFormat|section)\s+(.+)$");
                if (command.Success)
                {
                    string value = command.Groups[2].Value.Trim();
                    switch (command.Groups[1].Value)
                    {
                        case "title": title = Label(value, 810, 19, Ink, true); break;
                        case "dateFormat":
                            Require(value == "YYYY-MM-DD" || value == "YYYY/MM/DD");
                            format = value == "YYYY-MM-DD" ? "yyyy-MM-dd" : "yyyy'/'MM'/'dd";
                            break;
                        case "axisFormat":
                            Require(value.Length <= 32 && value.Contains("%") && Regex.IsMatch(value, @"^(%[Yymdb]|[ .\-/年月日])+$"));
                            axis = value.Replace("/", "'/'").Replace("%Y", "yyyy").Replace("%y", "yy")
                                .Replace("%m", "MM").Replace("%d", "dd").Replace("%b", "MMM");
                            break;
                        case "section":
                            rows.Add(new GanttRow { Text = Label(value, 800, 15, Indigo, true), Section = true });
                            break;
                    }
                    continue;
                }
                int colon = row.IndexOf(':');
                Require(colon > 0);
                var task = new GanttRow { Text = Label(row.Substring(0, colon).Trim(), 194, 14, Ink) };
                string[] args = Array.ConvertAll(row.Substring(colon + 1).Split(','), s => s.Trim());
                int pos = 0;
                while (pos < args.Length)
                {
                    if (args[pos] == "done") task.Done = true;
                    else if (args[pos] == "active") task.Active = true;
                    else if (args[pos] == "crit") task.Critical = true;
                    else if (args[pos] == "milestone") task.Milestone = true;
                    else break;
                    ++pos;
                }
                Require(args.Length - pos >= 1 && args.Length - pos <= 3 && !(task.Done && task.Active));
                string id = null;
                DateTime when;
                if (args.Length - pos == 3 || args.Length - pos == 2 &&
                    !GanttDate(args[pos], format, out when) && !args[pos].StartsWith("after ", StringComparison.Ordinal))
                {
                    id = args[pos++];
                    Require(Regex.IsMatch(id, @"^[\p{L}\p{N}_\-]+$") && !tasks.ContainsKey(id));
                }
                task.Start = previous;
                Require(previousSet || args.Length - pos == 2);
                if (args.Length - pos == 2)
                {
                    string start = args[pos++];
                    if (start.StartsWith("after ", StringComparison.Ordinal))
                    {
                        task.Start = DateTime.MinValue;
                        foreach (string part in Regex.Split(start.Substring(6).Trim(), @"\s+"))
                        {
                            GanttRow dependency;
                            Require(tasks.TryGetValue(part, out dependency));
                            if (dependency.End > task.Start) task.Start = dependency.End;
                        }
                    }
                    else Require(GanttDate(start, format, out task.Start));
                }
                Require(args.Length - pos == 1);
                if (!GanttDate(args[pos], format, out task.End)) task.End = AddDuration(task.Start, args[pos], task.Milestone);
                Require(task.Milestone ? task.End == task.Start : task.End > task.Start);
                if (id != null) tasks.Add(id, task);
                previous = task.End;
                previousSet = true;
                if (task.Start < min) min = task.Start;
                if (task.End > max) max = task.End;
                rows.Add(task);
            }
            Require(min <= max && (max - min).TotalDays < 36525);
            double days = Math.Max(1, (max - min).TotalDays);
            if (axis == null) axis = days > 300 ? "yyyy-MM-dd" : "MM-dd";
            double y = title == null ? 20 : title.Height + 34;
            double top = y + 32;
            double bottom = top;
            foreach (var task in rows)
            {
                task.Top = bottom;
                task.Height = Math.Max(task.Section ? 34 : 40, task.Text.Height + 14);
                bottom += task.Height;
            }
            const double left = 244, length = 570;
            int ticks = min == max ? 0 : Math.Min((int)days, 7);
            double widest = 0;
            var labels = new List<FormattedText>();
            // Round-day ticks can be closer together than the average step. Measure each
            // adjacent pair, reducing tick density rather than overriding the chosen format.
            for (;;)
            {
                labels.Clear();
                double prior = Double.NegativeInfinity;
                bool fits = true;
                for (int n = 0; n <= ticks; n++)
                {
                    double day = ticks == 0 ? 0 : Math.Round(days * n / ticks);
                    var caption = Label(min.AddDays(day).ToString(axis, CultureInfo.InvariantCulture), 420, 12, Muted);
                    Require(caption.Height <= 25);
                    double x = left + length * day / days;
                    if (x - caption.Width / 2 < prior + 8) fits = false;
                    prior = x + caption.Width / 2;
                    widest = Math.Max(widest, caption.Width);
                    labels.Add(caption);
                }
                if (fits) break;
                Require(ticks > 1);
                ticks--;
            }
            Sheet(dc, left + length + Math.Max(60, widest / 2 + 12), bottom + 52);
            if (title != null) dc.DrawText(title, new Point(20, 16));
            for (int n = 0; n <= ticks; n++)
            {
                double day = ticks == 0 ? 0 : Math.Round(days * n / ticks);
                double x = left + length * (ticks == 0 ? .5 : day / days);
                Center(dc, labels[n], x, y + 10);
                dc.DrawLine(Stroke(Light, 1), new Point(x, top), new Point(x, bottom));
            }
            foreach (var task in rows)
            {
                double rowY = task.Top + task.Height / 2;
                if (task.Section) dc.DrawRectangle(Lavender, null, new Rect(12, task.Top, 850, task.Height));
                else
                {
                    dc.DrawLine(Stroke(Light, 0.7), new Point(15, task.Top), new Point(859, task.Top));
                    dc.DrawLine(Stroke(Light, 1), new Point(226, task.Top), new Point(226, task.Top + task.Height));
                    double x = left + length * (ticks == 0 ? .5 : (task.Start - min).TotalDays / days);
                    double bar = length * (task.End - task.Start).TotalDays / days;
                    Brush line = task.Critical ? Amber : task.Done ? DoneLine : Blue;
                    Brush fill = task.Done ? DoneFill : task.Active ? Blue : task.Critical ? Sand : Ice;
                    if (task.Milestone) Diamond(dc, x, rowY, 17, 17, Amber, Amber);
                    else
                    {
                        dc.DrawRoundedRectangle(fill, Stroke(line, task.Critical ? 2.4 : 1.2),
                            new Rect(x, rowY - 10, Math.Max(2, bar), 20), 4, 4);
                        string daysLabel = (task.End - task.Start).Days + " 天";
                        var label = Label(daysLabel, 92, 12, task.Active ? Paper : Ink, true);
                        if (bar > label.Width + 14) Center(dc, label, x + bar / 2, rowY);
                    }
                }
                dc.DrawText(task.Text, new Point(22, rowY - task.Text.Height / 2));
            }
            dc.DrawLine(Stroke(Light, 1), new Point(15, bottom), new Point(859, bottom));
            string[] captions = { "计划", "进行中", "完成", "关键任务", "里程碑" };
            Brush[] colors = { Ice, Blue, DoneFill, Sand, Amber };
            for (int i = 0; i < captions.Length; ++i)
            {
                double x = 235 + i * 111;
                if (i == 4) Diamond(dc, x + 7, bottom + 25, 13, 13, Amber, Amber);
                else dc.DrawRoundedRectangle(colors[i], Stroke(i == 2 ? DoneLine : i == 3 ? Amber : Blue, 1),
                    new Rect(x, bottom + 19, 15, 12), 3, 3);
                dc.DrawText(Label(captions[i], 90, 12, Ink), new Point(x + 23, bottom + 16));
            }
            dc.Pop();
        }
    }
}
