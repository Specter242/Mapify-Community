using DV.Signs;
using Mapify.Core;
using Mapify.Editor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.Railway
{
    /// <summary>
    /// Marks a junction's <c>SwitchTrigger</c> as having an American switch stand so
    /// <see cref="Patches.JunctionSwitchRemoteControllable_UpdateSignHover_Patch"/> displays
    /// the red/green American switch target aspect instead of Derail Valley's stock switch icon.
    /// </summary>
    internal sealed class AmericanSwitchHover : MonoBehaviour
    {
        public SwitchStandVisual visual;
        public int normalBranch;

        public bool IsReversed(int selectedBranch)
        {
            int normal = visual != null ? visual.normalBranch : normalBranch;
            return SwitchStandHoverArt.IsReversed(selectedBranch, normal);
        }
    }

    /// <summary>
    /// Lazily builds and caches the two HUD sign-hover prefabs (green = normal, red = reversed)
    /// for American switch stands. Templates live inactive under a <c>DontDestroyOnLoad</c> holder
    /// with normal <see cref="HideFlags.None"/> so clones pooled by <c>SignDisplay</c> are cleaned
    /// up naturally when a session unloads.
    /// </summary>
    internal static class SwitchStandHoverIcons
    {
        private static GameObject holder;
        private static GameObject normalPrefab;
        private static GameObject reversePrefab;
        private static Texture2D normalTexture;
        private static Texture2D reverseTexture;
        private static Sprite normalSprite;
        private static Sprite reverseSprite;

        public static GameObject GetPrefab(bool reversed)
        {
            if (reversed)
            {
                if (!reversePrefab)
                    reversePrefab = BuildPrefab(true, ref reverseTexture, ref reverseSprite);
                return reversePrefab;
            }
            if (!normalPrefab)
                normalPrefab = BuildPrefab(false, ref normalTexture, ref normalSprite);
            return normalPrefab;
        }

        private static GameObject BuildPrefab(bool reversed, ref Texture2D texture, ref Sprite sprite)
        {
            if (!holder)
            {
                holder = new GameObject("[Mapify SwitchStandHoverIcons]");
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
            }

            if (!texture || !sprite)
            {
                const int size = SwitchStandHoverArt.DefaultSize;
                texture = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
                {
                    name = reversed ? "Mapify American Switch Target Red" : "Mapify American Switch Target Green",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                texture.LoadRawTextureData(SwitchStandHoverArt.RenderTargetRgba32(reversed, size));
                texture.Apply(false, true);
                sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = texture.name;
            }

            GameObject stock = Sign.Config?.GetSignReference(SignType.JunctionLeft)?.uiDisplayElement?.gameObject;
            GameObject prefab;
            if (stock != null)
            {
                prefab = Object.Instantiate(stock, holder.transform, false);
                for (int i = prefab.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(prefab.transform.GetChild(i).gameObject);
            }
            else
            {
                prefab = new GameObject();
                prefab.transform.SetParent(holder.transform, false);
                prefab.AddComponent<RectTransform>();
            }

            prefab.name = reversed ? "MapifySwitchHoverRed" : "MapifySwitchHoverGreen";
            prefab.hideFlags = HideFlags.None;
            prefab.SetActive(false);

            var raw = prefab.GetComponent<RawImage>();
            if (raw) Object.DestroyImmediate(raw);

            var image = prefab.GetComponent<Image>() ?? prefab.AddComponent<Image>();
            image.sprite = sprite;
            image.color = Color.white;
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.material = null;

            var rect = prefab.GetComponent<RectTransform>();
            float side = 110f;
            if (rect)
            {
                float candidate = rect.sizeDelta.y > 1f ? rect.sizeDelta.y : rect.sizeDelta.x;
                if (candidate > 1f) side = Mathf.Clamp(candidate, 64f, 160f);
                rect.sizeDelta = new Vector2(side, side);
            }

            var layout = prefab.GetComponent<LayoutElement>();
            if (layout)
            {
                if (layout.preferredWidth > 0f || layout.preferredHeight > 0f)
                {
                    layout.preferredWidth = side;
                    layout.preferredHeight = side;
                }
                if (layout.minWidth > 0f || layout.minHeight > 0f)
                {
                    layout.minWidth = side;
                    layout.minHeight = side;
                }
            }

            var fitter = prefab.GetComponent<AspectRatioFitter>();
            if (fitter) fitter.aspectRatio = 1f;

            return prefab;
        }
    }
}
