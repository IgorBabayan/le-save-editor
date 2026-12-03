using System.Collections.ObjectModel;
using LE.SaveEditor.Services.GameData.Items;

namespace LE.SaveEditor.Presentation.ViewModels.Inventory;

/// <summary>Kind of an affix slot on a built item.</summary>
public enum AffixSlotKind
{
    Prefix,
    Suffix,
    SealedPrefix,
    SealedSuffix,
    Corrupted,

    /// <summary>One of the affixes only a specific unique has as a legendary (e.g. the Blood Rage affixes of Unsated Rage).</summary>
    Unique,

    /// <summary>The enchantment of a Heretical idol (an idol enchantment affix).</summary>
    Enchant
}

/// <summary>
/// One affix slot in the item builder: empty, or an affix with a tier (1 … its tier count) and a slider per stat.
/// Choosing and removing go through the builder, which knows which affixes fit the item.
/// </summary>
public sealed partial class AffixSlotViewModel : ViewModelBase
{
    private readonly Action<AffixSlotViewModel> _choose;
    private readonly Action<AffixSlotViewModel> _remove;

    public AffixSlotViewModel(AffixSlotKind kind, Action<AffixSlotViewModel> choose, Action<AffixSlotViewModel> remove)
    {
        Kind = kind;
        _choose = choose;
        _remove = remove;
    }

    public AffixSlotKind Kind { get; }

    public string Label => Kind switch
    {
        AffixSlotKind.Prefix => "Prefix",
        AffixSlotKind.Suffix => "Suffix",
        AffixSlotKind.SealedPrefix => "Sealed prefix",
        AffixSlotKind.SealedSuffix => "Sealed suffix",
        AffixSlotKind.Unique => "Unique affix",
        AffixSlotKind.Enchant => "Enchantment",
        _ => "Corruption"
    };

    /// <summary>Affix type the slot takes; <c>null</c> for the corruption and unique affix slots.</summary>
    public AffixType? AcceptedType => Kind switch
    {
        AffixSlotKind.Prefix or AffixSlotKind.SealedPrefix => AffixType.Prefix,
        AffixSlotKind.Suffix or AffixSlotKind.SealedSuffix => AffixType.Suffix,
        _ => null
    };

    public bool IsSealed => Kind is AffixSlotKind.SealedPrefix or AffixSlotKind.SealedSuffix;

    public bool IsCorrupted => Kind == AffixSlotKind.Corrupted;

    /// <summary>The slot takes the unique's own legendary affixes.</summary>
    public bool IsUniqueAffix => Kind == AffixSlotKind.Unique;

    /// <summary>The slot takes a Heretical idol's enchantment.</summary>
    public bool IsEnchant => Kind == AffixSlotKind.Enchant;

    /// <summary>
    /// <c>true</c> when <paramref name="affix"/> may go into this slot: prefixes / suffixes take affixes of their type
    /// that are not corruption-only; the corruption slot takes corruption-only affixes and normal prefixes / suffixes
    /// (a corruption can also be an ordinary affix, e.g. Cold Penetration on an amulet, or Increased Effect of Suffixes
    /// for Idols in Refracted Slots on an idol altar). A unique's own legendary affixes go only into the unique affix
    /// slots, and those take nothing else.
    /// </summary>
    public bool Accepts(AffixDefinition affix) => Kind switch
    {
        AffixSlotKind.Unique => affix.OnlyOnUniques.Count > 0,
        _ when affix.OnlyOnUniques.Count > 0 => false,
        // Idol enchantments go only into the enchantment slot of a Heretical idol, and it takes nothing else.
        AffixSlotKind.Enchant => affix.Category == AffixCategory.IdolEnchantment,
        _ when affix.Category == AffixCategory.IdolEnchantment => false,
        AffixSlotKind.Corrupted => affix.Category is AffixCategory.Corrupted or AffixCategory.Normal,
        _ => affix.Category != AffixCategory.Corrupted && affix.Type == AcceptedType
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAffix))]
    [NotifyPropertyChangedFor(nameof(Name))]
    [NotifyPropertyChangedFor(nameof(MaxTier))]
    [NotifyPropertyChangedFor(nameof(TierText))]
    [NotifyPropertyChangedFor(nameof(HasTiers))]
    private AffixDefinition? _affix;

    public bool HasAffix => Affix is not null;

    public string Name => Affix?.Name ?? string.Empty;

    public string AddText => $"Add {Label.ToLowerInvariant()}";

    /// <summary>The builder's affix picker is filling this slot (the item inspector shows the picker under it).</summary>
    [ObservableProperty]
    private bool _isPicking;

    public int MaxTier => Affix?.Tiers.Count ?? 1;

    /// <summary>The affix has more than one tier, so the tier slider is shown.</summary>
    public bool HasTiers => MaxTier > 1;

    /// <summary>Selected tier, 1-based like the game's "T5".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TierText))]
    private int _tierNumber = 1;

    public string TierText => $"Tier {TierNumber}";

    /// <summary>Stats of the selected tier, one slider each.</summary>
    public ObservableCollection<ItemStatViewModel> Stats { get; } = [];

    /// <summary>
    /// <see cref="Set"/> is changing the tier: it fills the stats itself (with the given values) right after, so
    /// <see cref="OnTierNumberChanged"/> must not fill them first from the previous affix's rolls.
    /// </summary>
    private bool _isSetting;

    /// <summary>Puts <paramref name="affix"/> in the slot at <paramref name="tier"/> (highest when <c>null</c>).</summary>
    public void Set(AffixDefinition affix, int? tier = null, IReadOnlyList<double>? values = null)
    {
        Affix = affix;
        _isSetting = true;
        TierNumber = Math.Clamp(tier ?? affix.Tiers.Count, 1, affix.Tiers.Count);
        _isSetting = false;
        FillStats(values, null);
    }

    public void Clear()
    {
        Affix = null;
        Stats.Clear();
    }

    partial void OnTierNumberChanged(int value)
    {
        if (_isSetting || Affix is null)
            return;

        // Keep each slider at the same place in the new tier's range.
        FillStats(null, Stats.Select(s => s.Roll).ToList());
    }

    private void FillStats(IReadOnlyList<double>? values, IReadOnlyList<double>? rolls)
    {
        Stats.Clear();
        if (Affix is null)
            return;

        var tier = Affix.Tiers[Math.Clamp(TierNumber, 1, Affix.Tiers.Count) - 1];
        for (var i = 0; i < tier.Stats.Count; i++)
        {
            var stat = new ItemStatViewModel(tier.Stats[i], values is not null && i < values.Count ? values[i] : null);
            if (rolls is not null && i < rolls.Count)
                stat.Roll = rolls[i];
            Stats.Add(stat);
        }
    }

    /// <summary>The slot's content for <see cref="BuiltItem"/>, or <c>null</c> when it is empty.</summary>
    public BuiltAffix? ToBuiltAffix() =>
        Affix is null ? null : new BuiltAffix(Kind, Affix, TierNumber, Stats.Select(s => s.Value).ToList());

    [RelayCommand]
    private void Choose() => _choose(this);

    [RelayCommand]
    private void Remove() => _remove(this);
}
