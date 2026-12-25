using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Подсказка по клавиатурным командам кабины (показывается при удержании ~).
/// Строит UGUI-панель в верхнем левом углу в том же стиле, что и PauseMenuUIBuilder:
/// тёмная скруглённая панель, акцентная рамка, заголовок с подсветкой и keycap-плашки.
/// Панель не интерактивная и не перехватывает ввод.
/// Масштабируется под разрешение экрана через CanvasScaler.
/// </summary>
public class CabinControlsHintUI : MonoBehaviour
{
    [Header("Layout")]
    [SerializeField] private Vector2 referenceResolution = new Vector2(1920f, 1080f);
    [Tooltip("0 — масштаб по ширине, 1 — по высоте, 0.5 — компромисс для любых соотношений сторон.")]
    [SerializeField, Range(0f, 1f)] private float matchWidthOrHeight = 0.5f;
    [SerializeField] private Vector2 cornerOffset = new Vector2(24f, -24f);
    [SerializeField] private int canvasSortingOrder = 90;
    [Tooltip("Общий размер интерфейса относительно базовой вёрстки. 1.22 ≈ на 22% крупнее.")]
    [SerializeField, Range(0.5f, 2f)] private float interfaceScale = 1.22f;

    [Header("Style")]
    [SerializeField] private Font font;
    [SerializeField] private float cornerRadius = 22f;
    [SerializeField] private Color panelColor = new Color(0.07f, 0.09f, 0.15f, 0.94f);
    [SerializeField] private Color accentColor = new Color(0.42f, 0.72f, 1f, 1f);
    [SerializeField] private Color textColor = new Color(0.94f, 0.96f, 1f, 1f);

    [Header("Text")]
    [SerializeField] private string titleText = "УПРАВЛЕНИЕ КЛАВИАТУРОЙ";
    [SerializeField] private string subtitleText = "Удерживайте ~ — подсказка по клавишам";
    [SerializeField] private int titleFontSize = 24;
    [SerializeField] private int subtitleFontSize = 15;
    [SerializeField] private int keyFontSize = 15;
    [SerializeField] private int descriptionFontSize = 17;

    // Базовая вёрстка (до применения interfaceScale).
    private const float PanelWidth = 610f;
    private const float PanelHeight = 456f;
    private const float PaddingX = 26f;
    private const float RowsTop = 102f;
    private const float RowHeight = 38f;
    private const float RowSpacing = 4f;
    private const float KeyColumnWidth = 172f;
    private const float KeyChipHeight = 30f;
    private const float DescriptionGap = 14f;

    private static readonly string[,] HintRows =
    {
        { "1 / 2 / 3 / 4", "Тормоз / выбег / ход 1 / ход 2" },
        { "R / F", "Рычаг тяги: вверх / вниз" },
        { "A / S / D", "Реверсор: назад / нейтраль / вперёд" },
        { "Q / E", "Левые / правые двери" },
        { "T", "Стрелка (налево / направо)" },
        { "G / B", "Сцепить / расцепить вагон" },
        { "Space", "Взаимодействие с объектом по центру" },
        { "Стрелки", "Поворот камеры" }
    };

    private Canvas _canvas;
    private CanvasGroup _panelGroup;
    private bool _visible;
    private float _layoutScale = 1f;

    private Sprite _roundedPanelSprite;
    private Sprite _roundedPanelBorderSprite;
    private Sprite _roundedChipSprite;
    private Sprite _roundedChipBorderSprite;
    private Sprite _radialGlowSprite;

    public bool IsVisible => _visible;

    private float S(float value) => value * _layoutScale;
    private int SInt(int value) => Mathf.Max(1, Mathf.RoundToInt(value * _layoutScale));

    private void Awake()
    {
        _layoutScale = Mathf.Max(0.1f, interfaceScale);
        GenerateVisualAssets();
        BuildUI();
        SetVisible(false);
    }

    private void OnDestroy()
    {
        if (_canvas != null)
        {
            if (Application.isPlaying) Destroy(_canvas.gameObject);
            else DestroyImmediate(_canvas.gameObject);
        }

        DestroySpriteAndTexture(_roundedPanelSprite);
        DestroySpriteAndTexture(_roundedPanelBorderSprite);
        DestroySpriteAndTexture(_roundedChipSprite);
        DestroySpriteAndTexture(_roundedChipBorderSprite);
        DestroySpriteAndTexture(_radialGlowSprite);
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (_panelGroup != null)
            _panelGroup.alpha = visible ? 1f : 0f;
    }

