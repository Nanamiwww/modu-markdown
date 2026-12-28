using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace CodexMarkdownReader.UI
{
    // Both browsers use a virtualized list of plain objects, so a large library does not
    // allocate a control per entry. The selected item is validated by its owning tab on return.
    internal sealed class ScienceListDialog<T> : Window where T : class
    {
        private readonly ListBox results = new ListBox();
        private readonly TextBox search = new TextBox();
        private readonly TextBox details = new TextBox();
        private readonly TextBlock count = new TextBlock();
        private readonly CheckBox toggle = new CheckBox();
        private readonly Button primary, secondary, additional, choices;
        private readonly ComboBox scope = new ComboBox();
        private readonly IList<T> sourceItems;
        private readonly Func<T, string> describe;
        private readonly Func<T, string, bool, bool> include;
        private Func<T, int, bool> inScope;
        private Func<T, bool> additionalEnabled;
        private Func<T, bool> choicesEnabled;
        private Func<T, ContextMenu> makeChoices;
        internal Func<T, bool> PrimaryEnabled, SecondaryEnabled;
        internal bool UsedSecondary { get; private set; }
        internal bool UsedAdditional { get; private set; }
        internal T Selected { get { return results.SelectedItem as T; } }
        internal static Func<ScienceListDialog<T>, bool?> TestResponder;

        internal bool? ShowBrowser()
        {
            if (TestResponder == null) return ShowDialog();
            RefreshResults();
            return TestResponder(this);
        }

        internal ScienceListDialog(Window owner, string title, string summary, string hint, string toggleLabel,
            string primaryText, string secondaryText, IList<T> entries, Func<T, string> describe,
            Func<T, string, bool, bool> include)
        {
            if (owner != null && owner.IsVisible) Owner = owner;
            this.sourceItems = entries;
            this.describe = describe;
            this.include = include;
            Title = title;
            ShowInTaskbar = false;
            WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            Rect area = DesktopLayout.WorkArea(Owner);
            Width = Math.Min(740, area.Width * .94);
            Height = Math.Min(570, area.Height * .92);
            MinWidth = Math.Min(Width, 490);
            MinHeight = Math.Min(Height, 380);
            Language = ReaderTypography.Language;
            FontFamily = ReaderTypography.Interface;
            FontSize = 13.5;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(ForegroundProperty, "Text");
            var panel = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
            Content = panel;
            var headline = new TextBlock {
                Text = summary, TextWrapping = TextWrapping.Wrap, MaxHeight = 64, ToolTip = summary,
                Margin = new Thickness(0, 0, 0, 10), FontSize = 15, FontWeight = FontWeights.SemiBold
            };
            DockPanel.SetDock(headline, Dock.Top);
            panel.Children.Add(headline);
            var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(tools, Dock.Top);
            panel.Children.Add(tools);
            toggle.Content = toggleLabel;
            if (String.IsNullOrEmpty(toggleLabel)) toggle.Visibility = Visibility.Collapsed;
            toggle.VerticalAlignment = VerticalAlignment.Center;
            toggle.Margin = new Thickness(14, 0, 0, 0);
            toggle.SetResourceReference(ForegroundProperty, "Text");
            DockPanel.SetDock(toggle, Dock.Right);
            tools.Children.Add(toggle);
            scope.Visibility = Visibility.Collapsed;
            scope.SetResourceReference(StyleProperty, "ChoiceBox");
            scope.Width = 168;
            scope.Margin = new Thickness(12, 0, 0, 0);
            scope.VerticalContentAlignment = VerticalAlignment.Center;
            VirtualizingStackPanel.SetIsVirtualizing(scope, true);
            VirtualizingStackPanel.SetVirtualizationMode(scope, VirtualizationMode.Recycling);
            scope.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            DockPanel.SetDock(scope, Dock.Right);
            tools.Children.Add(scope);
            var label = new TextBlock { Text = "筛选", Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left);
            tools.Children.Add(label);
            search.SetResourceReference(StyleProperty, "InputBox");
            search.ToolTip = hint;
            AutomationProperties.SetName(search, hint);
            tools.Children.Add(search);
            var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(actions);
            primary = ButtonFor(primaryText, "PrimaryButton");
            primary.IsDefault = true;
            primary.Click += delegate { Accept(false); };
            actions.Children.Add(primary);
            secondary = ButtonFor(secondaryText, "TextButton");
            secondary.Click += delegate { Accept(true); };
            actions.Children.Add(secondary);
            additional = ButtonFor("", "TextButton");
            additional.Visibility = Visibility.Collapsed;
            actions.Children.Add(additional);
            choices = ButtonFor("", "TextButton");
            choices.Visibility = Visibility.Collapsed;
            actions.Children.Add(choices);
            var cancel = ButtonFor("关闭", "GhostButton");
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            actions.Children.Add(count);
            details.Height = 98;
            details.Margin = new Thickness(0, 10, 0, 0);
            details.Padding = new Thickness(9, 6, 9, 6);
            details.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            details.IsReadOnly = true;
            details.TextWrapping = TextWrapping.Wrap;
            details.BorderThickness = new Thickness(0);
            details.SetResourceReference(BackgroundProperty, "Surface2");
            details.SetResourceReference(ForegroundProperty, "Text");
            AutomationProperties.SetName(details, "详细信息");
            DockPanel.SetDock(details, Dock.Bottom);
            panel.Children.Add(details);
            results.Background = Brushes.Transparent;
            results.SetResourceReference(BorderBrushProperty, "Border");
            results.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SidebarItem");
            results.BorderThickness = new Thickness(1);
            var labelText = new FrameworkElementFactory(typeof(TextBlock));
            labelText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            labelText.SetBinding(TextBlock.TextProperty, new Binding());
            results.ItemTemplate = new DataTemplate { VisualTree = labelText };
            ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(results, true);
            VirtualizingStackPanel.SetIsVirtualizing(results, true);
            VirtualizingStackPanel.SetVirtualizationMode(results, VirtualizationMode.Recycling);
            AutomationProperties.SetName(results, title);
            panel.Children.Add(results);

            results.SelectionChanged += delegate { UpdateDetails(); };
            results.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                var item = e.OriginalSource as DependencyObject;
                if (item != null && ItemsControl.ContainerFromElement(results, item) is ListBoxItem) Accept(false);
            };
            search.TextChanged += delegate { RefreshResults(); };
            search.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Down || results.Items.Count == 0) return;
                results.Focus();
                if (results.SelectedIndex < 0) results.SelectedIndex = 0;
                results.ScrollIntoView(results.SelectedItem);
                e.Handled = true;
            };
            toggle.Click += delegate { RefreshResults(); };
            Loaded += delegate { RefreshResults(); search.Focus(); };
        }

        internal void SetScope(string label, IList<string> choices, Func<T, int, bool> matches, int initial = 0)
        {
            inScope = matches;
            AutomationProperties.SetName(scope, label);
            scope.ItemsSource = choices;
            scope.SelectedIndex = initial;
            scope.ToolTip = choices[initial];
            scope.Visibility = Visibility.Visible;
            scope.SelectionChanged += delegate { scope.ToolTip = scope.SelectedItem; RefreshResults(); };
        }

        // An in-place action such as zoom leaves the browser and its filters intact.
        // A null action returns the selection so the owner can handle it after closing.
        internal void SetAdditional(string label, Func<T, bool> enabled, Action<T> action)
        {
            additionalEnabled = enabled;
            additional.Content = label;
            additional.Visibility = Visibility.Visible;
            additional.Click += delegate
            {
                if (Selected == null || !additional.IsEnabled) return;
                if (action != null) action(Selected);
                else { UsedAdditional = true; DialogResult = true; }
            };
        }

        internal void SetChoiceMenu(string label, Func<T, bool> enabled, Func<T, ContextMenu> build)
        {
            choicesEnabled = enabled;
            makeChoices = build;
            choices.Content = label + " ▾";
            AutomationProperties.SetName(choices, label);
            AutomationProperties.SetAutomationId(choices, "ScienceChoiceMenu");
            choices.Visibility = Visibility.Visible;
            MinWidth = Math.Min(Width, 610);
            choices.Click += delegate
            {
                if (!choices.IsEnabled || Selected == null) return;
                var menu = makeChoices(Selected);
                menu.PlacementTarget = choices;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                choices.ContextMenu = menu;
                if (TestResponder == null) menu.IsOpen = true;
            };
        }

        private static Button ButtonFor(string text, string style)
        {
            var button = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), MinWidth = 78 };
            button.SetResourceReference(StyleProperty, style);
            DockPanel.SetDock(button, Dock.Right);
            return button;
        }

        private void Accept(bool secondaryAction)
        {
            if (Selected == null || !(secondaryAction ? secondary : primary).IsEnabled) return;
            UsedSecondary = secondaryAction;
            DialogResult = true;
        }

        private void RefreshResults()
        {
            string query = search.Text.Trim();
            var filtered = new List<T>();
            int selected = scope.SelectedIndex;
            bool checkedOnly = toggle.IsChecked == true;
            foreach (T value in sourceItems)
                if ((inScope == null || inScope(value, selected)) && include(value, query, checkedOnly)) filtered.Add(value);
            results.ItemsSource = filtered;
            if (filtered.Count != 0) results.SelectedIndex = 0;
            count.Text = filtered.Count == 0 ? "无结果" : filtered.Count + " / " + sourceItems.Count;
            UpdateDetails();
        }

        private void UpdateDetails()
        {
            primary.IsEnabled = Selected != null && (PrimaryEnabled == null || PrimaryEnabled(Selected));
            secondary.IsEnabled = Selected != null && (SecondaryEnabled == null || SecondaryEnabled(Selected));
            additional.IsEnabled = Selected != null && (additionalEnabled == null || additionalEnabled(Selected));
            choices.IsEnabled = Selected != null && choicesEnabled != null && choicesEnabled(Selected);
            choices.ContextMenu = null;
            details.Text = Selected == null ? "未找到匹配项，请调整筛选条件。" : describe(Selected);
            details.ScrollToHome();
        }
    }
}
