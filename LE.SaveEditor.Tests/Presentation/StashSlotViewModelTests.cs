using LE.SaveEditor.Presentation.ViewModels.Inventory;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>
/// The slot template of the Resources and Woven echoes tabs has compiled bindings to <see cref="IStashSlotViewModel"/>
/// (the published editor has no reflection bindings): both kinds of slot must be one and report changes through it.
/// </summary>
public class StashSlotViewModelTests
{
    public static TheoryData<IStashSlotViewModel> Slots => new()
    {
        new ResourceSlotViewModel(7, null, new NoIconProvider()) { IsEditable = true },
        new WovenEchoSlotViewModel(7, null, new NoIconProvider()) { IsEditable = true }
    };

    [Theory]
    [MemberData(nameof(Slots))]
    public void Slot_ShowsInitialsWithoutAnIcon(IStashSlotViewModel slot)
    {
        Assert.Null(slot.Icon);
        Assert.False(slot.HasIcon);
        Assert.False(string.IsNullOrWhiteSpace(slot.Initials));
        Assert.False(string.IsNullOrWhiteSpace(slot.ToolTip));
        Assert.False(string.IsNullOrWhiteSpace(slot.AmountToolTip));
        Assert.True(slot.IsEditable);
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void Amount_SetThroughTheInterface_IsReported(IStashSlotViewModel slot)
    {
        var changed = new List<string?>();
        slot.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(slot.IsEmpty);

        slot.Amount = 3;

        Assert.Equal(3, slot.Amount);
        Assert.False(slot.IsEmpty);
        Assert.Contains(nameof(IStashSlotViewModel.Amount), changed);
        Assert.Contains(nameof(IStashSlotViewModel.IsEmpty), changed);
    }
}
