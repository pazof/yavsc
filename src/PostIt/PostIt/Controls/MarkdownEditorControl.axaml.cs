using System;
using Avalonia;
using Avalonia.Controls;
using AvaloniaEdit.Document;
using LiveMarkdown.Avalonia;

namespace PostIt.Controls;

public partial class MarkdownEditorControl : UserControl
{
    public static readonly StyledProperty<string?> MarkdownTextProperty =
        AvaloniaProperty.Register<MarkdownEditorControl, string?>(nameof(MarkdownText));

    public static readonly StyledProperty<ObservableStringBuilder?> DocumentProperty =
        AvaloniaProperty.Register<MarkdownEditorControl, ObservableStringBuilder?>(nameof(Document));

    public static readonly StyledProperty<bool> IsPreviewVisibleProperty =
        AvaloniaProperty.Register<MarkdownEditorControl, bool>(nameof(IsPreviewVisible), false);

    public string? MarkdownText
    {
        get => GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public TextDocument AvaloniaEditText
    {
        get => Document is null ? new TextDocument() : new TextDocument(Document.ToString());
    }

    public ObservableStringBuilder? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public bool IsPreviewVisible
    {
        get => GetValue(IsPreviewVisibleProperty);
        set => SetValue(IsPreviewVisibleProperty, value);
    }

    public MarkdownEditorControl()
    {
        InitializeComponent();
        PropertyChanged += OnPropertyChanged;
    }


    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == MarkdownTextProperty)
        {
            var text = e.NewValue as string ?? string.Empty;
            if (Document is null || !string.Equals(Document.ToString(), text, StringComparison.Ordinal))
            {
                Document = new ObservableStringBuilder(text);
            }
        }
        else if (e.Property == DocumentProperty)
        {
            var newDocument = e.NewValue as TextDocument;
            var text = newDocument?.Text ?? string.Empty;
            if (!string.Equals(MarkdownText, text, StringComparison.Ordinal))
            {
                MarkdownText = text;
            }
        }
    }
}
