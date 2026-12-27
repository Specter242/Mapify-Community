using Size = Mapify.Core.ShopLayout.Size;

namespace Mapify.Core.Tests;

public class ShopLayoutTests
{
    private static readonly Size[] Racks = new[]
    {
        new Size(1.84f, .3957f, .399f),
        new Size(1.84f, .3445f, .380f),
        new Size(1.84f, .5546f, .444f)
    }.SelectMany(tier => Enumerable.Repeat(tier, 10)).ToArray();

    [Fact]
    public void DeepAndTallItemsGetPriorityWithoutChangingRegisterOrder()
    {
        var items = Enumerable.Repeat(new Size(.25f, .16f, .1f), 20)
            .Append(new Size(.524f, .503f, .096f))
            .Append(new Size(.272f, .27f, .395f))
            .Append(new Size(1.093f, .363f, .157f)).ToArray();
        var slots = Check(items, out float scale);
        Assert.Equal(1, scale);
        Assert.InRange(slots[20].Row, 20, 29);
        Assert.InRange(slots[21].Row, 0, 9);
        Assert.Equal(1.093f, slots[22].Width);
        Assert.Equal(slots, Check(items, out _));
    }

    [Fact]
    public void CrowdedShelvesKeepFullSizePricePlatesAndClearGaps()
    {
        var items = Enumerable.Repeat(new Size(.1f, .15f, .02f), 60)
            .Concat(Enumerable.Repeat(new Size(.65f, .32f, .22f), 61))
            .Concat(Enumerable.Repeat(new Size(1.05f, .29f, .18f), 8)).ToArray();
        Check(items, out float scale);
        Assert.True(scale < 1);
    }

    [Fact]
    public void EmptyAndImpossibleInventoriesAreExplicit()
    {
        Assert.Empty(Check(Array.Empty<Size>(), out _));
        Assert.False(ShopLayout.TryPack(new[] { new Size(4, 1, 1) }, Racks, out _, out _));
    }

    private static ShopLayout.Slot[] Check(Size[] items, out float scale)
    {
        Assert.True(ShopLayout.TryPack(items, Racks, out var slots, out scale));
        Assert.Equal(items.Length, slots.Length);
        for (int i = 0; i < slots.Length; ++i)
        {
            var slot = slots[i];
            var rack = Racks[slot.Row];
            Assert.True(slot.Width >= ShopLayout.PlateWidth);
            Assert.True(slot.Width >= items[i].Width * scale);
            Assert.True(rack.Depth >= items[i].Depth * scale && rack.Height >= items[i].Height * scale);
            Assert.True(Math.Abs(slot.Center) + slot.Width / 2 <= rack.Width / 2 + .00001f);
            foreach (var other in slots.Take(i).Where(x => x.Row == slot.Row))
                Assert.True(Math.Abs(slot.Center - other.Center) >= (slot.Width + other.Width) / 2 + ShopLayout.Gap - .00001f);
        }
        return slots;
    }
}
