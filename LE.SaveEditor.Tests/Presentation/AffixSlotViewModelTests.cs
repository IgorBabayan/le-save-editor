using System.Collections.Specialized;
using LE.SaveEditor.Presentation.ViewModels.Inventory;
using LE.SaveEditor.Services.GameData.Items;

namespace LE.SaveEditor.Tests.Presentation;

public class AffixSlotViewModelTests
{
    // Tier n rolls n * 10 … n * 10 + 10 on both stats.
    private static AffixDefinition Affix(int tiers, int id = 1) => new(
        id, $"Affix {id}", null, AffixType.Prefix, AffixCategory.Normal, "Test", null, 0,
        new HashSet<int> { 0 },
        Enumerable.Range(1, tiers)
            .Select(n => new AffixTier(n,
            [
                new ItemImplicit("Armor", ImplicitModifierType.Added, n * 10, n * 10 + 10, false),
                new ItemImplicit("Health", ImplicitModifierType.Added, n * 10, n * 10 + 10, false)
            ]))
            .ToList());

    private static AffixSlotViewModel Slot() => new(AffixSlotKind.Prefix, _ => { }, _ => { });

    [Fact]
    public void Set_WithoutTier_SelectsHighestTier()
    {
        var slot = Slot();

        slot.Set(Affix(tiers: 5));

        Assert.Equal(5, slot.TierNumber);
        Assert.Equal("Tier 5", slot.TierText);
        Assert.Equal(2, slot.Stats.Count);
        Assert.All(slot.Stats, s => Assert.Equal(ItemStatViewModel.MaxRoll, s.Roll));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 3)]
    [InlineData(9, 4)]
    public void Set_ClampsTierToAffixTiers(int tier, int expected)
    {
        var slot = Slot();

        slot.Set(Affix(tiers: 4), tier);

        Assert.Equal(expected, slot.TierNumber);
        Assert.Equal($"Tier {expected}", slot.TierText);
    }

    [Fact]
    public void Set_NotifiesTierNumberAndTierText()
    {
        var slot = Slot();
        var changed = new List<string?>();
        slot.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        slot.Set(Affix(tiers: 3), tier: 2);

        Assert.Contains(nameof(AffixSlotViewModel.TierNumber), changed);
        Assert.Contains(nameof(AffixSlotViewModel.TierText), changed);
    }

    [Fact]
    public void Set_KeepsGivenValues_WhenReplacingAffixWithOtherTier()
    {
        var slot = Slot();
        slot.Set(Affix(tiers: 5, id: 1), tier: 5);

        // Tier 2 of the new affix rolls 20 … 30.
        slot.Set(Affix(tiers: 5, id: 2), tier: 2, values: [22, 28]);

        Assert.Equal(2, slot.TierNumber);
        Assert.Equal([22d, 28d], slot.Stats.Select(s => s.Value));
    }

    [Fact]
    public void Set_FillsStatsOnce_WhenTierChanges()
    {
        var slot = Slot();
        slot.Set(Affix(tiers: 5, id: 1), tier: 5);
        var resets = 0;
        slot.Stats.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
                resets++;
        };

        slot.Set(Affix(tiers: 5, id: 2), tier: 1);

        Assert.Equal(1, resets);
        Assert.Equal(2, slot.Stats.Count);
    }

    [Fact]
    public void TierNumber_ChangedByUser_KeepsRollPositions()
    {
        var slot = Slot();
        slot.Set(Affix(tiers: 3), tier: 1);
        slot.Stats[0].Roll = 0;
        slot.Stats[1].Roll = 51;

        slot.TierNumber = 3;

        Assert.Equal("Tier 3", slot.TierText);
        Assert.Equal([0d, 51d], slot.Stats.Select(s => s.Roll));
        // Tier 3 rolls 30 … 40.
        Assert.Equal(30, slot.Stats[0].Value);
    }

    [Fact]
    public void ToBuiltAffix_HasSelectedTierAndValues()
    {
        var slot = Slot();
        var affix = Affix(tiers: 4);
        slot.Set(affix, tier: 2, values: [25, 30]);

        var built = slot.ToBuiltAffix();

        Assert.NotNull(built);
        Assert.Same(affix, built.Affix);
        Assert.Equal(2, built.Tier);
        Assert.Equal([25d, 30d], built.Values);
    }

    [Fact]
    public void Clear_EmptiesSlot()
    {
        var slot = Slot();
        slot.Set(Affix(tiers: 2));

        slot.Clear();

        Assert.False(slot.HasAffix);
        Assert.Empty(slot.Stats);
        Assert.Null(slot.ToBuiltAffix());
    }
}
