using UnityEngine;

namespace Project.UI.Combat
{
internal static class CrosshairSprites
{
    private const int TEXTURE_SIZE = 64;
    private const float PIXELS_PER_UNIT = 100f;

    private static Sprite _circle;

    public static Sprite Circle => _circle ? _circle : _circle = CreateCircle();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _circle = null;
    }

    private static Sprite CreateCircle()
    {
        var texture = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE, TextureFormat.RGBA32, false)
        {
            name = "CrosshairCircle",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

        float center = (TEXTURE_SIZE - 1) * 0.5f;
        float radius = TEXTURE_SIZE * 0.5f - 1f;
        var pixels = new Color32[TEXTURE_SIZE * TEXTURE_SIZE];

        for (int y = 0; y < TEXTURE_SIZE; y++)
        {
            for (int x = 0; x < TEXTURE_SIZE; x++)
            {
                float distance = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                byte alpha = (byte)(Mathf.Clamp01(radius - distance + 0.5f) * 255f);
                pixels[y * TEXTURE_SIZE + x] = new Color32(255, 255, 255, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        var sprite = Sprite.Create(texture, new Rect(0, 0, TEXTURE_SIZE, TEXTURE_SIZE), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
}
