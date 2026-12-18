using System.Text.Json.Serialization;

namespace LE.SaveEditor.Services.Updates;

/// <summary>
/// Reads GitHub's release JSON (snake_case names) without reflection (the published editor is compiled ahead of time,
/// see <c>PublishAot</c>): the serializer for <see cref="GitHubUpdateService.ReleaseDto"/> is generated at build time.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(GitHubUpdateService.ReleaseDto))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;
