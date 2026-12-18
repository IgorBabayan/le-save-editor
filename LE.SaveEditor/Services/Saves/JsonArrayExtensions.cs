using System.Text.Json.Nodes;

namespace LE.SaveEditor.Services.Saves;

internal static class JsonArrayExtensions
{
    /// <summary>
    /// Adds a number, text or node as a <see cref="JsonNode"/>. <c>JsonArray.Add&lt;T&gt;</c>, which the compiler picks
    /// for a value that is not typed as <see cref="JsonNode"/>, builds its serializer with reflection at run time; that
    /// is slower and not available in the published editor (compiled ahead of time, see <c>PublishAot</c>).
    /// </summary>
    public static void AddNode(this JsonArray array, JsonNode? node) => array.Add(node);
}
