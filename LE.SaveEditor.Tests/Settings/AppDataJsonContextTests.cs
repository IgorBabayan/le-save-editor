using System.Collections.ObjectModel;
using System.Text.Json;
using LE.SaveEditor.Services;
using LE.SaveEditor.Services.Notifications;
using LE.SaveEditor.Services.Settings;
using LE.SaveEditor.Services.Theming;

namespace LE.SaveEditor.Tests.Settings;

/// <summary>
/// <c>settings.json</c> and <c>notifications.json</c> go through a serializer generated at build time (the published
/// editor is compiled ahead of time and has no reflection-based one). The files must stay what earlier versions wrote.
/// </summary>
public class AppDataJsonContextTests
{
    [Fact]
    public void Settings_AreWrittenIndentedWithEnumNames()
    {
        var json = JsonSerializer.Serialize(
            new AppSettings { Theme = AppTheme.NightOwl, SaveFolderPath = "/saves", AutoUpdate = false, RestartDelaySeconds = 9 },
            AppDataJsonContext.Default.AppSettings);

        Assert.Contains("\"Theme\": \"NightOwl\"", json);
        Assert.Contains("\"SaveFolderPath\": \"/saves\"", json);
        Assert.Contains("\"AutoUpdate\": false", json);
        Assert.Contains("\"RestartDelaySeconds\": 9", json);
        Assert.Contains("\n", json);
        Assert.DoesNotContain(nameof(AppSettings.MaxRestartDelaySeconds), json);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var settings = new AppSettings { Theme = AppTheme.DefaultLight, SaveFolderPath = "C:\\Saves", AutoUpdate = false, RestartDelaySeconds = 30 };

        var json = JsonSerializer.Serialize(settings, AppDataJsonContext.Default.AppSettings);

        Assert.Equal(settings, JsonSerializer.Deserialize(json, AppDataJsonContext.Default.AppSettings));
    }

    [Fact]
    public void Settings_MissingValues_KeepTheirDefaults()
    {
        var settings = JsonSerializer.Deserialize("""{ "SaveFolderPath": "/saves" }""", AppDataJsonContext.Default.AppSettings);

        Assert.Equal(new AppSettings { SaveFolderPath = "/saves" }, settings);
        Assert.True(settings!.AutoUpdate);
        Assert.Equal(AppTheme.DefaultNight, settings.Theme);
    }

    [Theory]
    [InlineData("\"NightOwl\"")]
    [InlineData("\"nightowl\"")]
    [InlineData("2")]
    public void Settings_ReadThemeByNameOrNumber(string theme)
    {
        var settings = JsonSerializer.Deserialize($$"""{ "Theme": {{theme}} }""", AppDataJsonContext.Default.AppSettings);

        Assert.Equal(AppTheme.NightOwl, settings!.Theme);
    }

    [Fact]
    public void Settings_UnknownTheme_IsInvalidJson() =>
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize("""{ "Theme": "Solarized" }""", AppDataJsonContext.Default.AppSettings));

    /// <summary>
    /// The observable properties (<c>CreatedAt</c>, <c>IsRead</c>) are written too: as fields turned into properties by
    /// another generator they would be invisible to the JSON generator and silently missing from the file.
    /// </summary>
    [Fact]
    public void Notifications_AreWrittenWithEveryProperty()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var createdAt = new DateTimeOffset(2026, 12, 18, 11, 26, 0, TimeSpan.FromHours(2));
        var notifications = new ObservableCollection<Notification>
        {
            new(id, "Saved", "Character saved.", NotificationSeverity.Success, createdAt, isRead: true)
        };

        var json = JsonSerializer.Serialize(notifications, AppDataJsonContext.Default.ObservableCollectionNotification);

        Assert.Contains("\"Id\": \"11111111-2222-3333-4444-555555555555\"", json);
        Assert.Contains("\"Title\": \"Saved\"", json);
        Assert.Contains("\"Message\": \"Character saved.\"", json);
        Assert.Contains("\"Severity\": \"Success\"", json);
        Assert.Contains("\"CreatedAt\": \"2026-12-18T11:26:00+02:00\"", json);
        Assert.Contains("\"IsRead\": true", json);
        Assert.DoesNotContain(nameof(Notification.HasMessage), json);
        Assert.DoesNotContain(nameof(Notification.CreatedAtLocal), json);
    }

    [Fact]
    public void Notifications_RoundTrip()
    {
        var original = new Notification(Guid.NewGuid(), "Update", null, NotificationSeverity.Warning,
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), isRead: true);

        var json = JsonSerializer.Serialize(new ObservableCollection<Notification> { original },
            AppDataJsonContext.Default.ObservableCollectionNotification);
        var read = Assert.Single(JsonSerializer.Deserialize(json, AppDataJsonContext.Default.ListNotification)!);

        Assert.Equal(original.Id, read.Id);
        Assert.Equal(original.Title, read.Title);
        Assert.Null(read.Message);
        Assert.Equal(original.Severity, read.Severity);
        Assert.Equal(original.CreatedAt, read.CreatedAt);
        Assert.True(read.IsRead);
    }

    /// <summary>A file written by a version that still used the reflection-based serializer.</summary>
    [Fact]
    public void Notifications_ReadAFileOfAnEarlierVersion()
    {
        const string json = """
            [
              {
                "Id": "0b0e3a52-3c4e-4d0a-9d5e-8a4c1f6f1a11",
                "Title": "Database generated",
                "Message": "1234 items",
                "Severity": "Info",
                "CreatedAt": "2026-11-02T12:13:53.1234567+02:00",
                "IsRead": false
              }
            ]
            """;

        var notification = Assert.Single(JsonSerializer.Deserialize(json, AppDataJsonContext.Default.ListNotification)!);

        Assert.Equal(Guid.Parse("0b0e3a52-3c4e-4d0a-9d5e-8a4c1f6f1a11"), notification.Id);
        Assert.Equal("Database generated", notification.Title);
        Assert.Equal("1234 items", notification.Message);
        Assert.Equal(NotificationSeverity.Info, notification.Severity);
        Assert.Equal(DateTimeOffset.Parse("2026-11-02T12:13:53.1234567+02:00"), notification.CreatedAt);
        Assert.False(notification.IsRead);
    }

    [Fact]
    public void Notification_StillReportsItsChanges()
    {
        var notification = new Notification("Title", null, NotificationSeverity.Info);
        var changed = new List<string?>();
        notification.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        notification.IsRead = true;
        notification.CreatedAt = notification.CreatedAt.AddMinutes(1);

        Assert.Equal(
            [nameof(Notification.IsRead), nameof(Notification.CreatedAt), nameof(Notification.CreatedAtLocal)],
            changed);
    }
}
