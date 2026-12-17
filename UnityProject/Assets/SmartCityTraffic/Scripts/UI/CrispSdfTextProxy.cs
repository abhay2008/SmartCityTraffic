using UnityEngine;
using UnityEngine.UI;

namespace SmartCityTraffic.UI
{
    /// <summary>
    /// Renders a crystal-clear 3x supersampled HiDPI text overlay for any UnityEngine.UI.Text
    /// element while preserving 100% of serialized references, LayoutGroup/ContentSizeFitter
    /// sizing, and public UI.Text API compatibility — with zero TMP_Settings dependency.
    /// </summary>
    [DisallowMultipleComponent]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class CrispSdfTextProxy : MonoBehaviour
    {
        private const int SupersampleFactor = 3;

        private Text _sourceText;
        private Text _hiResText;
        private string _lastSyncedText;
        private Color _lastSyncedColor;
        private int _lastSyncedFontSize = -1;
        private FontStyle _lastSyncedStyle;
        private TextAnchor _lastSyncedAlignment;

        public static CrispSdfTextProxy AttachOrRefresh(Text sourceText)
        {
            if (sourceText == null)
            {
                return null;
            }

            CrispSdfTextProxy proxy = sourceText.GetComponent<CrispSdfTextProxy>();
            if (proxy == null)
            {
                proxy = sourceText.gameObject.AddComponent<CrispSdfTextProxy>();
            }

            proxy.InitializeAndSync();
            return proxy;
        }

        private void Awake()
        {
            InitializeAndSync();
        }

        private void OnEnable()
        {
            InitializeAndSync();
        }

        private void LateUpdate()
        {
            if (_sourceText == null || _hiResText == null)
            {
                return;
            }

            // Keep legacy 1x bitmap mesh culled while preserving LayoutElement / ContentSizeFitter sizing
            if (!_sourceText.canvasRenderer.cull)
            {
                _sourceText.canvasRenderer.cull = true;
            }

            SyncIfChanged();
        }

        public void InitializeAndSync()
        {
            if (_sourceText == null)
            {
                _sourceText = GetComponent<Text>();
            }

            if (_sourceText == null)
            {
                return;
            }

            // Disable muddy legacy 1x drop shadow if present on the source Text object
            Shadow legacyShadow = GetComponent<Shadow>();
            if (legacyShadow != null && !(legacyShadow is Outline))
            {
                legacyShadow.enabled = false;
            }

            // Clean up any leftover TMP child from earlier iterations
            Transform oldTmp = transform.Find("__CrispTMP");
            if (oldTmp != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(oldTmp.gameObject);
                }
                else
                {
                    DestroyImmediate(oldTmp.gameObject);
                }
            }

            if (_hiResText == null)
            {
                Transform existingChild = transform.Find("__CrispText3x");
                if (existingChild != null)
                {
                    _hiResText = existingChild.GetComponent<Text>();
                }
            }

            if (_hiResText == null)
            {
                GameObject hiResGo = new GameObject("__CrispText3x", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
                hiResGo.transform.SetParent(transform, false);

                LayoutElement ignoreLayout = hiResGo.AddComponent<LayoutElement>();
                ignoreLayout.ignoreLayout = true;

                RectTransform hiRect = hiResGo.GetComponent<RectTransform>();
                // Anchors [-1..2] expand unscaled bounds to exact 3x width & 3x height centered on parent;
                // scaling by 1/3 maps it back to exact 1:1 parent bounds with 3x glyph pixel density.
                float halfExtra = (SupersampleFactor - 1f) * 0.5f;
                hiRect.anchorMin = new Vector2(-halfExtra, -halfExtra);
                hiRect.anchorMax = new Vector2(1f + halfExtra, 1f + halfExtra);
                hiRect.pivot = new Vector2(0.5f, 0.5f);
                hiRect.offsetMin = Vector2.zero;
                hiRect.offsetMax = Vector2.zero;
                float invScale = 1f / SupersampleFactor;
                hiRect.localScale = new Vector3(invScale, invScale, 1f);

                _hiResText = hiResGo.GetComponent<Text>();
            }

            _hiResText.font = UiStyleHelper.GetDefaultFont();
            _hiResText.raycastTarget = false;
            _hiResText.supportRichText = _sourceText.supportRichText;
            _hiResText.resizeTextForBestFit = false;
            _hiResText.alignByGeometry = false;
            _hiResText.lineSpacing = _sourceText.lineSpacing;
            _hiResText.horizontalOverflow = _sourceText.horizontalOverflow;
            _hiResText.verticalOverflow = _sourceText.verticalOverflow;

            _sourceText.canvasRenderer.cull = true;
            ForceSync();
        }

        private void ForceSync()
        {
            _lastSyncedFontSize = -1;
            SyncIfChanged();
        }

        private void SyncIfChanged()
        {
            string srcText = _sourceText.text ?? string.Empty;
            if (!ReferenceEquals(_lastSyncedText, srcText) && _lastSyncedText != srcText)
            {
                _lastSyncedText = srcText;
                _hiResText.text = srcText;
            }

            Color srcColor = _sourceText.color;
            if (_lastSyncedColor != srcColor)
            {
                _lastSyncedColor = srcColor;
                _hiResText.color = srcColor;
            }

            int srcSize = _sourceText.fontSize;
            if (_lastSyncedFontSize != srcSize)
            {
                _lastSyncedFontSize = srcSize;
                _hiResText.fontSize = Mathf.Max(12, srcSize * SupersampleFactor);
            }

            FontStyle srcStyle = _sourceText.fontStyle;
            if (_lastSyncedStyle != srcStyle)
            {
                _lastSyncedStyle = srcStyle;
                _hiResText.fontStyle = srcStyle;
            }

            TextAnchor srcAlign = _sourceText.alignment;
            if (_lastSyncedAlignment != srcAlign)
            {
                _lastSyncedAlignment = srcAlign;
                _hiResText.alignment = srcAlign;
            }
        }
    }
}
