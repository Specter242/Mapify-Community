using System;
using System.Collections.Generic;
using System.Linq;

namespace Mapify.Core
{
    /// <summary>
    /// Repaints the station booklet's tab column texture (RGBA, rows from bottom, as Unity stores it)
    /// for a custom map: learns the stock column's geometry and letter glyphs, clears all stock tabs
    /// back to the column's grey ground, and paints the custom map's station tabs starting at slot 0.
    /// Any letter absent from the stock texture (e.g. D, K, L, Y) is synthesized cleanly from a
    /// scaled 5x7 uppercase bitmap font matched to the learned glyph height.
    /// </summary>
    public sealed class SwitchBookTabPixels
    {
        public static readonly Dictionary<string, string[]> StockLabels = new Dictionary<string, string[]>
        {
            ["CME"] = new[] { "CM", "E" }, ["CMS"] = new[] { "CM", "S" }, ["CP"] = new[] { "CP" }, ["CS"] = new[] { "C", "S" },
            ["CW"] = new[] { "C", "W" }, ["FF"] = new[] { "FF" }, ["FM"] = new[] { "FM" }, ["FRC"] = new[] { "FR", "C" },
            ["FRS"] = new[] { "FR", "S" }, ["GF"] = new[] { "GF" }, ["HB"] = new[] { "HB" }, ["IME"] = new[] { "IM", "E" },
            ["IMW"] = new[] { "IM", "W" }, ["MB"] = new[] { "MB" }, ["MF"] = new[] { "MF" }, ["OR"] = new[] { "OR" },
            ["OWC"] = new[] { "OW", "C" }, ["OWN"] = new[] { "OW", "N" }, ["SM"] = new[] { "SM" }, ["SW"] = new[] { "SW" },
        };

        private static readonly float[] Ink = { 222f, 219f, 222f };
        private const int GroundRow = 4;
        private const int GroundTolerance = 12;
        private const int LetterGap = 4;

