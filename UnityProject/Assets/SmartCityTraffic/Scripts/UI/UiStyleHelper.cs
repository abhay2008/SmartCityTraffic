using UnityEngine;
using UnityEngine.UI;

namespace SmartCityTraffic.UI
{
    public static class UiStyleHelper
    {
        public static readonly Color PanelBackground = new Color(0.06f, 0.09f, 0.14f, 0.94f);
        public static readonly Color PanelBorder = new Color(0.28f, 0.62f, 0.88f, 0.88f);
        public static readonly Color SectionBackground = new Color(0.10f, 0.14f, 0.22f, 0.95f);
        public static readonly Color HeaderBackground = new Color(0.04f, 0.07f, 0.12f, 0.98f);

        public static readonly Color ButtonNormal = new Color(0.19f, 0.27f, 0.38f, 1.0f);
        public static readonly Color ButtonHover = new Color(0.28f, 0.39f, 0.54f, 1.0f);
        public static readonly Color ButtonActive = new Color(0.05f, 0.62f, 0.88f, 1.0f);
        public static readonly Color ButtonAlert = new Color(0.90f, 0.46f, 0.10f, 1.0f);
        public static readonly Color ButtonDanger = new Color(0.80f, 0.20f, 0.24f, 1.0f);

        public static readonly Color TextPrimary = new Color(0.98f, 0.99f, 1.0f, 1.0f);
        public static readonly Color TextMuted = new Color(0.56f, 0.84f, 0.99f, 1.0f);
        public static readonly Color AccentCyan = new Color(0.38f, 0.92f, 1.0f, 1.0f);
        public static readonly Color AccentGreen = new Color(0.28f, 0.92f, 0.56f, 1.0f);
        public static readonly Color AccentAmber = new Color(1.0f, 0.78f, 0.24f, 1.0f);
        public static readonly Color AccentRed = new Color(0.98f, 0.34f, 0.34f, 1.0f);

        private static Font _cachedFont;

        public static Font GetDefaultFont()
        {
            if (_cachedFont != null)
            {
                return _cachedFont;
            }

            // Prefer crisp native macOS/system sans-serif typography for high HUD readability
            string[] preferredFonts = { "SF Pro Text", "SF Pro Display", "Helvetica Neue", "Avenir Next", "Arial" };
            try
            {
                _cachedFont = Font.CreateDynamicFontFromOSFont(preferredFonts, 18);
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

        public static RectTransform CreatePanel(string name, Transform parent, Color backgroundColor)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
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

            Shadow shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(1f, -1f);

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
            img.color = normalColor;
            img.raycastTarget = true;

            Button btn = go.GetComponent<Button>();
            btn.interactable = true;
            btn.targetGraphic = img;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            ApplyButtonColors(btn, normalColor);
            AddPanelBorder(go.GetComponent<RectTransform>(), new Color(0.45f, 0.65f, 0.85f, 0.35f), 1.0f);

            labelText = CreateText("Label", go.transform, label, fontSize, TextPrimary, FontStyle.Bold, TextAnchor.MiddleCenter);
            StretchToParent(labelText.rectTransform, 4f, 4f, 2f, 2f);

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
            rootRect.sizeDelta = new Vector2(0f, 22f);

            RectTransform bgRect = CreatePanel("Background", root.transform, new Color(0.15f, 0.18f, 0.24f, 1f));
            bgRect.GetComponent<Image>().raycastTarget = false;
            bgRect.anchorMin = new Vector2(0f, 0.34f);
            bgRect.anchorMax = new Vector2(1f, 0.66f);
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(root.transform, false);
            RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.34f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.66f);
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
            handleRect.sizeDelta = new Vector2(14f, 0f);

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
