using Avalonia.Controls;

namespace PostIt.Views.Video;

public partial class PodcastReplaysPage : ContentPage
{
    public PodcastReplaysPage() => InitializeComponent();

    private void PodcastSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ConfirmDelete.IsChecked = false;
        ConfirmDeleteOriginals.IsChecked = false;
    }
}
