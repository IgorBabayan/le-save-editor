using System.Text.Json.Serialization;

namespace LE.SaveEditor.Services.Notifications;

/// <summary>A single entry of the notification center.</summary>
/// <remarks>
/// Saved to <c>notifications.json</c> by a build-time generated serializer (<c>AppDataJsonContext</c>), which only sees
/// properties written in this file: the observable ones are partial properties, not fields.
/// </remarks>
public sealed partial class Notification : ObservableObject
{
    [JsonConstructor]
    public Notification(Guid id, string title, string? message, NotificationSeverity severity, DateTimeOffset createdAt, bool isRead)
    {
        Id = id;
        Title = title;
        Message = message;
        Severity = severity;
        CreatedAt = createdAt;
        IsRead = isRead;
    }

    public Notification(string title, string? message, NotificationSeverity severity)
        : this(Guid.NewGuid(), title, message, severity, DateTimeOffset.Now, isRead: false)
    {
    }

    public Guid Id { get; }

    public string Title { get; }

    public string? Message { get; }

    [JsonIgnore]
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    public NotificationSeverity Severity { get; }

    /// <summary>When the notification was raised (or last repeated, see <see cref="INotificationService.Notify"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreatedAtLocal))]
    public partial DateTimeOffset CreatedAt { get; set; }

    [JsonIgnore]
    public DateTime CreatedAtLocal => CreatedAt.LocalDateTime;

    [ObservableProperty]
    public partial bool IsRead { get; set; }
}
