// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using UnityEngine;

namespace Mapify.Utils
{
    /// <summary>
    ///     Utility class for drawing onto textures.
    /// </summary>
    public class TextureDrawer
    {
        public readonly Texture2D texture;
        private readonly int textureWidth;
        private readonly int textureHeight;
        private readonly Color32[] pixelBuffer;

        public TextureDrawer(Texture2D texture)
        {
            this.texture = texture;
            textureWidth = texture.width;
            textureHeight = texture.height;
            pixelBuffer = texture.GetPixels32();
        }

        public void DrawLineOnTexture(Vector2 startPoint, Vector2 endPoint, float lineWidth, Color lineColor)
        {
            Color32 color32 = lineColor;
            Vector2 direction = endPoint - startPoint;
            float distance = direction.magnitude;
            if (distance > 1e-5f)
                direction /= distance;

            int halfSize = Mathf.CeilToInt(lineWidth / 2f);
            for (int i = 0; i < distance; i++)
            {
                int cx = Mathf.RoundToInt(startPoint.x + direction.x * i);
                int cy = Mathf.RoundToInt(startPoint.y + direction.y * i);
                int x0 = Mathf.Max(0, cx - halfSize);
                int x1 = Mathf.Min(textureWidth - 1, cx + halfSize);
                int y0 = Mathf.Max(0, cy - halfSize);
                int y1 = Mathf.Min(textureHeight - 1, cy + halfSize);
                for (int y = y0; y <= y1; y++)
                {
                    int row = y * textureWidth;
                    for (int x = x0; x <= x1; x++)
                        pixelBuffer[row + x] = color32;
                }
            }
        }

        public void Apply()
        {
            texture.SetPixels32(pixelBuffer);
            texture.Apply(true, true);
        }
    }
}
