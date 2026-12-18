using System.Text.Json;
using System.Text.Json.Serialization;

namespace LE.SaveEditor.Services.Saves;

/// <summary>
/// Reads a character save without reflection (the published editor is compiled ahead of time, see <c>PublishAot</c>):
/// the serializer for <see cref="CharacterSaveParser.CharacterSaveDto"/> is generated at build time.
/// Lenient like the game's own reader: trailing commas and comments are accepted.
/// </summary>
[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(CharacterSaveParser.CharacterSaveDto))]
internal sealed partial class SaveJsonContext : JsonSerializerContext;
