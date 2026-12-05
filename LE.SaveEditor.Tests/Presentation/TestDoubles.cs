using System.Reflection;
using Avalonia.Media;
using LE.SaveEditor.Services.GameData;
using LE.SaveEditor.Services.GameData.Blessings;
using LE.SaveEditor.Services.GameData.Items;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>An empty game database: nothing is found, every list is empty.</summary>
internal sealed class EmptyItemBaseCatalog : IItemBaseCatalog
{
    public bool IsAvailable => false;
    public bool IsOutdated => false;
    public IReadOnlyList<ItemBase> GetBases(EquipmentSlot slot) => [];
    public IReadOnlyList<ItemBase> GetUniques(EquipmentSlot slot, bool sets) => [];
    public IReadOnlyList<AffixDefinition> GetAffixes(int baseTypeId) => [];
    public ItemBase? FindBase(int baseTypeId, int subTypeId) => null;
    public ItemBase? FindUnique(int uniqueId) => null;
    public AffixDefinition? FindAffix(int affixId, int? baseTypeId = null) => null;
    public IReadOnlyList<CraftingMaterial> GetCraftingMaterials(CraftingMaterialKind kind) => [];
    public CraftingMaterial? FindCraftingMaterial(CraftingMaterialKind kind, int subTypeId) => null;
    public IReadOnlyList<WovenEcho> GetWovenEchoes() => [];
    public WovenEcho? FindWovenEcho(int id) => null;
    public IReadOnlyList<Timeline> GetTimelines() => [];
    public void ClearCache() { }
}

/// <summary>No icons.</summary>
internal sealed class NoIconProvider : IIconProvider
{
    public IImage? Get(string? iconPath) => null;
    public void ClearCache() { }
}

/// <summary>
/// A stand-in for a service the code under test must not call (dialogs, toasts): every member returns its default.
/// </summary>
public class Unused : DispatchProxy
{
    public static T Of<T>() where T : class => Create<T, Unused>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod is { ReturnType: { IsValueType: true } type } && type != typeof(void)
            ? Activator.CreateInstance(type)
            : null;
}
