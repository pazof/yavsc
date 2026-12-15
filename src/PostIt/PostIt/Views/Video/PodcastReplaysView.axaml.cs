using Avalonia.Controls;

namespace PostIt.Views.Video;

public partial class PodcastReplaysView : UserControl
{
    public PodcastReplaysView() => InitializeComponent();

    private void PodcastSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ConfirmDelete.IsChecked = false;
        ConfirmDeleteOriginals.IsChecked = false;
    }
}
