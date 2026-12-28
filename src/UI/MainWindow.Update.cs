namespace CodexMarkdownReader.UI
{
    public partial class MainWindow
    {
        private void ShowUpdates() { new UpdateWindow { Owner = Host }.ShowDialog(); }
    }
}
