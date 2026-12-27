using System;
using System.Linq;

namespace Mapify.Core
{
    /// <summary>Pack front-facing previews. All dimensions are in meters in the rack's local frame.</summary>
    public static class ShopLayout
    {
        public readonly struct Size
        {
            public readonly float Width, Depth, Height;
            public Size(float width, float depth, float height) =>
                (Width, Depth, Height) = (width, depth, height);
        }

        public readonly struct Slot
        {
            public readonly int Row;
            public readonly float Center, Width;
            public Slot(int row, float center, float width) =>
                (Row, Center, Width) = (row, center, width);
        }

        // ScanItem's price plate hangs below the front edge, even on tiny items like StickyTape.
        public const float PlateWidth = 0.251f;
        public const float Gap = 0.025f;

        // Try full-size samples first. A complete catalog can need smaller previews, but the
        // price plates and scanner targets must stay readable, and purchases never change size.
        public static bool TryPack(Size[] items, Size[] rows, out Slot[] slots, out float scale)
        {
            slots = new Slot[items.Length];
            for (int percent = 100; percent >= 60; percent -= 5)
            {
                float factor = percent * 0.01f;
                float[] used = new float[rows.Length];
                int[] counts = new int[rows.Length];
                bool Fits(Size item, Size row) =>
                    item.Depth * factor <= row.Depth && item.Height * factor <= row.Height;
                float Width(int i) => Math.Max(PlateWidth, items[i].Width * factor);

                // Place the most constrained items first, then long ones. Rows
                // arrive in reach order, so ties favor higher shelves.
                var order = Enumerable.Range(0, items.Length)
                    .OrderBy(i => rows.Count(r => Fits(items[i], r))).ThenByDescending(Width).ToArray();
                bool complete = true;
                foreach (int i in order)
                {
                    float width = Width(i);
                    int best = -1;
                    for (int j = 0; j < rows.Length; j++)
                    {
                        if (!Fits(items[i], rows[j]) || used[j] + width > rows[j].Width) continue;
                        if (best < 0 || used[j] < used[best]) best = j;
                    }
                    if (best < 0)
                    {
                        complete = false;
                        break;
                    }
                    slots[i] = new Slot(best, used[best] + width / 2, width);
                    used[best] += width + Gap;
                    counts[best]++;
                }
                if (!complete) continue;

                // Spread spare space evenly around the products in each row.
                int[] next = new int[rows.Length];
                foreach (int i in order)
                {
                    Slot slot = slots[i];
                    int j = slot.Row;
                    float extra = (rows[j].Width - used[j] + Gap) / (counts[j] + 1);
                    slots[i] = new Slot(j, slot.Center + ++next[j] * extra - rows[j].Width / 2, slot.Width);
                }
                scale = factor;
                return true;
            }
            scale = 0;
            return false;
        }
    }
}
