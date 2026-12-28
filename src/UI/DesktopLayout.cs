using System;
using System.Windows;
using System.Windows.Interop;

namespace CodexMarkdownReader.UI
{
    internal static class DesktopLayout
    {
        // Screen returns physical pixels. Use the owner's transform rather than the
        // primary monitor's system DPI on a mixed-scale desktop.
        internal static Rect WorkArea(Window owner)
        {
            if (owner != null)
            {
                try
                {
                    var source = PresentationSource.FromVisual(owner);
                    IntPtr handle = new WindowInteropHelper(owner).Handle;
                    if (handle != IntPtr.Zero && source != null && source.CompositionTarget != null)
                    {
                        var bounds = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                        var scale = source.CompositionTarget.TransformFromDevice;
                        return new Rect(scale.Transform(new Point(bounds.Left, bounds.Top)),
                            scale.Transform(new Point(bounds.Right, bounds.Bottom)));
                    }
                }
                catch (InvalidOperationException) { }
            }
            return SystemParameters.WorkArea;
        }

        internal static void Register()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(delegate(object sender, RoutedEventArgs args)
                {
                    var dialog = sender as Window;
                    if (dialog == null || dialog.Owner == null || dialog is MainWindow ||
                        !Object.ReferenceEquals(args.OriginalSource, sender)) return;
                    Rect area = WorkArea(dialog.Owner);
                    dialog.MinWidth = Math.Min(dialog.MinWidth, area.Width);
                    dialog.MinHeight = Math.Min(dialog.MinHeight, area.Height);
                    dialog.MaxWidth = Math.Min(dialog.MaxWidth, area.Width);
                    dialog.MaxHeight = Math.Min(dialog.MaxHeight, area.Height);
                }));
        }
    }
}
