using System.ComponentModel;
using System.IO;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PostIt.Views.Blogs;

public partial class Editor : ContentPage
{
    private ViewModels.Blogs.ArticleEditorViewModel? _observedViewModel;
    public Editor()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateHyperlinkCommand();
        AttachedToVisualTree += (_, _) => UpdateHyperlinkCommand();
        DetachedFromVisualTree += (_, _) =>
        {
            if (_observedViewModel is not null)
                _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _observedViewModel = null;
        };
        UpdateHyperlinkCommand();
       
    }


    private async void AddAttachment_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not ViewModels.Blogs.ArticleEditorViewModel vm)
            return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choisir des fichiers à joindre au billet",
            AllowMultiple = true,
        });

        if (files.Count == 0)
            return;

        var uploads = new System.Collections.Generic.List<Yavsc.Api.Client.BlogUploadFile>(files.Count);
        foreach (var file in files)
        {
            await using var stream = await file.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            uploads.Add(new Yavsc.Api.Client.BlogUploadFile(file.Name, memory.ToArray(), GetMimeType(file.Name)));
        }

        foreach (var upload in uploads)
            vm.DraftAttachments!.Add(upload);
    }
    

    private static string GetMimeType(string fileName)
    {
        var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".pdf" => "application/pdf",
            _ => "application/octet-stream"
        };
    }

 private void UpdateHyperlinkCommand()
    {
        if (_observedViewModel is not null)
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;

        _observedViewModel = DataContext as ViewModels.Blogs.ArticleEditorViewModel;
        if (_observedViewModel is not null)
            _observedViewModel.PropertyChanged += ViewModel_PropertyChanged;


        UpdateSaveButtonHighlight();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.Blogs.ArticleEditorViewModel.IsDraftModified))
            UpdateSaveButtonHighlight();
    }

    private void UpdateSaveButtonHighlight()
    {
        if (SaveButton is null)
            return;

        if (_observedViewModel?.IsDraftModified == true)
        {
            SaveButton.FontWeight = FontWeight.Bold;
            SaveButton.Background = new SolidColorBrush(Color.Parse("#FFF0C2"));
            SaveButton.Foreground = new SolidColorBrush(Color.Parse("#663C00"));
        }
        else
        {
            SaveButton.FontWeight = FontWeight.Normal;
            SaveButton.ClearValue(TemplatedControl.BackgroundProperty);
            SaveButton.ClearValue(TemplatedControl.ForegroundProperty);
        }
    }

}