using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace CodexMarkdownReader.UI
{
    // Rebind the main window's commands before dispatch. Pane-specific editing,
    // IME, library, review and system accelerators stay with their original owners.
    internal sealed class ShortcutSet
    {
        internal sealed class Command
        {
            internal readonly string Label, Default;
            internal readonly Key Key;
            internal readonly ModifierKeys Modifiers;
            internal Command(string label, Key key, ModifierKeys modifiers = ModifierKeys.Control)
            {
                Label = label;
                Key = key;
                Modifiers = modifiers;
                Default = Gesture(key, modifiers);
            }
        }

        private const ModifierKeys Shift = ModifierKeys.Control | ModifierKeys.Shift;
        private const ModifierKeys Alt = ModifierKeys.Control | ModifierKeys.Alt;
        internal static readonly Command[] Commands =
        {
            new Command("打开文件", Key.O), new Command("新建文档", Key.N), new Command("新建窗口", Key.N, Shift),
            new Command("保存", Key.S), new Command("另存为", Key.S, Shift), new Command("版本历史与备份", Key.V, Alt),
            new Command("新建标签页", Key.T), new Command("关闭标签页", Key.W),
            new Command("查找", Key.F), new Command("查找与替换", Key.H),
            new Command("源码", Key.D1), new Command("分栏", Key.D2), new Command("预览", Key.D3),
            new Command("显示或隐藏侧栏", Key.O, Shift), new Command("切换主题", Key.L, Shift),
            new Command("沉浸阅读", Key.F11, ModifierKeys.None),
            new Command("并排阅读", Key.D, Alt), new Command("插图、表格与公式索引", Key.I, Alt),
            new Command("导出 HTML", Key.E, Shift), new Command("页面预览与导出 PDF", Key.P, Shift),
            new Command("打印", Key.P)
        };

        internal readonly string Original;
        private readonly Dictionary<string, string> assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<string> choices = BuildChoices();

        internal ShortcutSet(string stored)
        {
            Original = stored;
            if (String.IsNullOrEmpty(stored) || stored.Length > 2048) return;
            foreach (string line in stored.Split('\n'))
            {
                int index = line.IndexOf('=');
                string id = index <= 0 ? "" : line.Substring(0, index);
                string value = line.Substring(index + 1);
                if (Find(id) == null || !choices.Contains(value) || assigned.ContainsKey(id))
                { assigned.Clear(); return; }
                assigned[id] = value;
            }
            // Validate the complete map, including a swap of two defaults.
            var seen = new HashSet<string>();
            foreach (var command in Commands)
                if (!seen.Add(Display(command.Default))) { assigned.Clear(); return; }
        }

        private static Command Find(string id)
        {
            foreach (var command in Commands) if (command.Default == id) return command;
            return null;
        }

        private static HashSet<string> BuildChoices()
        {
            var result = new HashSet<string>();
            foreach (var command in Commands) result.Add(command.Default);
            foreach (ModifierKeys modifiers in new[] { ModifierKeys.Control, Shift, Alt })
            {
                for (Key key = Key.A; key <= Key.Z; key++)
                {
                    // Leave native text commands and AltGr combinations alone.
                    if (modifiers == Alt) continue;
                    if (key == Key.A || key == Key.C || key == Key.V || key == Key.X || key == Key.Y || key == Key.Z ||
                        key == Key.B || key == Key.I || key == Key.J || key == Key.K || key == Key.U ||
                        modifiers == Shift && (key == Key.F || key == Key.M)) continue;
                    result.Add(Gesture(key, modifiers));
                }
                for (Key key = Key.F1; key <= Key.F12; key++)
                    if (key != Key.F2 && key != Key.F4 && key != Key.F6 && key != Key.F7 && key != Key.F10)
                        result.Add(Gesture(key, modifiers));
            }
            return result;
        }

        internal static string Gesture(Key key, ModifierKeys modifiers)
        {
            if ((modifiers & ModifierKeys.Windows) != 0) return "";
            string suffix;
            if (key >= Key.D0 && key <= Key.D9) suffix = (key - Key.D0).ToString();
            else if (key >= Key.NumPad0 && key <= Key.NumPad9) suffix = (key - Key.NumPad0).ToString();
            else if (key >= Key.A && key <= Key.Z || key >= Key.F1 && key <= Key.F12) suffix = key.ToString();
            else return "";
            return ((modifiers & ModifierKeys.Control) != 0 ? "Ctrl+" : "") +
                   ((modifiers & ModifierKeys.Shift) != 0 ? "Shift+" : "") +
                   ((modifiers & ModifierKeys.Alt) != 0 ? "Alt+" : "") + suffix;
        }

        internal string Display(string gesture)
        {
            string custom;
            return !String.IsNullOrEmpty(gesture) && assigned.TryGetValue(gesture, out custom) ? custom : gesture;
        }

        internal bool Assign(string id, string value, out string error)
        {
            if (Find(id) == null || !choices.Contains(value))
            {
                error = "组合键不可用或已保留。请试用 Ctrl+Shift+字母 或 Ctrl+功能键。";
                return false;
            }
            foreach (var command in Commands)
                if (command.Default != id && Display(command.Default) == value)
                {
                    error = value + " 已分配给“" + command.Label + "”，请先更改该命令。";
                    return false;
                }
            if (value == id) assigned.Remove(id); else assigned[id] = value;
            error = null;
            return true;
        }

        // False consumes the old binding. Unrelated keys are passed through unchanged.
        internal bool Map(ref Key key, ref ModifierKeys modifiers)
        {
            if (assigned.Count == 0 || modifiers == ModifierKeys.None && key != Key.F11) return true;
            string value = Gesture(key, modifiers);
            if (value.Length == 0) return true;
            foreach (var pair in assigned)
                if (pair.Value == value)
                {
                    var command = Find(pair.Key);
                    key = command.Key;
                    modifiers = command.Modifiers;
                    return true;
                }
            return !assigned.ContainsKey(value);
        }

        internal string Serialize()
        {
            var lines = new List<string>();
            foreach (var command in Commands)
                if (assigned.ContainsKey(command.Default)) lines.Add(command.Default + "=" + Display(command.Default));
            return String.Join("\n", lines.ToArray());
        }
    }
}
