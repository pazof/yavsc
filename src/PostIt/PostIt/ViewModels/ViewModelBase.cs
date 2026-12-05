using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PostIt.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
     /// <summary>
    /// Gets if the user can navigate to the next page
    /// </summary>
    public abstract bool CanNavigateNext { get; protected set; }

    /// <summary>
    /// Gets if the user can navigate to the previous page
    /// </summary>
    public abstract bool CanNavigatePrevious { get; protected set; }

    public async Task Push()
    {
        var app = App.Current as App;
        await app!.PushPageAsync(this);
    }

}
