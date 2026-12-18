using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using LE.SaveEditor.Services.Notifications;
using LE.SaveEditor.Services.Settings;

namespace LE.SaveEditor.Services;

/// <summary>
/// Reads and writes the editor's own files (<c>settings.json</c>, <c>notifications.json</c>) without reflection (the
/// published editor is compiled ahead of time, see <c>PublishAot</c>): the serializers are generated at build time.
/// Indented, enums as names; files written by earlier versions read the same.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(List<Notification>))]
[JsonSerializable(typeof(ObservableCollection<Notification>))]
internal sealed partial class AppDataJsonContext : JsonSerializerContext;
