using LE.SaveEditor.Services.GameData;

namespace LE.SaveEditor.Tests.GameData;

public class DatabaseGeneratorTests
{
    [Fact]
    public void ExecutablePath_IsInTheToolsFolderNextToTheEditor()
    {
        var name = OperatingSystem.IsWindows() ? "LE.SaveEditor.DB.exe" : "LE.SaveEditor.DB";

        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "Tools", "LE.SaveEditor.DB", name),
            new DatabaseGenerator().ExecutablePath);
    }
}