        // Crisp 5x7 uppercase & digit fallback bitmaps (top row first, 5 bits MSB..LSB) for letters
        // not present in the vanilla DV station codes (A, D, J, K, L, Q, T, U, V, X, Y, Z, 0..9).
        private static readonly Dictionary<char, string[]> Fallback5x7 = new Dictionary<char, string[]>
        {
            ['A'] = new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['B'] = new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
            ['C'] = new[] { ".####", "#....", "#....", "#....", "#....", "#....", ".####" },
            ['D'] = new[] { "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####." },
            ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
            ['F'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#...." },
            ['G'] = new[] { ".####", "#....", "#....", "#..##", "#...#", "#...#", ".####" },
            ['H'] = new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['I'] = new[] { ".###.", "..#..", "..#..", "..#..", "..#..", "..#..", ".###." },
            ['J'] = new[] { "..###", "...#.", "...#.", "...#.", "#..#.", "#..#.", ".##.." },
            ['K'] = new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
            ['M'] = new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#" },
            ['N'] = new[] { "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#" },
            ['O'] = new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            ['Q'] = new[] { ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#" },
            ['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
            ['S'] = new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
            ['T'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            ['U'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['V'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
            ['W'] = new[] { "#...#", "#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#" },
            ['X'] = new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
            ['Y'] = new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
            ['Z'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####" },
            ['0'] = new[] { ".###.", "#..##", "#.#.#", "#.#.#", "##..#", "#...#", ".###." },
            ['1'] = new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
            ['2'] = new[] { ".###.", "#...#", "....#", "..##.", ".#...", "#....", "#####" },
            ['3'] = new[] { "####.", "....#", "....#", ".###.", "....#", "....#", "####." },
            ['4'] = new[] { "#..#.", "#..#.", "#..#.", "#####", "...#.", "...#.", "...#." },
            ['5'] = new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." },
            ['6'] = new[] { ".###.", "#....", "####.", "#...#", "#...#", "#...#", ".###." },
            ['7'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..." },
            ['8'] = new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." },
            ['9'] = new[] { ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##.." },
        };

        private sealed class Glyph
        {
            public int Width, Height;
            public float[] Cover;
        }

        private readonly byte[] px;
        private readonly int width, height;
        private readonly Dictionary<char, Glyph> glyphs = new Dictionary<char, Glyph>();
        private readonly List<int> twoRowBottoms = new List<int>();
        private int singleRowBottom = -1;
        private int learnedGlyphHeight = 14;
        private int left, tabWidth, stockTabs;
        private byte[] ground;

        public SwitchBookTabPixels(byte[] rgba, int width, int height)
        {
            px = rgba ?? throw new ArgumentNullException(nameof(rgba));
            this.width = width;
            this.height = height;
        }

        public int Left => left;
        public int TabWidth => tabWidth;
        public int StockTabs => stockTabs;
        public IEnumerable<char> LearnedLetters => glyphs.Keys;

        private int At(int x, int y) => 4 * (y * width + x);

        private int Distance(int x, int y, byte[] c)
        {
            int i = At(x, y);
            return Math.Max(Math.Abs(px[i] - c[0]), Math.Max(Math.Abs(px[i + 1] - c[1]), Math.Abs(px[i + 2] - c[2])));
        }

        private byte[] ColourAt(int x, int y)
        {
            int i = At(x, y);
            return new[] { px[i], px[i + 1], px[i + 2], px[i + 3] };
        }

        public bool Measure(IList<string> stockStations, IList<string> notes)
        {
            stockTabs = stockStations.Count;
            int groundY = Math.Min(GroundRow, Math.Max(0, height - 1));
            ground = ColourAt(0, groundY);
            int first = -1, last = -1;
            for (int x = 0; x < width; x++)
            {
                if (Distance(x, groundY, ground) > GroundTolerance)
                {
                    if (first < 0) first = x;
                    last = x;
                }
            }
            int span = last - first + 1;
            if (first < 0 || stockTabs == 0 || (span % stockTabs > 2 && stockTabs - span % stockTabs > 2))
            {
                notes?.Add($"tab column: {span} px of tabs for {stockTabs} stock stations; cannot repaint");
                return false;
            }

            left = first;
            tabWidth = (int)Math.Round(span / (double)stockTabs);
            var heights = new List<int>();
            for (int i = 0; i < stockTabs; i++)
            {
                if (StockLabels.TryGetValue(stockStations[i], out var label))
                    Learn(i, label, heights);
            }
            if (heights.Count > 0)
            {
                heights.Sort();
                learnedGlyphHeight = heights[heights.Count / 2];
            }
            notes?.Add($"tab column: {stockTabs} stock tabs of {tabWidth} px from x {left}; learned {new string(glyphs.Keys.OrderBy(c => c).ToArray())}, glyph height {learnedGlyphHeight} px");
            return true;
        }

        public void ClearStockTabs()
        {
            if (ground == null || tabWidth <= 0 || stockTabs <= 0)
                return;
            int xEnd = Math.Min(width - 1, left + stockTabs * tabWidth - 1);
            for (int y = 0; y < height; y++)
            {
                for (int x = left; x <= xEnd; x++)
                {
                    int i = At(x, y);
                    px[i] = ground[0];
                    px[i + 1] = ground[1];
                    px[i + 2] = ground[2];
                    px[i + 3] = ground[3];
                }
            }
        }

        public bool PaintCustomTab(int index, string code, byte r, byte g, byte b, IList<string> notes)
        {
            if (tabWidth <= 0)
                return false;
            int x0 = left + index * tabWidth;
            int x1 = x0 + tabWidth - 1;
            if (index < 0 || x0 < 0 || x1 >= width)
            {
                notes?.Add($"tab column: no room for tab {index} ({code})");
                return false;
            }

            for (int y = 0; y < height; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int i = At(x, y);
                    px[i] = r;
                    px[i + 1] = g;
                    px[i + 2] = b;
                    px[i + 3] = 255;
                }
            }

            string upper = (code ?? "").Trim().ToUpperInvariant();
            if (upper.Length == 0)
                return true;

            string[] rows = upper.Length > 2
                ? new[] { upper.Substring(0, 2), upper.Substring(2) }
                : new[] { upper };

            int[] bottoms = ResolveRowBottoms(rows.Length);
            for (int row = 0; row < rows.Length; row++)
            {
                var letters = rows[row].Select(GetOrCreateGlyph).Where(gl => gl != null).ToList();
                if (letters.Count == 0) continue;
                int gap = Math.Max(2, Math.Min(LetterGap, Math.Max(2, (tabWidth - letters.Sum(l => l.Width - 2)) / Math.Max(1, letters.Count))));
                int inner = letters.Sum(gl => gl.Width - 2) + gap * (letters.Count - 1);
                int x = x0 + (tabWidth - inner) / 2 - 1;
                int yBottom = bottoms[row] - 1;

                foreach (Glyph gl in letters)
                {
                    for (int gy = 0; gy < gl.Height; gy++)
                    {
                        for (int gx = 0; gx < gl.Width; gx++)
                        {
                            int tx = x + gx;
                            int ty = yBottom + gy;
                            if (tx < x0 || tx > x1 || ty < 0 || ty >= height)
                                continue;
                            float a = gl.Cover[gy * gl.Width + gx];
                            if (a <= 0f) continue;
                            int i = At(tx, ty);
                            for (int c = 0; c < 3; c++)
                                px[i + c] = (byte)Math.Round(px[i + c] + (Ink[c] - px[i + c]) * a);
                        }
                    }
                    x += gl.Width - 2 + gap;
                }
            }

            return true;
        }

        private int[] ResolveRowBottoms(int rowCount)
        {
            if (rowCount == 1)
            {
                if (singleRowBottom >= 0)
                    return new[] { singleRowBottom };
                if (twoRowBottoms.Count >= 2)
                    return new[] { (twoRowBottoms[0] + twoRowBottoms[1]) / 2 };
                return new[] { Math.Max(2, (height - learnedGlyphHeight) / 2) };
            }
            if (twoRowBottoms.Count >= 2)
                return new[] { twoRowBottoms[0], twoRowBottoms[1] };
            int top = Math.Min(height - learnedGlyphHeight - 2, height / 2 + 2);
            int bot = Math.Max(2, height / 2 - learnedGlyphHeight - 2);
            return new[] { top, bot };
        }

        private Glyph GetOrCreateGlyph(char ch)
        {
            if (glyphs.TryGetValue(ch, out Glyph existing))
                return existing;
            if (!Fallback5x7.TryGetValue(ch, out string[] rows))
                return null;
            Glyph built = RasterizeFallback(rows, learnedGlyphHeight);
            glyphs[ch] = built;
            return built;
        }

        private static Glyph RasterizeFallback(string[] bitmapRows, int targetHeight)
        {
            int innerH = Math.Max(7, targetHeight);
            int innerW = Math.Max(5, (int)Math.Round(innerH * (5.0 / 7.0)));
            var g = new Glyph
            {
                Width = innerW + 2,
                Height = innerH + 2,
                Cover = new float[(innerW + 2) * (innerH + 2)],
            };
            // Supersample 3x3 per target pixel for smooth anti-aliased edges matching stock glyphs.
            const int sub = 3;
            for (int y = 0; y < innerH; y++)
            {
                for (int x = 0; x < innerW; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < sub; sy++)
                    {
                        double fy = (y + (sy + 0.5) / sub) / innerH;
                        // Texture rows go bottom-up, bitmapRows[0] is top.
                        int srcRow = Math.Max(0, Math.Min(6, (int)((1.0 - fy) * 7.0)));
                        for (int sx = 0; sx < sub; sx++)
                        {
                            double fx = (x + (sx + 0.5) / sub) / innerW;
                            int srcCol = Math.Max(0, Math.Min(4, (int)(fx * 5.0)));
                            if (bitmapRows[srcRow][srcCol] == '#')
                                hits++;
                        }
                    }
                    g.Cover[(y + 1) * g.Width + (x + 1)] = hits / (float)(sub * sub);
                }
            }
            return g;
        }

        private float Cover(int x, int y, byte[] tab)
        {
            int i = At(x, y);
            float dot = 0f, len = 0f;
            for (int c = 0; c < 3; c++)
            {
                float d = Ink[c] - tab[c];
                dot += (px[i + c] - tab[c]) * d;
                len += d * d;
            }
            return len < 1f ? 0f : Math.Max(0f, Math.Min(1f, dot / len));
        }

        private static List<(int Lo, int Hi)> Runs(IEnumerable<int> indices, int maxGap)
        {
            var runs = new List<(int Lo, int Hi)>();
            foreach (int i in indices.OrderBy(v => v))
            {
                if (runs.Count > 0 && i - runs[runs.Count - 1].Hi <= maxGap)
                    runs[runs.Count - 1] = (runs[runs.Count - 1].Lo, i);
                else
                    runs.Add((i, i));
            }
            return runs;
        }

        private void Learn(int tab, string[] label, List<int> heights)
        {
            int x0 = left + tab * tabWidth;
            int x1 = x0 + tabWidth - 1;
            int groundY = Math.Min(GroundRow, Math.Max(0, height - 1));
            byte[] colour = ColourAt(x0 + tabWidth / 2, groundY);
            var inked = Enumerable.Range(0, height).Where(y => Enumerable.Range(x0, tabWidth).Any(x => Cover(x, y, colour) > 0.5f));
            var bands = Runs(inked, 2).OrderByDescending(b => b.Lo).ToList();
            if (bands.Count != label.Length)
                return;

            for (int r = 0; r < bands.Count; r++)
            {
                var (lo, hi) = bands[r];
                var columns = Enumerable.Range(x0, tabWidth).Where(x => Enumerable.Range(lo, hi - lo + 1).Any(y => Cover(x, y, colour) > 0.5f));
                var letters = Runs(columns, 1);
                if (letters.Count != label[r].Length)
                    return;

                if (label.Length == 1 && singleRowBottom < 0)
                    singleRowBottom = lo;
                if (label.Length == 2 && twoRowBottoms.Count == 0)
                    twoRowBottoms.AddRange(bands.Select(b => b.Lo));

                heights.Add(hi - lo + 1);
                for (int k = 0; k < letters.Count; k++)
                {
                    char ch = label[r][k];
                    if (glyphs.ContainsKey(ch))
                        continue;
                    int gx0 = Math.Max(x0, letters[k].Lo - 1);
                    int gx1 = Math.Min(x1, letters[k].Hi + 1);
                    int gy0 = Math.Max(0, lo - 1);
                    int gy1 = Math.Min(height - 1, hi + 1);
                    var gl = new Glyph
                    {
                        Width = gx1 - gx0 + 1,
                        Height = gy1 - gy0 + 1,
                        Cover = new float[(gx1 - gx0 + 1) * (gy1 - gy0 + 1)],
                    };
                    for (int y = 0; y < gl.Height; y++)
                        for (int x = 0; x < gl.Width; x++)
                            gl.Cover[y * gl.Width + x] = Cover(gx0 + x, gy0 + y, colour);
                    glyphs[ch] = gl;
                }
            }
        }
    }
}
