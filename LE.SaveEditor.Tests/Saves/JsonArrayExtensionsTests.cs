using System.Text.Json.Nodes;
using LE.SaveEditor.Services.Saves;

namespace LE.SaveEditor.Tests.Saves;

public class JsonArrayExtensionsTests
{
    [Fact]
    public void AddNode_WritesNumbersTextAndObjectsLikeTheGame()
    {
        var array = new JsonArray();

        array.AddNode(7);
        array.AddNode((int)(byte)255);
        array.AddNode("Scene");
        array.AddNode(new JsonObject { ["quantity"] = 3 });
        array.AddNode(null);

        Assert.Equal("""[7,255,"Scene",{"quantity":3},null]""", array.ToJsonString(CharacterSaveWriter.CompactJson));
    }

    [Fact]
    public void AddNode_NumbersAreReadBackAsInt()
    {
        var array = new JsonArray();

        array.AddNode(107);

        Assert.Equal(107, array[0]!.GetValue<int>());
    }
}
