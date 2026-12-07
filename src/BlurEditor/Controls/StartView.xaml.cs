using System.Windows;
using System.Windows.Controls;

namespace BlurEditor.Controls;

public partial class StartView : UserControl
{
    public StartView() => InitializeComponent();

    public event RoutedEventHandler? OpenRequested;
    public event RoutedEventHandler? ClearRecentRequested;
    public event EventHandler<string>? RecentRequested;

    public void SetRecentFiles(IReadOnlyList<string> paths)
    {
        RecentList.ItemsSource = paths.Select(path => new { Path = path, Name = Path.GetFileName(path), Folder = Path.GetDirectoryName(path) }).ToArray();
        EmptyRecents.Visibility = paths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearRecentButton.Visibility = paths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Choose_Click(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, e);
    private void ClearRecent_Click(object sender, RoutedEventArgs e) => ClearRecentRequested?.Invoke(this, e);

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) RecentRequested?.Invoke(this, path);
    }
}
