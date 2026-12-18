using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace LE.SaveEditor.Themes.Colors;

// One class per palette file (x:Class in the .axaml), so ThemeService creates a palette with "new". Loading a palette
// by its avares:// address looks the compiled XAML up by name at run time, which the published editor (compiled ahead
// of time, see PublishAot) cannot guarantee to still contain.

/// <summary>"Default light" palette (<c>DefaultLight.axaml</c>).</summary>
public sealed partial class DefaultLightPalette : ResourceDictionary
{
    public DefaultLightPalette() => AvaloniaXamlLoader.Load(this);
}

/// <summary>"Default night" palette (<c>DefaultNight.axaml</c>).</summary>
public sealed partial class DefaultNightPalette : ResourceDictionary
{
    public DefaultNightPalette() => AvaloniaXamlLoader.Load(this);
}

/// <summary>"Night owl" palette (<c>NightOwl.axaml</c>).</summary>
public sealed partial class NightOwlPalette : ResourceDictionary
{
    public NightOwlPalette() => AvaloniaXamlLoader.Load(this);
}
