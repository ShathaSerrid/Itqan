using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shared look for world-space station UI (poster, ECG screen) so it matches
/// ITQANWelcomeUI: cream cards, brown type, teal interaction accents, rounded geometry, Poppins.
/// </summary>
public static class ITQANUiKit
{
    // Official ITQAN palette (brand/tokens.json): cream surfaces, brown type and
    // brand marks, teal only for interactive, selected and progress states.
    public static readonly Color Ink = Hex("#552D18");          // brand brown
    public static readonly Color InkSoft = Hex("#6B4733");      // brown-700
    public static readonly Color Muted = Hex("#7A5A47");        // brown-600, 5.7:1 on cream
    public static readonly Color Brand = Ink;
    public static readonly Color BrandTint = Hex("#F0E5D8");
    public static readonly Color Accent = Hex("#1E797B");       // brand teal
    public static readonly Color AccentText = Hex("#17676A");   // teal for text on tints, 5.6:1
    public static readonly Color AccentTint = Hex("#E3EFED");
    public static readonly Color Surface = Hex("#F9F4EC");      // brand cream
    public static readonly Color SurfaceRaised = Hex("#FFFDF9");
    public static readonly Color Line = Hex("#D9C8B4");
    public static readonly Color Sand = Hex("#EFE5D8");
    public static readonly Color Sage = Hex("#5E7D5A");         // status: pass / complete
    public static readonly Color SageTint = Hex("#E3ECDD");
    public static readonly Color Shadow = new Color(0.33f, 0.18f, 0.09f, 0.26f);

    private static Sprite card, chip, pill, shadow;
    public static Sprite Card => card != null ? card : card = MakeRoundedSprite(28);
    public static Sprite Chip => chip != null ? chip : chip = MakeRoundedSprite(14);
    public static Sprite Pill => pill != null ? pill : pill = MakeRoundedSprite(64);
    public static Sprite SoftShadow => shadow != null ? shadow : shadow = MakeRoundedSprite(44, 30f);

    private static TMP_FontAsset poppinsRegular, poppinsSemiBold;

    internal static Font PoppinsSource(bool semiBold) =>
        Resources.Load<Font>(semiBold ? "ITQANBrand/Poppins-SemiBold" : "ITQANBrand/Poppins-Regular");

    internal static TMP_FontAsset Poppins(bool semiBold)
    {
        if (semiBold) return ResolvePoppins(ref poppinsSemiBold, true);
        return ResolvePoppins(ref poppinsRegular, false);
    }

    private static TMP_FontAsset ResolvePoppins(ref TMP_FontAsset cached, bool semiBold)
    {
        if (cached != null) return cached;
        Font source = PoppinsSource(semiBold);
        if (source == null) return null;
        cached = TMP_FontAsset.CreateFontAsset(source);
        if (cached != null && TMP_Settings.defaultFontAsset != null)
        {
            cached.fallbackFontAssetTable ??= new System.Collections.Generic.List<TMP_FontAsset>();
            cached.fallbackFontAssetTable.Add(TMP_Settings.defaultFontAsset);
        }
        return cached;
    }

    public static TMP_FontAsset Resolve(TMP_FontAsset preferred)
    {
        if (preferred != null && preferred.material != null) return preferred;
        return TMP_Settings.defaultFontAsset;
    }

    public static GameObject NewUiObject(string name, Transform parent, Vector2 size, Vector2 position, params System.Type[] components)
    {
        var types = new System.Type[components.Length + 1];
        types[0] = typeof(RectTransform);
        components.CopyTo(types, 1);
        var obj = new GameObject(name, types);
        obj.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        obj.layer = parent != null ? parent.gameObject.layer : 0;
        var rect = (RectTransform)obj.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return obj;
    }

    public static Image Panel(string name, Transform parent, Vector2 size, Vector2 position, Color color, Sprite sprite)
    {
        var image = NewUiObject(name, parent, size, position, typeof(Image)).GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        if (sprite != null)
        {
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
        }
        return image;
    }

    /// <summary>Card with soft shadow and hairline border, like the welcome screens.</summary>
    public static Image CardPanel(string name, Transform parent, Vector2 size, Vector2 position, Color fill)
    {
        Panel(name + " Shadow", parent, size + new Vector2(44f, 44f), position + new Vector2(0f, -14f), Shadow, SoftShadow);
        Panel(name + " Border", parent, size + new Vector2(4f, 4f), position, Line, Card);
        return Panel(name, parent, size, position, fill, Card);
    }

    public static TextMeshProUGUI Text(string name, Transform parent, string text, TMP_FontAsset font, float size,
        Color color, Vector2 position, Vector2 box, TextAlignmentOptions alignment, FontStyles style = FontStyles.Normal)
    {
        var t = NewUiObject(name, parent, box, position).AddComponent<TextMeshProUGUI>();
        TMP_FontAsset resolved = Resolve(font);
        if (resolved != null) t.font = resolved;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = color;
        t.alignment = alignment;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        return t;
    }

    private static Sprite MakeRoundedSprite(int radius, float feather = 1f)
    {
        const int size = 128;
        radius = Mathf.Clamp(radius, 1, size / 2);
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = Mathf.Max(radius - x - 0.5f, 0f, x - (size - radius) + 0.5f);
            float dy = Mathf.Max(radius - y - 0.5f, 0f, y - (size - radius) + 0.5f);
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            float alpha = feather <= 1f
                ? 1f - EdgeStep(radius - 0.5f, radius + 0.5f, dist)
                : 1f - EdgeStep(radius - feather, radius, dist);
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f));
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        float border = Mathf.Min(radius, size / 2 - 1);
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }

    private static float EdgeStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
        return c;
    }
}
