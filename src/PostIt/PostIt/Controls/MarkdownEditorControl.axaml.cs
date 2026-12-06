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

    public static readonly StyledProperty<TextDocument?> DocumentProperty =
        AvaloniaProperty.Register<MarkdownEditorControl, TextDocument?>(nameof(Document));

    public static readonly StyledProperty<bool> IsPreviewVisibleProperty =
        AvaloniaProperty.Register<MarkdownEditorControl, bool>(nameof(IsPreviewVisible), false);

    private readonly ObservableStringBuilder _markdownBuilder = new();
    private TextDocument? _observedDocument;

    public string? MarkdownText
    {
        get => GetValue(MarkdownTextProperty);
        set => SetValue(MarkdownTextProperty, value);
    }

    public ObservableStringBuilder MarkdownBuilder => _markdownBuilder;

    public TextDocument? Document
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
        Loaded += (_, _) => ObserveDocument(Document);
        Unloaded += (_, _) => ObserveDocument(null);
    }

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == MarkdownTextProperty)
        {
            var text = e.NewValue as string ?? string.Empty;
            if (Document is null)
            {
                Document = new TextDocument(text);
            }
            else if (!string.Equals(Document.Text, text, StringComparison.Ordinal))
            {
                Document.Text = text;
            }

            UpdateMarkdownBuilder(text);
        }
        else if (e.Property == DocumentProperty)
        {
            ObserveDocument(e.NewValue as TextDocument);
        }
    }

    private void ObserveDocument(TextDocument? document)
    {
        if (ReferenceEquals(_observedDocument, document))
            return;

        if (_observedDocument is not null)
            _observedDocument.TextChanged -= Document_TextChanged;

        _observedDocument = document;

        if (_observedDocument is not null)
            _observedDocument.TextChanged += Document_TextChanged;

        SynchronizeFromDocument();
    }

    private void Document_TextChanged(object? sender, EventArgs e)
        => SynchronizeFromDocument();

    private void SynchronizeFromDocument()
    {
        var text = _observedDocument?.Text ?? string.Empty;
        if (!string.Equals(MarkdownText, text, StringComparison.Ordinal))
            MarkdownText = text;
        else
            UpdateMarkdownBuilder(text);
    }

    private void UpdateMarkdownBuilder(string text)
    {
        if (string.Equals(_markdownBuilder.ToString(), text, StringComparison.Ordinal))
            return;

        _markdownBuilder.Clear();
        if (text.Length > 0)
            _markdownBuilder.Append(text);
    }
}
