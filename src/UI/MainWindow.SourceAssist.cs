using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.UI
{
    public sealed partial class MainWindow
    {
        private SourceAssistSettings sourceAssist;
        private SourceSyntaxLayer sourceSyntax;
        private bool composingSource;
        private int suggestionRequest;
        private readonly List<SourcePair> sourcePairs = new List<SourcePair>();

        private sealed class SourcePair
        {
            internal int Open, Close;
            internal char Left, Right;
        }

        private void InstallSourceAssistance()
        {
            sourceAssist = SourceAssistSettings.For(settings);
            sourceSyntax = new SourceSyntaxLayer(this);
            sourcePanel.Children.Add(sourceSyntax);
            // Before the window's list and Tab handlers, so a visible suggestion takes
            // precedence. The native editor retains focus, selection, IME and undo.
            root.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!source.IsKeyboardFocusWithin || source.IsReadOnly || args.Handled) return;
                if (OwnsComposition(args.Key, Keyboard.Modifiers) || args.Key == Key.DeadCharProcessed || composingSource)
                {
                    DismissSourceSuggestions();
                    return;
                }
                if (SourceAssistKey(RealKey(args), Keyboard.Modifiers)) args.Handled = true;
            };
            // ContinueList has already had an opportunity to consume this key.
            source.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!args.Handled && args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
                    !composingSource && sourceAssist.Indent && !source.IsReadOnly && InsertSourceIndent()) args.Handled = true;
            };
            TextCompositionManager.AddPreviewTextInputStartHandler(source, delegate(object sender, TextCompositionEventArgs args)
            {
                composingSource = args.TextComposition.AutoComplete == TextCompositionAutoComplete.Off;
                if (composingSource) DismissSourceSuggestions();
            });
            TextCompositionManager.AddPreviewTextInputUpdateHandler(source, delegate
            {
                composingSource = true;
                DismissSourceSuggestions();
            });
            source.PreviewTextInput += SourceAssistInput;
            source.TextChanged += delegate(object sender, TextChangedEventArgs args)
            {
                DismissSourceSuggestions();
                TrackSourcePairs(args);
                sourceSyntax.InvalidateVisual();
            };
            source.SelectionChanged += delegate { DismissSourceSuggestions(); sourceSyntax.InvalidateVisual(); };
            source.LostKeyboardFocus += delegate { composingSource = false; suggestionRequest++; DismissSourceSuggestions(); };
            source.SizeChanged += delegate { DismissSourceSuggestions(); sourceSyntax.InvalidateVisual(); };
            source.Loaded += delegate { sourceSyntax.InvalidateVisual(); };
            source.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate
            {
                DismissSourceSuggestions();
                sourceSyntax.InvalidateVisual();
            }));
        }

        private MenuItem SourceAssistMenu()
        {
            var menu = Item("源码编辑辅助", null, null);
            menu.Items.Add(CheckItem("Markdown 语法高亮", null, sourceAssist.Syntax, delegate
            { sourceAssist.Syntax = !sourceAssist.Syntax; SaveSourceAssist(); }));
            menu.Items.Add(CheckItem("自动显示补全建议", null, sourceAssist.Suggest, delegate
            { sourceAssist.Suggest = !sourceAssist.Suggest; SaveSourceAssist(); }));
            menu.Items.Add(CheckItem("自动配对括号", null, sourceAssist.Pairs, delegate
            { sourceAssist.Pairs = !sourceAssist.Pairs; SaveSourceAssist(); }));
            menu.Items.Add(CheckItem("回车时自动缩进", null, sourceAssist.Indent, delegate
            { sourceAssist.Indent = !sourceAssist.Indent; SaveSourceAssist(); }));
            menu.Items.Add(new Separator());
            var complete = Item("显示补全建议", "Ctrl+J", delegate
            {
                if (viewMode == ViewMode.Preview) SetViewMode(ViewMode.Split);
                source.Focus();
                source.UpdateLayout();
                ShowSourceSuggestions(true);
            });
            complete.IsEnabled = !source.IsReadOnly && startPage.Visibility != Visibility.Visible;
            complete.ToolTip = @"在行首输入 / 插入模板，输入 \ 补全公式命令，输入 [@ 查找当前文献库。";
            menu.Items.Add(complete);
            return menu;
        }

        private void SaveSourceAssist()
        {
            if (!sourceAssist.Save()) SetStatus("编辑辅助设置仅在本次会话生效，未能写入设置目录。", true);
            foreach (MainWindow page in Host.tabs) page.RefreshSourceAssist();
            foreach (MainWindow window in ReaderApp.MainWindows)
                if (window.Host == window && window != Host && window.sourceAssist == sourceAssist)
                    foreach (MainWindow page in window.tabs) page.RefreshSourceAssist();
        }

        private void RefreshSourceAssist()
        {
            if (!sourceAssist.Pairs) sourcePairs.Clear();
            if (!sourceAssist.Suggest) DismissSourceSuggestions();
            if (sourceSyntax != null) sourceSyntax.InvalidateVisual();
        }

        private bool SourceAssistKey(Key key, ModifierKeys modifiers)
        {
            if (key == Key.J && modifiers == ModifierKeys.Control)
            {
                ShowSourceSuggestions(true);
                return true;
            }
            if (modifiers != ModifierKeys.None) return false;
            if (suggestions != null)
            {
                switch (key)
                {
                    case Key.Up: SelectSourceSuggestion(-1); return true;
                    case Key.Down: SelectSourceSuggestion(1); return true;
                    case Key.Tab:
                    case Key.Enter: return AcceptSourceSuggestion(suggestionIndex);
                    case Key.Escape: DismissSourceSuggestions(); return true;
                }
            }
            if (key == Key.Back && sourceAssist.Pairs && source.SelectionLength == 0)
            {
                var pair = TrackedCloser();
                if (pair != null && pair.Open + 1 == pair.Close)
                {
                    ChangeRange(pair.Open, 2, "", false);
                    return true;
                }
            }
            return false;
        }

        private void SourceAssistInput(object sender, TextCompositionEventArgs e)
        {
            bool composition = composingSource;
            composingSource = false;
            if (e.Handled || source.IsReadOnly || composition || String.IsNullOrEmpty(e.Text) || e.Text.Length != 1 ||
                (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
            char typed = e.Text[0];
            if (sourceAssist.Pairs && TrySourcePair(typed))
            {
                e.Handled = true;
                return;
            }
            if (!sourceAssist.Suggest || (!Char.IsLetterOrDigit(typed) && @"\/@._:+-".IndexOf(typed) < 0)) return;
            int request = ++suggestionRequest, generation = documentGeneration;
            int expected = source.SelectionStart + 1;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                if (windowClosed || !source.IsKeyboardFocusWithin || !sourceAssist.Suggest || generation != documentGeneration ||
                    request != suggestionRequest || composingSource || source.SelectionLength != 0 || source.CaretIndex != expected ||
                    expected > source.Text.Length || source.Text[expected - 1] != typed) return;
                ShowSourceSuggestions(false);
            }));
        }

        private SourcePair TrackedCloser()
        {
            int caret = source.CaretIndex;
            foreach (var pair in sourcePairs)
                if (pair.Close == caret && pair.Open >= 0 && pair.Open < caret && caret < source.Text.Length &&
                    source.Text[pair.Open] == pair.Left && source.Text[caret] == pair.Right) return pair;
            return null;
        }

        private bool TrySourcePair(char input)
        {
            int at = source.SelectionStart, count = source.SelectionLength;
            string text = source.Text;
            var pair = count == 0 ? TrackedCloser() : null;
            if (pair != null && input == pair.Right)
            {
                sourcePairs.Remove(pair);
                source.Select(at + 1, 0);
                return true;
            }
            const string open = "([{（【「《“‘", close = ")]}）】」》”’";
            int index = open.IndexOf(input);
            if (index < 0) return false;
            // Preserve literal escapes and LaTeX delimiters such as \( and \[.
            int slash = at;
            while (slash > 0 && text[slash - 1] == '\\') slash--;
            if (((at - slash) & 1) != 0) return false;
            if (count == 0 && at < text.Length && !Char.IsWhiteSpace(text[at]) &&
                close.IndexOf(text[at]) < 0 && "，。！？；：,.;:!?".IndexOf(text[at]) < 0) return false;
            char right = close[index];
            ChangeRange(at, count, input + source.SelectedText + right, false);
            source.Select(at + 1, count);
            if (sourcePairs.Count == 100) sourcePairs.RemoveAt(0);
            sourcePairs.Add(new SourcePair { Open = at, Close = at + count + 1, Left = input, Right = right });
            return true;
        }

        // Only skip or erase a closer this editor actually supplied. User-entered
        // brackets, pasted content and history restored by undo must remain untouched.
        private void TrackSourcePairs(TextChangedEventArgs args)
        {
            if (suppressChanges || args.UndoAction == UndoAction.Undo || args.UndoAction == UndoAction.Redo ||
                args.Changes.Count != 1)
            {
                sourcePairs.Clear();
                return;
            }
            foreach (var change in args.Changes)
            {
                int begin = change.Offset, end = begin + change.RemovedLength;
                int delta = change.AddedLength - change.RemovedLength;
                for (int i = sourcePairs.Count - 1; i >= 0; i--)
                {
                    var pair = sourcePairs[i];
                    if ((begin <= pair.Open && end > pair.Open) || (begin <= pair.Close && end > pair.Close))
                    { sourcePairs.RemoveAt(i); continue; }
                    if (begin <= pair.Open) pair.Open += delta;
                    if (begin <= pair.Close) pair.Close += delta;
                    if (pair.Open < 0 || pair.Close <= pair.Open || pair.Close >= source.Text.Length ||
                        source.Text[pair.Open] != pair.Left || source.Text[pair.Close] != pair.Right) sourcePairs.RemoveAt(i);
                }
            }
        }

        private bool InsertSourceIndent()
        {
            if (source.SelectionLength != 0) return false;
            int caret = source.CaretIndex;
            string text = source.Text;
            int start = LogicalLineStart(LogicalLineOf(caret)), stop = start;
            while (stop < caret && (text[stop] == ' ' || text[stop] == '\t')) stop++;
            char last = stop < caret ? text[caret - 1] : '\0';
            int opening = "([{".IndexOf(last);
            bool increase = opening >= 0 || last == ':' && InsideFence(text, start);
            if (start == stop && !increase) return false;
            string indent = text.Substring(start, stop - start);
            string next = "\r\n" + indent;
            if (increase) next += indent.IndexOf('\t') >= 0 ? "\t" : "    ";
            string tail = opening >= 0 && caret < text.Length && text[caret] == ")]}"[opening] ? "\r\n" + indent : "";
            ChangeRange(caret, 0, next + tail, false);
            if (tail.Length > 0) source.Select(caret + next.Length, 0);
            return true;
        }
    }
}
