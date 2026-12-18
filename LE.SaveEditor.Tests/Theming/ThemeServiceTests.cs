using Avalonia.Controls;
using LE.SaveEditor.Services.Theming;
using LE.SaveEditor.Themes.Colors;

namespace LE.SaveEditor.Tests.Theming;

/// <summary>
/// Palettes are created by their class (the published editor cannot load XAML by its address), so every theme needs
/// one.
/// </summary>
public class ThemeServiceTests
{
    [Theory]
    [InlineData(AppTheme.DefaultLight, typeof(DefaultLightPalette))]
    [InlineData(AppTheme.DefaultNight, typeof(DefaultNightPalette))]
    [InlineData(AppTheme.NightOwl, typeof(NightOwlPalette))]
    public void GetPalette_ReturnsThePaletteOfTheTheme(AppTheme theme, Type palette) =>
        Assert.IsType(palette, new ThemeService().GetPalette(theme));

    [Fact]
    public void GetPalette_HasAPaletteOfItsOwnForEveryTheme()
    {
        var service = new ThemeService();

        var palettes = Enum.GetValues<AppTheme>().Select(theme => service.GetPalette(theme).GetType()).ToList();

        Assert.Equal(palettes.Count, palettes.Distinct().Count());
    }

    [Fact]
    public void GetPalette_LoadsAPaletteOnce()
    {
        var service = new ThemeService();

        Assert.Same(service.GetPalette(AppTheme.NightOwl), service.GetPalette(AppTheme.NightOwl));
    }

    [Fact]
    public void GetPalette_UnknownTheme_IsTheDefaultPalette() =>
        Assert.IsType<DefaultNightPalette>(new ThemeService().GetPalette((AppTheme)999));

    /// <summary>A key missing in one palette leaves the controls that use it without a color in that theme.</summary>
    [Fact]
    public void Palettes_DefineTheSameBrushes()
    {
        var service = new ThemeService();
        var expected = Keys(service.GetPalette(AppTheme.DefaultNight));

        Assert.NotEmpty(expected);
        foreach (var theme in Enum.GetValues<AppTheme>())
            Assert.Equal(expected, Keys(service.GetPalette(theme)));
    }

    private static List<string> Keys(IResourceDictionary palette) =>
        palette.Keys.Select(key => key.ToString()!).Order(StringComparer.Ordinal).ToList();
}
