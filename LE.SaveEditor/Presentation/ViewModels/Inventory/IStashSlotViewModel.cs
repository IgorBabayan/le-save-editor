using System.ComponentModel;
using Avalonia.Media;

namespace LE.SaveEditor.Presentation.ViewModels.Inventory;

/// <summary>
/// A slot of the Resources or Woven echoes tab: an icon (or initials) above the amount the stash holds, which can be
/// typed in. The members the shared slot template (<c>ResourceSlotTemplate</c> of the inventory view) binds to, so its
/// bindings are compiled for <see cref="ResourceSlotViewModel"/> and <see cref="WovenEchoSlotViewModel"/> alike
/// instead of looking the properties up with reflection.
/// </summary>
public interface IStashSlotViewModel : INotifyPropertyChanged
{
    /// <summary>Icon of the resource or echo; <c>null</c> without one (the initials are shown then).</summary>
    IImage? Icon { get; }

    bool HasIcon { get; }

    /// <summary>Shown instead of a missing icon.</summary>
    string Initials { get; }

    /// <summary>Name and description of the resource or echo.</summary>
    string ToolTip { get; }

    string AmountToolTip { get; }

    /// <summary><c>false</c> without a stash to write the amount to.</summary>
    bool IsEditable { get; }

    /// <summary>Amount in the stash.</summary>
    int Amount { get; set; }

    /// <summary>No such resource or echo in the stash (its icon is dimmed).</summary>
    bool IsEmpty { get; }
}
