using LE.SaveEditor.Presentation.Services.Toasts;
using LE.SaveEditor.Presentation.ViewModels.Inventory;
using LE.SaveEditor.Services.GameData.Items;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>
/// <see cref="BackpackViewModel.FindFreeSpot"/> works on a map of the taken cells: it must still find the same spot as
/// testing every spot with <see cref="BackpackViewModel.CanPlace"/>, row by row.
/// </summary>
public class BackpackFreeSpotTests
{
    public static TheoryData<int> IdolUnlocks => new() { 0, 4, 20 };

    private static BackpackViewModel Grid(ItemGridLayout layout) =>
        new([], new NoIconProvider(), new EmptyItemBaseCatalog(), Unused.Of<IToastService>(), layout);

    private static (int Column, int Row)? FirstSpotByCanPlace(BackpackViewModel grid, ItemFootprint footprint)
    {
        for (var row = 0; row <= grid.RowCount - footprint.Height; row++)
        for (var column = 0; column <= grid.ColumnCount - footprint.Width; column++)
        {
            if (grid.CanPlace(footprint, column, row, ignore: null))
                return (column, row);
        }

        return null;
    }

    private static void AssertSameAsCanPlace(BackpackViewModel grid)
    {
        for (var width = 1; width <= grid.ColumnCount + 1; width++)
        for (var height = 1; height <= grid.RowCount + 1; height++)
        {
            var footprint = new ItemFootprint(width, height);
            Assert.Equal(FirstSpotByCanPlace(grid, footprint), grid.FindFreeSpot(footprint, ignore: null));
        }
    }

    [Fact]
    public void FindFreeSpot_EmptyBackpack_MatchesCanPlace() => AssertSameAsCanPlace(Grid(ItemGridLayout.Backpack));

    [Theory]
    [MemberData(nameof(IdolUnlocks))]
    public void FindFreeSpot_IdolGridWithBlockedAndLockedCells_MatchesCanPlace(int unlocks) =>
        AssertSameAsCanPlace(Grid(ItemGridLayout.ForIdols(unlocks)));

    [Fact]
    public void FindFreeSpot_FootprintLargerThanGrid_ReturnsNull()
    {
        var grid = Grid(ItemGridLayout.Backpack);

        Assert.Null(grid.FindFreeSpot(new ItemFootprint(grid.ColumnCount + 1, 1), ignore: null));
        Assert.Null(grid.FindFreeSpot(new ItemFootprint(1, grid.RowCount + 1), ignore: null));
    }

    [Fact]
    public void GetUpdates_EmptyGrid_HasNoUpdates() => Assert.Empty(Grid(ItemGridLayout.Backpack).GetUpdates());
}
