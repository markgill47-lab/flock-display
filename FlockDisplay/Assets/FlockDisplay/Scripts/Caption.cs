using UnityEngine;
using UnityEngine.UI;

namespace FlockDisplay
{
    /// <summary>
    /// One dim line of text in the bottom-left corner, for example "Seed 48213 | Day 12".
    /// A Screen Space Overlay canvas draws after post-processing, so bloom and tonemapping do not touch it.
    /// The text changes at most once an hour, so the canvas never rebuilds in between.
    /// </summary>
    public sealed class Caption
    {
        const float Margin = 28f;
        const int ShiftSteps = 5;       // 5 x 5 positions
        const float ShiftPixels = 3f;   // up to 12 pixels each way

        readonly GameObject root;
        readonly Canvas canvas;
        readonly Text text;
        readonly RectTransform rect;

        public bool Visible
        {
            get => canvas.enabled;
            set => canvas.enabled = value;
        }

        public Caption(int screenHeight)
        {
            root = new GameObject("Caption");
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(root.transform, false);
            text = textGo.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = Mathf.Max(14, Mathf.RoundToInt(screenHeight / 72f));
            text.color = new Color(1f, 1f, 1f, 0.25f);
            text.alignment = TextAnchor.LowerLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.sizeDelta = new Vector2(600f, 40f);
        }

        /// <summary>Sets the text and moves the caption a few pixels, by the hour, to protect the panel.</summary>
        public void Set(uint seed, int day, int hour)
        {
            text.text = "Seed " + seed + " | Day " + day;
            int step = ((hour % (ShiftSteps * ShiftSteps)) + ShiftSteps * ShiftSteps) % (ShiftSteps * ShiftSteps);
            rect.anchoredPosition = new Vector2(
                Margin + (step % ShiftSteps) * ShiftPixels,
                Margin + (step / ShiftSteps) * ShiftPixels);
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }
    }
}