    private void BuildUI()
    {
        var canvasGO = new GameObject("CabinControlsHintCanvas",
            typeof(Canvas), typeof(CanvasScaler));

        // Делаем Canvas корневым, чтобы поворот/масштаб камеры и поезда
        // не влияли на экранную панель и её масштабирование под разрешение.
        _canvas = canvasGO.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = canvasSortingOrder;

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = matchWidthOrHeight;

        var panelGO = new GameObject("HintPanel",
            typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        panelGO.transform.SetParent(canvasGO.transform, false);

        var panelRT = (RectTransform)panelGO.transform;
        panelRT.anchorMin = panelRT.anchorMax = new Vector2(0f, 1f);
        panelRT.pivot = new Vector2(0f, 1f);
        panelRT.anchoredPosition = cornerOffset;
        panelRT.sizeDelta = new Vector2(S(PanelWidth), S(PanelHeight));

        _panelGroup = panelGO.GetComponent<CanvasGroup>();
        _panelGroup.alpha = 0f;
        _panelGroup.interactable = false;
        _panelGroup.blocksRaycasts = false;

        var background = panelGO.GetComponent<Image>();
        background.sprite = _roundedPanelSprite;
        background.type = Image.Type.Sliced;
        background.color = panelColor;
        background.raycastTarget = false;

        // Мягкая акцентная подсветка в правом верхнем углу панели.
        var glowGO = new GameObject("PanelGlow", typeof(RectTransform), typeof(Image));
        glowGO.transform.SetParent(panelRT, false);
        var glowRT = (RectTransform)glowGO.transform;
        glowRT.anchorMin = glowRT.anchorMax = new Vector2(1f, 1f);
        glowRT.pivot = new Vector2(1f, 1f);
        glowRT.anchoredPosition = new Vector2(S(-10f), S(-8f));
        glowRT.sizeDelta = new Vector2(S(260f), S(190f));
        var glowImg = glowGO.GetComponent<Image>();
        glowImg.sprite = _radialGlowSprite;
        glowImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.15f);
        glowImg.raycastTarget = false;

        var borderGO = new GameObject("PanelBorder", typeof(RectTransform), typeof(Image));
        borderGO.transform.SetParent(panelRT, false);
        var borderRT = (RectTransform)borderGO.transform;
        borderRT.anchorMin = Vector2.zero;
        borderRT.anchorMax = Vector2.one;
        borderRT.offsetMin = borderRT.offsetMax = Vector2.zero;
        var borderImg = borderGO.GetComponent<Image>();
        borderImg.sprite = _roundedPanelBorderSprite;
        borderImg.type = Image.Type.Sliced;
        borderImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.34f);
        borderImg.raycastTarget = false;

