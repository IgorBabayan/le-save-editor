using LE.SaveEditor.Services.Settings;

namespace LE.SaveEditor.Tests.Settings;

public class LastEpochPathsTests
{
    [Fact]
    public void DefaultSaveFolder_IsASaveFolderOfWindowsOrLinux()
    {
        var folder = LastEpochPaths.DefaultSaveFolder.Replace('\\', '/');

        Assert.EndsWith("/Eleventh Hour Games/Last Epoch/Saves", folder);
        if (OperatingSystem.IsWindows())
            Assert.Contains("/LocalLow/", folder);
        else // native game, or the Windows version under Steam Proton
            Assert.True(folder.Contains("/unity3d/") || folder.Contains("/compatdata/899770/"), folder);
    }
}
