using System.Linq;
using Avalonia.Controls;
using PostIt.ViewModels.Chat;
namespace PostIt.Views.Chat;
public partial class ChatPage : ContentPage
{

    public ChatPage()
    {
        InitializeComponent();
    }

    private void PresentMembersSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (DataContext is ChatViewModel chat && sender is ListBox list)
            chat.SetSelectedUsers(list.SelectedItems?.Cast<string>() ?? []);
    }
}
