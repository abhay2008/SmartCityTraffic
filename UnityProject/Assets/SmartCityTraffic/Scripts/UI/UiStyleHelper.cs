using UnityEngine;
using UnityEngine.UI;

namespace SmartCityTraffic.UI
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class UiStyleHelper
    {
        public static readonly Color PanelBackground = new Color(0.05f, 0.08f, 0.13f, 0.94f);
        public static readonly Color PanelBorder = new Color(0.32f, 0.68f, 0.94f, 0.90f);
        public static readonly Color SectionBackground = new Color(0.09f, 0.14f, 0.22f, 0.95f);
        public static readonly Color HeaderBackground = new Color(0.03f, 0.06f, 0.11f, 0.98f);

        public static readonly Color ButtonNormal = new Color(0.18f, 0.26f, 0.38f, 1.0f);
        public static readonly Color ButtonHover = new Color(0.28f, 0.40f, 0.56f, 1.0f);
        public static readonly Color ButtonActive = new Color(0.06f, 0.64f, 0.90f, 1.0f);
        public static readonly Color ButtonAlert = new Color(0.92f, 0.48f, 0.10f, 1.0f);
        public static readonly Color ButtonDanger = new Color(0.82f, 0.22f, 0.26f, 1.0f);

        public static readonly Color TextPrimary = new Color(0.98f, 0.99f, 1.0f, 1.0f);
        public static readonly Color TextMuted = new Color(0.62f, 0.86f, 1.0f, 1.0f);
        public static readonly Color AccentCyan = new Color(0.42f, 0.94f, 1.0f, 1.0f);
        public static readonly Color AccentGreen = new Color(0.30f, 0.94f, 0.58f, 1.0f);
        public static readonly Color AccentAmber = new Color(1.0f, 0.80f, 0.26f, 1.0f);
        public static readonly Color AccentRed = new Color(0.98f, 0.36f, 0.36f, 1.0f);

        private static Font _cachedFont;
        private static Sprite _cachedRoundedSprite;

        public static Font GetDefaultFont()
        {
            if (_cachedFont != null)
            {
                return _cachedFont;
            }

            // Cross-platform crisp sans-serif fonts rendered at high dynamic base size (32)
            // for sharp HiDPI legibility on both macOS Retina and Windows 1080p/1440p displays.
            string[] preferredFonts =
            {
                "Segoe UI",
                "SF Pro Display",
                "SF Pro Text",
                "Helvetica Neue",
                "Inter",
                "Avenir Next",
                "Arial"
            };

            try
            {
                _cachedFont = Font.CreateDynamicFontFromOSFont(preferredFonts, 32);
            }
            catch
            {
                _cachedFont = null;
            }

            if (_cachedFont == null)
            {
                _cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            if (_cachedFont == null)
            {
                _cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }

            return _cachedFont;
        }

        public static Sprite GetRoundedSprite()
        {
            if (_cachedRoundedSprite != null)
            {
                return _cachedRoundedSprite;
            }

            const int size = 256;
            const float radius = 36f;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "HUD_RoundedRect_256",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius)));
                    float dy = Mathf.Max(0f, Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            _cachedRoundedSprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(44f, 44f, 44f, 44f));
            _cachedRoundedSprite.hideFlags = HideFlags.HideAndDontSave;
            return _cachedRoundedSprite;
        }

        /// <summary>
        /// Re-binds runtime OS dynamic fonts and 9-slice rounded sprites after a saved scene loads
        /// (since runtime-created Font/Sprite objects are not serialized to disk).
        /// </summary>
        public static void EnsureCrispFontsOnHierarchy(Transform root)
        {
            if (root == null)
            {
                return;
            }

            Font font = GetDefaultFont();
            Text[] texts = root.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                Text t = texts[i];
                if (t == null)
                {
                    continue;
                }

                if (font != null)
                {
                    t.font = font;
                }

                // Upgrade tiny serialized inspector labels to crisp readable floor
                if (t.fontSize > 0 && t.fontSize < 13)
                {
                    t.fontSize = 13;
                }

                CrispSdfTextProxy.AttachOrRefresh(t);
            }

            Sprite rounded = GetRoundedSprite();
            Image[] images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img != null && rounded != null && img.color.a > 0.05f &&
                    (img.sprite == null || img.sprite.name.StartsWith("HUD_RoundedRect")))
                {
                    img.sprite = rounded;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = 4f;
                }
            }
        }

        public static RectTransform CreatePanel(string name, Transform parent, Color backgroundColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = GetRoundedSprite();
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 4f;
            img.color = backgroundColor;
            img.raycastTarget = true;
            return go.GetComponent<RectTransform>();
        }

        public static void AddPanelBorder(RectTransform rect, Color borderColor, float thickness = 1.0f)
        {
            if (rect == null)
            {
                return;
            }

            Outline outline = rect.GetComponent<Outline>();
            if (outline == null)
            {
                outline = rect.gameObject.AddComponent<Outline>();
            }

            outline.effectColor = borderColor;
            outline.effectDistance = new Vector2(thickness, -thickness);
            outline.useGraphicAlpha = true;
        }

        public static Text CreateText(
            string name,
            Transform parent,
            string content,
            int fontSize,
            Color color,
            FontStyle fontStyle = FontStyle.Normal,
            TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(parent, false);

            Text text = go.GetComponent<Text>();
            text.font = GetDefaultFont();
            text.text = content ?? string.Empty;
            text.fontSize = fontSize;
            text.color = color;
            text.fontStyle = fontStyle;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            CrispSdfTextProxy.AttachOrRefresh(text);
            return text;
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            string label,
            int fontSize,
            Color normalColor,
            out Text labelText)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = GetRoundedSprite();
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 4f;
            img.color = normalColor;
            img.raycastTarget = true;

            Button btn = go.GetComponent<Button>();
            btn.interactable = true;
            btn.targetGraphic = img;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            ApplyButtonColors(btn, normalColor);
            AddPanelBorder(go.GetComponent<RectTransform>(), new Color(0.50f, 0.72f, 0.94f, 0.40f), 1.0f);

            labelText = CreateText("Label", go.transform, label, fontSize, TextPrimary, FontStyle.Bold, TextAnchor.MiddleCenter);
            StretchToParent(labelText.rectTransform, 6f, 6f, 2f, 2f);

            return btn;
        }

        public static Slider CreateSlider(
            string name,
            Transform parent,
            float minValue,
            float maxValue,
            float initialValue)
        {
            GameObject root = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            root.transform.SetParent(parent, false);
            Image hitArea = root.GetComponent<Image>();
            hitArea.color = new Color(0f, 0f, 0f, 0.001f);
            hitArea.raycastTarget = true;
            RectTransform rootRect = root.GetComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(0f, 26f);

            RectTransform bgRect = CreatePanel("Background", root.transform, new Color(0.15f, 0.19f, 0.26f, 1f));
            bgRect.GetComponent<Image>().raycastTarget = false;
            bgRect.anchorMin = new Vector2(0f, 0.32f);
            bgRect.anchorMax = new Vector2(1f, 0.68f);
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(root.transform, false);
            RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.32f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.68f);
            fillAreaRect.offsetMin = new Vector2(4f, 0f);
            fillAreaRect.offsetMax = new Vector2(-4f, 0f);

            RectTransform fillRect = CreatePanel("Fill", fillArea.transform, ButtonActive);
            fillRect.GetComponent<Image>().raycastTarget = false;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(root.transform, false);
            RectTransform handleAreaRect = handleArea.GetComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(8f, 2f);
            handleAreaRect.offsetMax = new Vector2(-8f, -2f);

            RectTransform handleRect = CreatePanel("Handle", handleArea.transform, TextPrimary);
            handleRect.anchorMin = new Vector2(0f, 0f);
            handleRect.anchorMax = new Vector2(0f, 1f);
            handleRect.pivot = new Vector2(0.5f, 0.5f);
            handleRect.anchoredPosition = Vector2.zero;
            handleRect.sizeDelta = new Vector2(16f, 0f);

            Slider slider = root.AddComponent<Slider>();
            slider.interactable = true;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handleRect.GetComponent<Image>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.wholeNumbers = false;
            slider.value = Mathf.Clamp(initialValue, minValue, maxValue);

            return slider;
        }

        public static void SetButtonHighlight(Button button, bool isActive, Color? activeOverride = null)
        {
            if (button == null)
            {
                return;
            }

            Color target = isActive ? (activeOverride ?? ButtonActive) : ButtonNormal;
            if (button.targetGraphic is Image img)
            {
                img.color = target;
            }

            ApplyButtonColors(button, target);
        }

        public static void ApplyButtonColors(Button button, Color baseColor)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.6f);
            colors.colorMultiplier = 1.0f;
            button.colors = colors;

            if (button.targetGraphic != null)
            {
                button.targetGraphic.color = baseColor;
            }
        }

        public static void StretchToParent(
            RectTransform rect,
            float left = 0f,
            float right = 0f,
            float top = 0f,
            float bottom = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }
    }
}
