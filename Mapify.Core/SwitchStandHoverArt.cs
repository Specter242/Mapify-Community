using System;

namespace Mapify.Core
{
    /// <summary>
    /// Renders crisp anti-aliased RGBA32 hover HUD icons for American switch stands:
    /// a round green target disc (with edge-on red vane and iron spindle stub) when
    /// lined normal, and a round red target disc (with edge-on green vane) when lined
    /// diverging/reversed. Matches the 3D target built by <see cref="SwitchStandModel"/>.
    /// </summary>
    public static class SwitchStandHoverArt
    {
        public const int DefaultSize = 128;

        /// <summary>True when the junction is lined away from its normal (green) branch.</summary>
        public static bool IsReversed(int selectedBranch, int normalBranch) => selectedBranch != normalBranch;

        /// <summary>
        /// Renders a bottom-up RGBA32 pixel buffer (matching Unity's <c>Texture2D.LoadRawTextureData</c>)
        /// of <paramref name="size"/> × <paramref name="size"/> pixels with 4×4 supersampling.
        /// </summary>
        public static byte[] RenderTargetRgba32(bool reversed, int size = DefaultSize)
        {
            if (size < 16) throw new ArgumentOutOfRangeException(nameof(size), size, "Icon size must be at least 16 px");

            var pixels = new byte[size * size * 4];
            // Vivid enamel colors tuned for HUD legibility while matching StandPalette's red/green identity.
            double faceR = reversed ? 0.85 : 0.11;
            double faceG = reversed ? 0.14 : 0.62;
            double faceB = reversed ? 0.11 : 0.27;

            double edgeR = reversed ? 0.10 : 0.78;
            double edgeG = reversed ? 0.50 : 0.11;
            double edgeB = reversed ? 0.22 : 0.08;

            const double rimR = 0.09, rimG = 0.11, rimB = 0.13;
            const double haloR = 0.94, haloG = 0.95, haloB = 0.94;
            const double postR = 0.13, postG = 0.14, postB = 0.16;

            // Normalized coordinate system: x in [-1, 1], y in [-1, 1] (y up).
            // Target disc centered slightly above mid-height so a short spindle post sits underneath.
            const double discCy = 0.12;
            const double discOuter = 0.78;
            const double haloOuter = 0.84;
            const double rimThickness = 0.075;
            const double discFace = discOuter - rimThickness;

            // Thin perpendicular target vane seen edge-on vertically across the disc face.
            const double vaneOutlineHalf = 0.068;
            const double vaneFillHalf = 0.040;

            // Short spindle post stub below the disc so the icon unmistakably reads as a switch target.
            const double postHalf = 0.078;
            const double postHaloHalf = 0.122;
            const double postBottom = -0.88;
            const double postTop = discCy - discFace;

            const int samples = 4;
            const double invSamples = 1.0 / samples;
            const double invTotal = 1.0 / (samples * samples);

            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    double accR = 0, accG = 0, accB = 0, accA = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        double ny = ((py + (sy + 0.5) * invSamples) / size) * 2.0 - 1.0;
                        for (int sx = 0; sx < samples; sx++)
                        {
                            double nx = ((px + (sx + 0.5) * invSamples) / size) * 2.0 - 1.0;
                            Sample(nx, ny,
                                discCy, discOuter, haloOuter, discFace,
                                vaneOutlineHalf, vaneFillHalf,
                                postHalf, postHaloHalf, postBottom, postTop,
                                faceR, faceG, faceB,
                                edgeR, edgeG, edgeB,
                                rimR, rimG, rimB,
                                haloR, haloG, haloB,
                                postR, postG, postB,
                                out double sr, out double sg, out double sb, out double sa);
                            accR += sr * sa;
                            accG += sg * sa;
                            accB += sb * sa;
                            accA += sa;
                        }
                    }

                    int idx = (py * size + px) * 4;
                    double alpha = accA * invTotal;
                    if (alpha > 1e-6)
                    {
                        double invAlpha = 1.0 / accA;
                        pixels[idx + 0] = ToByte(accR * invAlpha);
                        pixels[idx + 1] = ToByte(accG * invAlpha);
                        pixels[idx + 2] = ToByte(accB * invAlpha);
                        pixels[idx + 3] = ToByte(alpha);
                    }
                }
            }
            return pixels;
        }

        private static void Sample(
            double x, double y,
            double discCy, double discOuter, double haloOuter, double discFace,
            double vaneOutlineHalf, double vaneFillHalf,
            double postHalf, double postHaloHalf, double postBottom, double postTop,
            double faceR, double faceG, double faceB,
            double edgeR, double edgeG, double edgeB,
            double rimR, double rimG, double rimB,
            double haloR, double haloG, double haloB,
            double postR, double postG, double postB,
            out double r, out double g, out double b, out double a)
        {
            double dx = x;
            double dy = y - discCy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double ax = Math.Abs(x);

            // 1. Inside the painted target face
            if (dist <= discFace)
            {
                if (ax <= vaneFillHalf)
                {
                    r = edgeR; g = edgeG; b = edgeB; a = 1.0;
                    return;
                }
                if (ax <= vaneOutlineHalf)
                {
                    r = rimR; g = rimG; b = rimB; a = 1.0;
                    return;
                }
                // Subtle top-left enamel sheen so the target reads crisply without looking flat.
                double shade = 1.0 + 0.10 * ((dy - dx * 0.35) / discFace);
                // Crisp subtle inner bezel ring just inside the dark rim.
                if (dist >= discFace - 0.032) shade *= 1.12;
                r = Clamp01(faceR * shade);
                g = Clamp01(faceG * shade);
                b = Clamp01(faceB * shade);
                a = 1.0;
                return;
            }

            // 2. Dark iron rim around the disc
            if (dist <= discOuter)
            {
                r = rimR; g = rimG; b = rimB; a = 1.0;
                return;
            }

            // 3. Spindle post stub below the disc
            if (y >= postBottom && y <= postTop && ax <= postHalf)
            {
                double postShade = 1.0 + 0.25 * (1.0 - ax / postHalf);
                r = Clamp01(postR * postShade);
                g = Clamp01(postG * postShade);
                b = Clamp01(postB * postShade);
                a = 1.0;
                return;
            }

            // 4. Subtle light outer halo so dark rim stays visible at night / against dark trees
            bool inDiscHalo = dist <= haloOuter;
            bool inPostHalo = y >= postBottom - 0.044 && y <= postTop && ax <= postHaloHalf;
            if (inDiscHalo || inPostHalo)
            {
                r = haloR; g = haloG; b = haloB; a = 0.72;
                return;
            }

            r = g = b = a = 0.0;
        }

        private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        private static byte ToByte(double v) => (byte)Math.Round(Clamp01(v) * 255.0);
    }
}
