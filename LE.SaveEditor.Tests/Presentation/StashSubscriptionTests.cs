using LE.SaveEditor.Presentation.Services;
using LE.SaveEditor.Presentation.Services.Toasts;
using LE.SaveEditor.Presentation.ViewModels.Blessings;
using LE.SaveEditor.Presentation.ViewModels.Characters;
using LE.SaveEditor.Presentation.ViewModels.Factions;
using LE.SaveEditor.Presentation.ViewModels.Inventory;
using LE.SaveEditor.Services.GameData.Factions;
using LE.SaveEditor.Services.GameData.Items;
using LE.SaveEditor.Services.Saves.Models;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>
/// The stash view model is shared by every character of the stash and outlives their details: disposed details must
/// stop following it, or they stay in memory and keep refreshing on every stash change.
/// </summary>
public class StashSubscriptionTests
{
    private static StashMaterialsViewModel Stash() => new(new StashSave
    {
        FilePath = "STASH_0",
        Gold = 100,
        Favor = 10,
        FactionRanks = new Dictionary<string, int> { [FactionCatalog.CircleOfFortune.Id] = 1 }
    });

    private static CharacterSave Character() => new()
    {
        FilePath = "1CHARACTERSLOT_BETA_0",
        CharacterName = "Test",
        Level = 1,
        Slot = 0,
        Hardcore = false,
        CharacterClass = CharacterClass.Mage,
        ChosenMastery = 0
    };

    private static CharacterViewModel Details(StashMaterialsViewModel stash) => new(
        Character(), Unused.Of<IDialogService>(), new NoIconProvider(), new EmptyItemBaseCatalog(), Unused.Of<IToastService>(), stash);

    [Fact]
    public void CharacterDetails_FollowStashChanges()
    {
        var stash = Stash();
        var details = Details(stash);

        stash.SetGold(250);

        Assert.Equal(250, details.Inventory.Gold);
        Assert.True(details.HasUnsavedChanges);
    }

    [Fact]
    public void CharacterDetails_Dispose_StopsFollowingStash()
    {
        var stash = Stash();
        var details = Details(stash);

        details.Dispose();
        stash.SetGold(250);

        Assert.Equal(100, details.Inventory.Gold);
        Assert.False(details.HasUnsavedChanges);
    }

    [Fact]
    public void CharacterDetails_Dispose_IsIdempotent()
    {
        var details = Details(Stash());

        details.Dispose();
        details.Dispose();
    }

    [Fact]
    public void CharacterDetails_WithoutStash_CanBeDisposed()
    {
        var details = new CharacterViewModel(
            Character(), Unused.Of<IDialogService>(), new NoIconProvider(), new EmptyItemBaseCatalog(), Unused.Of<IToastService>());

        details.Dispose();
    }

    [Fact]
    public void DisposedDetails_DoNotAffectOtherCharactersOfStash()
    {
        var stash = Stash();
        var closed = Details(stash);
        var open = Details(stash);

        closed.Dispose();
        stash.SetGold(250);

        Assert.Equal(250, open.Inventory.Gold);
        Assert.True(open.HasUnsavedChanges);
    }

    [Fact]
    public void Factions_Dispose_StopsRefreshingOnStashChanges()
    {
        var stash = Stash();
        var factions = new FactionsViewModel(stash);
        var changes = new List<string?>();
        factions.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        stash.SetGold(1);
        Assert.Contains(nameof(FactionsViewModel.Summary), changes);

        changes.Clear();
        factions.Dispose();
        stash.SetGold(2);
        Assert.Empty(changes);
    }

    [Fact]
    public void Resources_Dispose_StopsRefreshingOnStashChanges()
    {
        var stash = Stash();
        var resources = new ResourcesViewModel(stash, new EmptyItemBaseCatalog(), new NoIconProvider(), Unused.Of<IDialogService>());
        var slot = resources.HarbingerKeys[0];
        var key = new CraftingMaterialKey(CraftingMaterialKind.KeyItem, slot.SubTypeId);

        resources.Dispose();
        stash.SetAmount(key, 5);

        Assert.Equal(0, slot.Amount);
    }

    [Fact]
    public void Resources_FollowStashChanges()
    {
        var stash = Stash();
        var resources = new ResourcesViewModel(stash, new EmptyItemBaseCatalog(), new NoIconProvider(), Unused.Of<IDialogService>());
        var slot = resources.HarbingerKeys[0];

        stash.SetAmount(new CraftingMaterialKey(CraftingMaterialKind.KeyItem, slot.SubTypeId), 5);

        Assert.Equal(5, slot.Amount);
    }

    [Fact]
    public void WovenEchoes_Dispose_StopsRefreshingOnStashChanges()
    {
        var stash = Stash();
        var echoes = new WovenEchoesViewModel(stash, new EmptyItemBaseCatalog(), new NoIconProvider());
        var slot = echoes.Encounters[0][0];

        echoes.Dispose();
        stash.SetWovenEchoAmount(slot.Id, 3);

        Assert.Equal(0, slot.Amount);
    }

    [Fact]
    public void WovenEchoes_FollowStashChanges()
    {
        var stash = Stash();
        var echoes = new WovenEchoesViewModel(stash, new EmptyItemBaseCatalog(), new NoIconProvider());
        var slot = echoes.Encounters[0][0];

        stash.SetWovenEchoAmount(slot.Id, 3);

        Assert.Equal(3, slot.Amount);
    }

    [Fact]
    public void Blessings_Dispose_StopsRefreshingOnStashChanges()
    {
        var stash = Stash();
        var blessings = new BlessingsViewModel(Character(), new EmptyItemBaseCatalog(), new NoIconProvider(), stash);
        var changes = 0;
        blessings.PropertyChanged += (_, _) => changes++;

        blessings.Dispose();
        stash.SetGold(1);

        Assert.Equal(0, changes);
    }
}