        BuildHeader(panelRT);
        BuildRows(panelRT);
    }

    private void BuildHeader(RectTransform panel)
    {
        var headerGlowGO = new GameObject("HeaderGlow", typeof(RectTransform), typeof(Image));
        headerGlowGO.transform.SetParent(panel, false);
        var headerGlowRT = (RectTransform)headerGlowGO.transform;
        headerGlowRT.anchorMin = headerGlowRT.anchorMax = new Vector2(0f, 1f);
        headerGlowRT.pivot = new Vector2(0f, 1f);
        headerGlowRT.anchoredPosition = new Vector2(S(PaddingX - 20f), S(-10f));
        headerGlowRT.sizeDelta = new Vector2(S(360f), S(84f));
        var headerGlowImg = headerGlowGO.GetComponent<Image>();
        headerGlowImg.sprite = _radialGlowSprite;
        headerGlowImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.10f);
        headerGlowImg.raycastTarget = false;

        var title = CreateLabel(panel, "Title", titleText,
            new Vector2(S(PaddingX), S(-18f)),
            new Vector2(S(PanelWidth - PaddingX * 2f), S(34f)),
            SInt(titleFontSize), accentColor, TextAnchor.MiddleLeft);
        title.fontStyle = FontStyle.Bold;

        CreateLabel(panel, "Subtitle", subtitleText,
            new Vector2(S(PaddingX), S(-50f)),
            new Vector2(S(PanelWidth - PaddingX * 2f), S(24f)),
            SInt(subtitleFontSize), new Color(textColor.r, textColor.g, textColor.b, 0.66f),
            TextAnchor.MiddleLeft);

        var lineGO = new GameObject("HeaderLine", typeof(RectTransform), typeof(Image));
        lineGO.transform.SetParent(panel, false);
        var lineRT = (RectTransform)lineGO.transform;
        lineRT.anchorMin = lineRT.anchorMax = new Vector2(0.5f, 1f);
        lineRT.pivot = new Vector2(0.5f, 0.5f);
        lineRT.anchoredPosition = new Vector2(0f, S(-84f));
        lineRT.sizeDelta = new Vector2(S(240f), S(2f));
        var lineImg = lineGO.GetComponent<Image>();
        lineImg.sprite = _roundedChipSprite;
        lineImg.type = Image.Type.Sliced;
        lineImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.45f);
        lineImg.raycastTarget = false;
    }

    private void BuildRows(RectTransform panel)
    {
        int rowCount = HintRows.GetLength(0);
        float descriptionX = PaddingX + KeyColumnWidth + DescriptionGap;
        float descriptionWidth = PanelWidth - PaddingX - descriptionX;

        for (int i = 0; i < rowCount; i++)
        {
            float rowTop = RowsTop + i * (RowHeight + RowSpacing);

            CreateKeyChip(panel, HintRows[i, 0],
                new Vector2(S(PaddingX), -S(rowTop + (RowHeight - KeyChipHeight) * 0.5f)));

            var description = CreateLabel(panel, $"Action_{i}", HintRows[i, 1],
                new Vector2(S(descriptionX), -S(rowTop)),
                new Vector2(S(descriptionWidth), S(RowHeight)),
                SInt(descriptionFontSize), new Color(textColor.r, textColor.g, textColor.b, 0.93f),
                TextAnchor.MiddleLeft);
            description.resizeTextForBestFit = true;
            description.resizeTextMinSize = SInt(13);
            description.resizeTextMaxSize = SInt(descriptionFontSize);

            if (i < rowCount - 1)
            {
                var sepGO = new GameObject("Separator", typeof(RectTransform), typeof(Image));
                sepGO.transform.SetParent(panel, false);
                var sepRT = (RectTransform)sepGO.transform;
                sepRT.anchorMin = sepRT.anchorMax = new Vector2(0f, 1f);
                sepRT.pivot = new Vector2(0f, 1f);
                sepRT.anchoredPosition = new Vector2(
                    S(PaddingX),
                    -S(rowTop + RowHeight + RowSpacing * 0.5f));
                sepRT.sizeDelta = new Vector2(S(PanelWidth - PaddingX * 2f), S(1f));
                var sepImg = sepGO.GetComponent<Image>();
                sepImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.10f);
                sepImg.raycastTarget = false;
            }
        }
    }

    private void CreateKeyChip(RectTransform panel, string keys, Vector2 topLeftPosition)
    {
        var chipGO = new GameObject("KeyChip", typeof(RectTransform), typeof(Image));
        chipGO.transform.SetParent(panel, false);
        var chipRT = (RectTransform)chipGO.transform;
        chipRT.anchorMin = chipRT.anchorMax = new Vector2(0f, 1f);
        chipRT.pivot = new Vector2(0f, 1f);
        chipRT.anchoredPosition = topLeftPosition;
        chipRT.sizeDelta = new Vector2(S(KeyColumnWidth), S(KeyChipHeight));

        var chipImg = chipGO.GetComponent<Image>();
        chipImg.sprite = _roundedChipSprite;
        chipImg.type = Image.Type.Sliced;
        chipImg.color = Color.Lerp(panelColor, accentColor, 0.22f);
        chipImg.raycastTarget = false;

        var chipBorderGO = new GameObject("ChipBorder", typeof(RectTransform), typeof(Image));
        chipBorderGO.transform.SetParent(chipRT, false);
        var chipBorderRT = (RectTransform)chipBorderGO.transform;
        chipBorderRT.anchorMin = Vector2.zero;
        chipBorderRT.anchorMax = Vector2.one;
        chipBorderRT.offsetMin = chipBorderRT.offsetMax = Vector2.zero;
        var chipBorderImg = chipBorderGO.GetComponent<Image>();
        chipBorderImg.sprite = _roundedChipBorderSprite;
        chipBorderImg.type = Image.Type.Sliced;
        chipBorderImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.42f);
        chipBorderImg.raycastTarget = false;

        var keyLabel = CreateLabel(chipRT, "KeyLabel", keys,
            Vector2.zero, Vector2.zero, SInt(keyFontSize), textColor, TextAnchor.MiddleCenter);
        var keyRT = keyLabel.GetComponent<RectTransform>();
        keyRT.anchorMin = Vector2.zero;
        keyRT.anchorMax = Vector2.one;
        keyRT.offsetMin = new Vector2(S(6f), 0f);
        keyRT.offsetMax = new Vector2(-S(6f), 0f);
        keyLabel.fontStyle = FontStyle.Bold;
        keyLabel.resizeTextForBestFit = true;
        keyLabel.resizeTextMinSize = SInt(11);
        keyLabel.resizeTextMaxSize = SInt(keyFontSize);
    }

    private Text CreateLabel(Transform parent, string objName, string text,
        Vector2 topLeftPosition, Vector2 size, int fontSize, Color color, TextAnchor alignment)
    {
        var go = new GameObject(objName, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = topLeftPosition;
        rt.sizeDelta = size;

        var label = go.GetComponent<Text>();
        label.font = ResolveFont();
        label.text = text;
        label.alignment = alignment;
        label.color = color;
        label.fontSize = fontSize;
        label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        return label;
    }

    private Font ResolveFont()
    {
        if (font != null) return font;
#if UNITY_2022_2_OR_NEWER
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
        return Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
    }

    // ---------- Procedural visual assets (в стиле PauseMenuUIBuilder) ----------

    private void GenerateVisualAssets()
    {
        float s = _layoutScale;
        float panelRadius = Mathf.Clamp(cornerRadius * s * 1.35f, 16f, 64f);
        float chipRadius = 11f * s;

        _roundedPanelSprite = CreateRoundedRectSprite(192, panelRadius, 0f);
        _roundedPanelBorderSprite = CreateRoundedRectSprite(192, panelRadius, 2f * s);
        _roundedChipSprite = CreateRoundedRectSprite(96, chipRadius, 0f);
        _roundedChipBorderSprite = CreateRoundedRectSprite(96, chipRadius, 1.8f * s);
        _radialGlowSprite = CreateRadialGradientSprite(128, Color.white, new Color(1f, 1f, 1f, 0f));
    }

    private static Sprite CreateRoundedRectSprite(int texSize, float radiusPx, float borderThicknessPx)
    {
        var tex = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        float half = texSize * 0.5f;
        float r = Mathf.Clamp(radiusPx, 2f, half - 2f);
        float innerHalf = half - r;

        var px = new Color[texSize * texSize];
        for (int y = 0; y < texSize; y++)
        {
            for (int x = 0; x < texSize; x++)
            {
                float dx = Mathf.Max(Mathf.Abs((x + 0.5f) - half) - innerHalf, 0f);
                float dy = Mathf.Max(Mathf.Abs((y + 0.5f) - half) - innerHalf, 0f);
                float distFromRoundedBox = Mathf.Sqrt(dx * dx + dy * dy) - r;

                float alpha;
                if (borderThicknessPx > 0.01f)
                {
                    float outerMask = Mathf.Clamp01(0.5f - distFromRoundedBox);
                    float innerEdge = -borderThicknessPx;
                    float innerMask = Mathf.Clamp01(0.5f - (innerEdge - distFromRoundedBox));
                    alpha = outerMask * (1f - innerMask);
                }
                else
                {
                    alpha = Mathf.Clamp01(0.5f - distFromRoundedBox);
                }

                px[y * texSize + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(px);
        tex.Apply();

        int border = Mathf.Clamp(Mathf.RoundToInt(r), 4, texSize / 2 - 2);
        return Sprite.Create(tex, new Rect(0, 0, texSize, texSize), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(border, border, border, border));
    }

    private static Sprite CreateRadialGradientSprite(int size, Color inner, Color outer)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        float c = size * 0.5f;
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) - c;
                float dy = (y + 0.5f) - c;
                float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) / c);
                px[y * size + x] = Color.Lerp(inner, outer, d);
            }
        }

        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private static void DestroySpriteAndTexture(Sprite s)
    {
        if (s == null) return;
        var tex = s.texture;
        Destroy(s);
        if (tex != null) Destroy(tex);
    }
}
