using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Combat
{
/// <summary>
/// Turns a <see cref="CrosshairStyle"/> into uGUI elements and moves them outward as spread grows.
/// Rebuilding is for style changes only; per-frame work is just <see cref="Layout"/>.
/// </summary>
internal sealed class CrosshairRenderer
{
    private struct RadialElement
    {
        public RectTransform Root;
        public Vector2 Direction;
        public float Gap;
        public float SpreadScale;
    }

    private readonly RectTransform _container;
    private readonly List<RadialElement> _radial = new(8);

    public CrosshairRenderer(Transform parent)
    {
        var go = new GameObject("Crosshair Elements", typeof(RectTransform));
        _container = (RectTransform)go.transform;
        _container.SetParent(parent, false);
        _container.anchorMin = _container.anchorMax = new Vector2(0.5f, 0.5f);
        _container.anchoredPosition = Vector2.zero;
        _container.sizeDelta = Vector2.zero;
    }

    public void Build(CrosshairStyle style, Color? tint)
    {
        Clear();

        var parts = style.Parts;
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part == null) continue;

            Color color = ResolveColor(style, part, tint);
            if (part.Type == CrosshairPart.PartType.Dot) BuildDot(style, part, color);
            else BuildLines(style, part, color);
        }

        Layout(0f);
    }

    public void Layout(float extraGap)
    {
        for (int i = 0; i < _radial.Count; i++)
        {
            var element = _radial[i];
            element.Root.anchoredPosition = element.Direction * (element.Gap + extraGap * element.SpreadScale);
        }
    }

    private void Clear()
    {
        _radial.Clear();
        for (int i = _container.childCount - 1; i >= 0; i--)
            Object.Destroy(_container.GetChild(i).gameObject);
    }

    private static Color ResolveColor(CrosshairStyle style, CrosshairPart part, Color? tint)
    {
        Color color = part.UseColorOverride ? part.ColorOverride : tint ?? style.Color;
        color.a *= style.Opacity;
        return color;
    }

    private void BuildLines(CrosshairStyle style, CrosshairPart part, Color color)
    {
        float scale = style.Scale;

        for (int i = 0; i < part.Count; i++)
        {
            float angle = part.StartAngle + i * part.AngleStep;
            float radians = angle * Mathf.Deg2Rad;

            // Pivot at the inner end, so the line grows outward from its gap and rotation is just the angle.
            var root = CreateRect("Line", pivot: new Vector2(0.5f, 0f));
            root.sizeDelta = new Vector2(part.Thickness * scale, part.Length * scale);
            root.localRotation = Quaternion.Euler(0f, 0f, -angle);
            AddOutlineAndFill(root, style, null, color);

            _radial.Add(new RadialElement
            {
                Root = root,
                Direction = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)),
                Gap = part.Gap * scale,
                SpreadScale = part.SpreadScale
            });
        }
    }

    private void BuildDot(CrosshairStyle style, CrosshairPart part, Color color)
    {
        var root = CreateRect("Dot", pivot: new Vector2(0.5f, 0.5f));
        root.sizeDelta = Vector2.one * (part.DotSize * style.Scale);

        Sprite sprite = part.Shape == CrosshairPart.DotShape.Circle ? CrosshairSprites.Circle : null;
        AddOutlineAndFill(root, style, sprite, color);
    }

    private RectTransform CreateRect(string name, Vector2 pivot)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(_container, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = pivot;
        return rect;
    }

    private static void AddOutlineAndFill(RectTransform root, CrosshairStyle style, Sprite sprite, Color fillColor)
    {
        float outline = style.OutlineThickness * style.Scale;
        if (outline > 0f)
        {
            Color outlineColor = style.OutlineColor;
            outlineColor.a *= style.Opacity;
            CreateStretchedImage("Outline", root, sprite, outlineColor, inset: outline);
        }

        CreateStretchedImage("Fill", root, sprite, fillColor, inset: 0f);
    }

    private static void CreateStretchedImage(string name, RectTransform parent, Sprite sprite, Color color, float inset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(-inset, -inset);
        rect.offsetMax = new Vector2(inset, inset);

        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
    }
}
}
