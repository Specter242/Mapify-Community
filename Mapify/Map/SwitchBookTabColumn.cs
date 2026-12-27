using System.Collections.Generic;
using Mapify.Core;
using UnityEngine;

namespace Mapify.Map
{
    /// <summary>
    /// Unity texture wrapper around <see cref="SwitchBookTabPixels"/>: copies the stock booklet's
    /// Navigator texture via a RenderTexture (so non-readable GPU textures work), repaints all tabs
    /// for the custom map, and returns a Sprite with matching pivot/PPU/border.
    /// </summary>
    internal static class SwitchBookTabColumn
    {
        public static Sprite Paint(Sprite stock, IList<string> stockStations, IList<(string Code, Color32 Color)> customTabs, IList<string> notes)
        {
            if (stock == null || stock.texture == null)
                return null;

            Texture2D source = stock.texture;
            if (stock.rect.x != 0 || stock.rect.y != 0 || (int)stock.rect.width != source.width || (int)stock.rect.height != source.height)
            {
                notes?.Add($"tab column: sprite '{stock.name}' is not its whole texture; tab column left as stock");
                return null;
            }

            Texture2D tex = ReadableCopy(source, source.name + " (Mapify)", source.mipmapCount > 1);
            Sprite sprite = null;
            try
            {
                Color32[] pixels = tex.GetPixels32();
                var rgba = new byte[pixels.Length * 4];
                for (int i = 0; i < pixels.Length; i++)
                {
                    rgba[4 * i] = pixels[i].r;
                    rgba[4 * i + 1] = pixels[i].g;
                    rgba[4 * i + 2] = pixels[i].b;
                    rgba[4 * i + 3] = pixels[i].a;
                }

                var painter = new SwitchBookTabPixels(rgba, tex.width, tex.height);
                if (!painter.Measure(stockStations, notes))
                    return null;

                painter.ClearStockTabs();
                for (int k = 0; k < customTabs.Count; k++)
                {
                    var tab = customTabs[k];
                    painter.PaintCustomTab(k, tab.Code, tab.Color.r, tab.Color.g, tab.Color.b, notes);
                }

                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]);

                tex.SetPixels32(pixels);
                tex.Apply(true, true);

                var pivot = new Vector2(stock.pivot.x / stock.rect.width, stock.pivot.y / stock.rect.height);
                sprite = Sprite.Create(tex, stock.rect, pivot, stock.pixelsPerUnit, 0, SpriteMeshType.FullRect, stock.border);
                sprite.name = stock.name + " (Mapify)";
                Sprite result = sprite;
                sprite = null;
                tex = null;
                return result;
            }
            finally
            {
                if (sprite != null)
                    Object.Destroy(sprite);
                if (tex != null)
                    Object.Destroy(tex);
            }
        }

        private static Texture2D ReadableCopy(Texture2D source, string name, bool mipmaps)
        {
            RenderTexture rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, mipmaps) { name = name };
                copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                copy.Apply(false, false);
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
