using System;
using PostIt.Models;

namespace PostIt.Services;

public sealed class NotificationService
{
    public static NotificationService Instance { get; } = new();

    public event EventHandler<NotificationRequest>? NotificationRequested;

    private NotificationService()
    {
    }

    public void Post(string message, StatusSeverity severity = StatusSeverity.Info, string? actionLabel = null, Action? action = null)
        => Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(message, severity, actionLabel, action));

        public void PostInfo(string message, string? actionLabel = null, Action? action = null)
            => Post(message, StatusSeverity.Info, actionLabel, action);
        public void PostWarning(string message, string? actionLabel = null, Action? action = null)
            => Post(message, StatusSeverity.Warning, actionLabel, action);
        public void PostError(string message, string? actionLabel = null, Action? action = null)
            => Post(message, StatusSeverity.Error, actionLabel, action);

    private void Show(string message, StatusSeverity severity = StatusSeverity.Info, string? actionLabel = null, Action? action = null)
        => NotificationRequested?.Invoke(this, new NotificationRequest(message, severity, actionLabel, action));

    public void Hide()
    {
        NotificationRequested?.Invoke(this, new NotificationRequest(string.Empty, StatusSeverity.Info));
    }
}

public sealed record NotificationRequest(string Message, StatusSeverity Severity, string? ActionLabel = null, Action? Action = null);
