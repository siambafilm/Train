using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[AddComponentMenu("Metro/Metro Navigator")]
[DisallowMultipleComponent]
[DefaultExecutionOrder(300)]
public class MetroNavigator : MonoBehaviour
{
    public static MetroNavigator Instance { get; private set; }
    public bool IsFullMapOpen => isFullOpen;

    /// <summary>Событие срабатывает в момент показа бегущей строки с анонсом станции.</summary>
    public event System.Action<StationData> OnStationAnnounced;

    [Header("Данные")]
    [SerializeField] private string mapResourceName = "metro_map";

    [Header("Ссылки")]
    [SerializeField] private MetroLineSwitcher lineSwitcher;
    [Tooltip("Камера игрока. Если пусто — Camera.main.")]
    [SerializeField] private Camera playerCamera;

    [Header("Цвета")]
    [SerializeField] private Color minimapBackground   = new(0.05f, 0.08f, 0.14f, 0.88f);
    [SerializeField] private Color fullMapBackground    = new(0.04f, 0.06f, 0.10f, 0.97f);
    [SerializeField] private Color backdropColor        = new(0f, 0f, 0f, 0.65f);
    [SerializeField] private Color playerTriangleColor  = new(1f, 0.85f, 0.20f, 1f);
    [SerializeField] private Color titleColor           = new(0.90f, 0.94f, 1f, 1f);

    [Header("Мини-карта")]
    [SerializeField] private Vector2 minimapSize    = new(240, 240);
    [SerializeField] private Vector2 minimapMargin  = new(18, 18);
    [SerializeField, Range(0.5f, 1f)] private float minimapFitPadding = 0.86f;
    [SerializeField] private float[] minimapZoomLevels = { 1f, 1.4f, 2f, 3f };
    [SerializeField, Range(0.2f, 0.8f)] private float minimapAnchorX = 0.5f;
    [SerializeField, Range(0.2f, 0.8f)] private float minimapAnchorY = 0.5f;

    [Header("Большая карта")]
    [SerializeField] private float fullMapPadding    = 60f;
    [SerializeField, Range(0.5f, 1f)] private float fullFitPadding = 0.86f;
    [SerializeField] private float fullZoomMin       = 0.4f;
    [SerializeField] private float fullZoomMax       = 6f;
    [SerializeField] private float fullZoomStep      = 1.15f;

    [Tooltip("Стартовый зум большой карты (множитель к fit-scale). 1 = вся карта, 2.5 = крупнее.")]
    [SerializeField] private float fullInitialZoom   = 2.5f;

    [Header("Анимация / замедление")]
    [SerializeField] private float openDuration  = 0.42f;
    [SerializeField] private float closeDuration = 0.28f;
    [SerializeField, Range(0.001f, 1f)] private float timeScaleOnOpen = 0.05f;

    [Header("Анонс станций (бегущая строка)")]
    [SerializeField] private bool enableStationAnnouncement = true;
    [SerializeField, Tooltip("Радиус срабатывания в мировых единицах (метрах)")]
    private float stationAnnounceRadius = 200f;
    [SerializeField, Tooltip("Кулдаун между разными анонсами, сек (по unscaledTime)")]
    private float stationAnnounceCooldown = 2f;
    [SerializeField, Tooltip("Формат текста: {0} — название станции")]
    private string stationAnnounceFormat = "Станция: {0}";
    [SerializeField, Tooltip("Анонсировать только станции активной линии")]
    private bool announceOnlyActiveLine = true;
    [SerializeField, Tooltip("Интервал проверки, сек")]
    private float announceCheckInterval = 0.1f;
    [SerializeField, Tooltip("Скорость прокрутки тикера для анонса, px/сек")]
    private float announceTickerSpeed = 400f;

    [Header("Звук анонса станции")]
    [SerializeField, Tooltip("Клип, проигрываемый при объявлении станции. Если пусто — звука не будет.")]
    private AudioClip stationAnnounceClip;
    [SerializeField, Range(0f, 1f), Tooltip("Громкость звука анонса.")]
    private float stationAnnounceVolume = 1f;
    [SerializeField, Tooltip("Играть звук, даже если AudioListener на паузе (ignoreListenerPause).")]
    private bool stationAnnounceIgnoreListenerPause = true;

    [Header("Подписи станций")]
    [SerializeField] private bool showStationLabels = true;
    [SerializeField] private int miniLabelFontSize = 15;
    [SerializeField] private int fullLabelFontSize = 16;
    [SerializeField] private Vector2 stationLabelOffset = new(14f, 6f);
    [SerializeField] private Color miniLabelColor = new(0.95f, 0.97f, 1f, 0.95f);
    [SerializeField] private Color fullLabelColor = new(0.95f, 0.97f, 1f, 1f);
    [SerializeField] private Color fullLabelBgColor = new(0.04f, 0.06f, 0.10f, 0.78f);

    private const int FontOversample = 4;

    private struct StationLabelEntry
    {
        public StationData station;
        public LineData line;
        public RectTransform rect;
        public Text text;
        public Image bg;
    }

    private readonly List<StationLabelEntry> miniLabels = new();
    private readonly List<StationLabelEntry> fullLabels = new();

    // состояние анонсера
    private StationData _lastAnnouncedStation;
    private float _lastAnnounceTime = -999f;
    private float _nextAnnounceCheck;
    private AudioSource _announceAudioSource;

    // ------- Состояние -------
    private MetroMapData data;
    private Canvas canvas;
    private RectTransform rootRect;

    private RectTransform miniPanel;
    private RectTransform miniMaskRect;
    private RectTransform miniContentRoot;
    private MetroMapRenderer miniRenderer;
    private RectTransform miniTriangle;
    private Image miniBgImage;
    private int miniZoomIndex;

    private RectTransform fullBackdrop;
    private Image fullBackdropImage;
    private RectTransform fullPanel;
    private RectTransform fullMaskRect;
    private RectTransform fullContentRoot;
    private MetroMapRenderer fullRenderer;
    private RectTransform fullTriangle;
    private Image fullBgImage;
    private Text fullTitle;

    private float fullZoom = 1f;
    private bool isDragging;
    private bool isFullOpen;
    private bool isTransitioning;
    private float prevTimeScale = 1f;

    private Vector2 bboxMin, bboxMax;
    private Vector2 mapCenter => (bboxMin + bboxMax) * 0.5f;

    private float miniFitScale = 1f;
    private float fullFitScale = 1f;

    private Vector2 lastMouseLocal;

    // TrainHUD save-state
    private bool _hudStateSaved;
    private bool _savedHudDotVisible;
    private bool _savedHudMenuVisible;
    private bool _savedHudHotkeyActive;

    // ------- Lifecycle -------

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        // Создаём собственный AudioSource для звука анонса, чтобы не зависеть от внешних компонентов.
        _announceAudioSource = gameObject.AddComponent<AudioSource>();
        _announceAudioSource.playOnAwake = false;
        _announceAudioSource.spatialBlend = 0f; // 2D-звук
        _announceAudioSource.loop = false;
        _announceAudioSource.volume = Mathf.Clamp01(stationAnnounceVolume);
        _announceAudioSource.ignoreListenerPause = stationAnnounceIgnoreListenerPause;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (lineSwitcher == null) lineSwitcher = FindObjectOfType<MetroLineSwitcher>();
        if (playerCamera  == null) playerCamera  = Camera.main;

        if (!LoadData()) return;

        ComputeBBox();
        BuildUI();
        RefreshActiveLine();
    }

    private void Update()
    {
        if (data == null) return;

        UpdatePlayerTriangle();
        UpdateStationLabelsTransform();

        // Видимость мини-карты: скрыта в паузе, при открытой большой карте и во время переходов.
        bool paused = IsGamePaused();
        bool shouldShowMini = !paused && !isFullOpen && !isTransitioning;
        if (miniPanel != null && miniPanel.gameObject.activeSelf != shouldShowMini)
            miniPanel.gameObject.SetActive(shouldShowMini);

        if (paused) return;

        if (!isFullOpen && !isTransitioning)
            UpdateStationAnnouncement();

        if (!isFullOpen && Input.GetKeyDown(KeyCode.F5))
            CycleMiniZoom();

        if (Input.GetKeyDown(KeyCode.M) && !isTransitioning)
        {
            if (isFullOpen) StartCoroutine(AnimateClose());
            else            StartCoroutine(AnimateOpen());
        }

        if (isFullOpen && !isTransitioning)
            HandleFullInput();

        if (!isFullOpen && !isTransitioning && miniPanel.gameObject.activeSelf)
            UpdateMiniTransform();
    }

    private static bool IsGamePaused()
    {
        var p = PauseMenu.PauseMenuController.Instance;
        return p != null && p.IsPaused;
    }

    // ------- Данные -------

    private bool LoadData()
    {
        var ta = Resources.Load<TextAsset>(mapResourceName);
        if (ta == null) { Debug.LogError($"[MetroNavigator] Resources/{mapResourceName}.json не найден"); return false; }
        data = JsonUtility.FromJson<MetroMapData>(ta.text);
        if (data == null || data.lines == null || data.lines.Length == 0)
        {
            Debug.LogError("[MetroNavigator] JSON пустой или без линий"); return false;
        }
        return true;
    }

    private void ComputeBBox()
    {
        bool first = true;
        foreach (var line in data.lines)
        {
            if (line.stations == null) continue;
            foreach (var st in line.stations)
            {
                Vector2 p = new(st.pos[0], st.pos[1]);
                if (first) { bboxMin = bboxMax = p; first = false; }
                else
                {
                    bboxMin = Vector2.Min(bboxMin, p);
                    bboxMax = Vector2.Max(bboxMax, p);
                }
            }
        }
        if (first) { bboxMin = new(-50, -50); bboxMax = new(50, 50); }
        if (bboxMax.x - bboxMin.x < 1f) bboxMax.x = bboxMin.x + 1f;
        if (bboxMax.y - bboxMin.y < 1f) bboxMax.y = bboxMin.y + 1f;
    }

    // ------- Построение UI -------

    private void BuildUI()
    {
        var canvasGO = new GameObject("MetroNavigatorCanvas");
        canvasGO.transform.SetParent(transform, false);
        canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGO.AddComponent<GraphicRaycaster>();
        rootRect = canvasGO.GetComponent<RectTransform>();

        BuildMini();
        BuildFull();
        BuildStationLabels();
        RefreshStationLabels();
    }

    private void BuildMini()
    {
        miniPanel = NewRect("MiniMapPanel", rootRect);
        miniPanel.anchorMin = miniPanel.anchorMax = new Vector2(1, 1);
        miniPanel.pivot = new Vector2(1, 1);
        miniPanel.sizeDelta = minimapSize;
        miniPanel.anchoredPosition = new Vector2(-minimapMargin.x, -minimapMargin.y);

        miniBgImage = NewImage("Background", miniPanel, minimapBackground);
        StretchFull(miniBgImage.rectTransform);

        miniMaskRect = NewRect("Mask", miniPanel);
        StretchFull(miniMaskRect, 4f);
        miniMaskRect.gameObject.AddComponent<RectMask2D>();

        miniContentRoot = NewRect("Content", miniMaskRect);
        miniContentRoot.anchorMin = miniContentRoot.anchorMax = new Vector2(0.5f, 0.5f);
        miniContentRoot.pivot = new Vector2(0.5f, 0.5f);
        miniContentRoot.sizeDelta = Vector2.zero;

        miniRenderer = BuildRenderer("MapRenderer", miniContentRoot);
        miniTriangle = BuildTriangle("PlayerTriangle", miniContentRoot);
    }

    private void BuildFull()
    {
        fullBackdrop = NewRect("FullBackdrop", rootRect);
        StretchFull(fullBackdrop);
        fullBackdropImage = fullBackdrop.gameObject.AddComponent<Image>();
        fullBackdropImage.color = new Color(backdropColor.r, backdropColor.g, backdropColor.b, 0f);
        fullBackdropImage.raycastTarget = true;
        fullBackdrop.gameObject.SetActive(false);

        fullPanel = NewRect("FullMapPanel", rootRect);
        fullPanel.anchorMin = fullPanel.anchorMax = new Vector2(0.5f, 0.5f);
        fullPanel.pivot = new Vector2(0.5f, 0.5f);
        fullPanel.sizeDelta = minimapSize;
        fullPanel.anchoredPosition = Vector2.zero;
        fullPanel.gameObject.SetActive(false);

        fullBgImage = NewImage("Background", fullPanel, fullMapBackground);
        StretchFull(fullBgImage.rectTransform);

        fullMaskRect = NewRect("Mask", fullPanel);
        StretchFull(fullMaskRect, 4f);
        fullMaskRect.gameObject.AddComponent<RectMask2D>();

        fullContentRoot = NewRect("Content", fullMaskRect);
        fullContentRoot.anchorMin = fullContentRoot.anchorMax = new Vector2(0.5f, 0.5f);
        fullContentRoot.pivot = new Vector2(0.5f, 0.5f);
        fullContentRoot.sizeDelta = Vector2.zero;

        fullRenderer = BuildRenderer("MapRenderer", fullContentRoot);
        fullTriangle = BuildTriangle("PlayerTriangle", fullContentRoot);

        var titleGO = new GameObject("Title", typeof(RectTransform));
        var titleRect = titleGO.GetComponent<RectTransform>();
        titleRect.SetParent(fullPanel, false);
        titleRect.anchorMin = new Vector2(0, 1);
        titleRect.anchorMax = new Vector2(1, 1);
        titleRect.pivot = new Vector2(0.5f, 1f);
        titleRect.sizeDelta = new Vector2(0, 60);
        titleRect.anchoredPosition = new Vector2(0, -8);
        fullTitle = titleGO.AddComponent<Text>();
        fullTitle.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        fullTitle.fontSize = 26;
        fullTitle.fontStyle = FontStyle.Bold;
        fullTitle.color = titleColor;
        fullTitle.alignment = TextAnchor.MiddleCenter;
        fullTitle.text = "";
    }

    private RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }

    private Image NewImage(string name, Transform parent, Color c)
    {
        var rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = c;
        img.raycastTarget = false;
        return img;
    }

    private void StretchFull(RectTransform rt, float padding = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(padding, padding);
        rt.offsetMax = new Vector2(-padding, -padding);
    }

    private MetroMapRenderer BuildRenderer(string name, Transform parent)
    {
        var rt = NewRect(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        // ОГРОМНЫЙ rect — Unity-овский куллинг Graphic-а идёт по rect, а не по вершинам.
        // Маленький rect (10×10) выпадал из вьюпорта при зуме/пане → весь меш переставал рисоваться.
        rt.sizeDelta = new Vector2(100000, 100000);
        rt.anchoredPosition = Vector2.zero;

        if (rt.gameObject.GetComponent<CanvasRenderer>() == null)
            rt.gameObject.AddComponent<CanvasRenderer>();

        var r = rt.gameObject.AddComponent<MetroMapRenderer>();
        r.raycastTarget = false;
        r.data = data;
        r.RefreshColors();
        return r;
    }

    private RectTransform BuildTriangle(string name, Transform parent)
    {
        var rt = NewRect(name, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(16, 16);
        rt.anchoredPosition = Vector2.zero;

        var img = rt.gameObject.AddComponent<Image>();
        img.color = playerTriangleColor;
        img.raycastTarget = false;
        img.sprite = CreateTriangleSprite();
        return rt;
    }

    private static Sprite CreateTriangleSprite()
    {
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        var pixels = new Color32[size * size];
        Vector2 c = new(size / 2f, size / 2f);
        float r = size * 0.45f;
        Vector2 p1 = c + new Vector2(0, r);
        Vector2 p2 = c + new Vector2(-r * 0.866f, -r * 0.5f);
        Vector2 p3 = c + new Vector2( r * 0.866f, -r * 0.5f);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Vector2 p = new(x + 0.5f, y + 0.5f);
            bool inside = PointInTri(p, p1, p2, p3);
            pixels[y * size + x] = inside
                ? new Color32(255, 255, 255, 255)
                : new Color32(0, 0, 0, 0);
        }
        tex.SetPixels32(pixels); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private static bool PointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float s = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
        float t = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
        if ((s < 0) != (t < 0) && s != 0 && t != 0) return false;
        float d = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
        return d == 0 || (d < 0) == (s + t <= 0);
    }

    // ------- Синхронизация с активной линией -------

    private void RefreshActiveLine()
    {
        string id = lineSwitcher != null ? lineSwitcher.CurrentLineId : null;
        if (string.IsNullOrEmpty(id) && data.lines.Length > 0) id = data.lines[0].id;

        miniRenderer.activeLineId = id;
        miniRenderer.SetVerticesDirty();
        fullRenderer.activeLineId = id;
        fullRenderer.SetVerticesDirty();

        foreach (var l in data.lines)
            if (l.id == id) { fullTitle.text = string.IsNullOrEmpty(l.name) ? l.id : l.name; break; }

        miniFitScale = ComputeFitScale(minimapSize.x * minimapFitPadding, minimapSize.y * minimapFitPadding);
        fullFitScale = ComputeFitScale(GetFullFrameWidth() * fullFitPadding, GetFullFrameHeight() * fullFitPadding);

        if (!isFullOpen && !isTransitioning) UpdateMiniTransform();

        RefreshStationLabels();
    }

    private float ComputeFitScale(float w, float h)
    {
        float bw = Mathf.Max(1f, bboxMax.x - bboxMin.x);
        float bh = Mathf.Max(1f, bboxMax.y - bboxMin.y);
        return Mathf.Min(w / bw, h / bh);
    }

    private float GetFullFrameWidth()  => rootRect.rect.width  - fullMapPadding * 2f;
    private float GetFullFrameHeight() => rootRect.rect.height - fullMapPadding * 2f;

    // ------- Мини-карта: трансформ -------

    private void CycleMiniZoom()
    {
        if (minimapZoomLevels == null || minimapZoomLevels.Length == 0) return;
        miniZoomIndex = (miniZoomIndex + 1) % minimapZoomLevels.Length;
        UpdateMiniTransform();
    }

    private void UpdateMiniTransform()
    {
        if (miniContentRoot == null) return;
        float scale = miniFitScale * minimapZoomLevels[miniZoomIndex];

        // Навигаторский режим: карта вращается так, чтобы треугольник игрока смотрел вверх.
        float angle = GetPlayerAngle();
        Quaternion rot = Quaternion.Euler(0, 0, -angle);

        miniContentRoot.localRotation = rot;
        miniContentRoot.localScale = Vector3.one * scale;

        Vector2 maskSize = miniMaskRect.rect.size;
        Vector2 desired = new(
            (minimapAnchorX - 0.5f) * maskSize.x,
            (minimapAnchorY - 0.5f) * maskSize.y);

        Vector2 ps = GetPlayerSchematicPosition();
        Vector3 rotatedPs = rot * new Vector3(ps.x * scale, ps.y * scale, 0f);
        Vector2 contentPos = desired - new Vector2(rotatedPs.x, rotatedPs.y);
        miniContentRoot.localPosition = contentPos;
    }

    // ------- Получение позиции / угла игрока -------

    private Vector2 GetPlayerSchematicPosition()
    {
        if (!TryGetPlayerWorld(out Vector3 world)) return Vector2.zero;
        float s = (data.settings != null && data.settings.schematicScale > 0.0001f)
            ? data.settings.schematicScale : 0.05f;
        Vector2 raw = new(world.x / s, -world.z / s);
        return SnapToActiveLine(raw);
    }

    private bool TryGetPlayerWorld(out Vector3 world)
    {
        if (lineSwitcher != null && lineSwitcher.CurrentTrain != null)
        {
            world = lineSwitcher.CurrentTrain.transform.position;
            return true;
        }
        if (playerCamera != null)
        {
            world = playerCamera.transform.position;
            return true;
        }
        world = Vector3.zero;
        return false;
    }

    private Vector3 GetPlayerWorldForward()
    {
        if (lineSwitcher != null && lineSwitcher.CurrentTrain != null)
            return lineSwitcher.CurrentTrain.transform.forward;
        if (playerCamera != null)
            return playerCamera.transform.forward;
        return Vector3.forward;
    }

    private float GetPlayerAngle()
    {
        Vector3 fwdWorld = GetPlayerWorldForward();
        Vector2 fwd = new(fwdWorld.x, -fwdWorld.z);
        if (fwd.sqrMagnitude < 0.0001f) return 0f;
        return Mathf.Atan2(fwd.y, fwd.x) * Mathf.Rad2Deg - 90f;
    }

    private Vector2 SnapToActiveLine(Vector2 p)
    {
        if (lineSwitcher == null || string.IsNullOrEmpty(lineSwitcher.CurrentLineId))
            return p;

        LineData line = null;
        foreach (var l in data.lines) if (l.id == lineSwitcher.CurrentLineId) { line = l; break; }
        if (line == null || line.stations == null || line.stations.Length < 2) return p;

        Vector2 best = p;
        float bestD = float.MaxValue;
        for (int i = 0; i < line.stations.Length - 1; i++)
        {
            Vector2 a = new(line.stations[i].pos[0],   line.stations[i].pos[1]);
            Vector2 b = new(line.stations[i+1].pos[0], line.stations[i+1].pos[1]);
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
            Vector2 proj = a + ab * t;
            float d = (p - proj).sqrMagnitude;
            if (d < bestD) { bestD = d; best = proj; }
        }
        return best;
    }

    private void UpdatePlayerTriangle()
    {
        Vector2 ps = GetPlayerSchematicPosition();
        float angle = GetPlayerAngle();

        // Треугольник всегда локально повёрнут на angle.
        // На мини-карте Content повёрнут на -angle → на экране треугольник смотрит вверх.
        // На большой карте Content не повёрнут → треугольник честно вращается.
        if (miniTriangle != null)
        {
            miniTriangle.anchoredPosition = ps;
            miniTriangle.localRotation = Quaternion.Euler(0, 0, angle);
        }
        if (fullTriangle != null)
        {
            fullTriangle.anchoredPosition = ps;
            fullTriangle.localRotation = Quaternion.Euler(0, 0, angle);
        }
    }

    // ------- Большая карта: ввод -------

    private void HandleFullInput()
    {
        // --- Панорамирование ---
        if (Input.GetMouseButtonDown(0))
        {
            isDragging = true;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                fullMaskRect, Input.mousePosition, null, out lastMouseLocal);
        }
        if (Input.GetMouseButtonUp(0)) isDragging = false;

        if (isDragging)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                fullMaskRect, Input.mousePosition, null, out Vector2 cur))
            {
                Vector2 delta = cur - lastMouseLocal;
                fullContentRoot.localPosition += (Vector3)delta;
                lastMouseLocal = cur;
            }
        }

        // --- Зум к курсору ---
        float scroll = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(scroll) <= 0.001f) return;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
            fullMaskRect, Input.mousePosition, null, out Vector2 mouseLocal)) return;

        // КРИТИЧНО: текущий зум берём из фактического масштаба, а не из переменной fullZoom.
        // Если AnimateOpen/AnimateClose оставили localScale не равным fullFitScale * fullZoom —
        // здесь это не сломает первый скролл.
        float oldScale = fullContentRoot.localScale.x;
        if (oldScale < 0.0001f) oldScale = 0.0001f;

        float currentZoom = fullFitScale > 0.0001f
            ? oldScale / fullFitScale
            : 1f;

        float targetZoom = Mathf.Clamp(
            currentZoom * (scroll > 0f ? fullZoomStep : 1f / fullZoomStep),
            fullZoomMin, fullZoomMax);

        // Точка под курсором ДО зума (в координатах контента)
        Vector2 before = (mouseLocal - (Vector2)fullContentRoot.localPosition) / oldScale;

        float newScale = fullFitScale * targetZoom;
        fullContentRoot.localScale = Vector3.one * newScale;
        fullContentRoot.localPosition = (Vector3)(mouseLocal - before * newScale);

        // Синхронизируем переменную, чтобы она не разъезжалась
        fullZoom = targetZoom;
    }

    // ------- Анимации открытия/закрытия -------

    private IEnumerator AnimateOpen()
    {
        isTransitioning = true;
        isFullOpen = true;

        // Пересчитать fit-scale после layout — на первом кадре Start() rect ещё мог быть 0.
        fullFitScale = ComputeFitScale(
            GetFullFrameWidth()  * fullFitPadding,
            GetFullFrameHeight() * fullFitPadding);
        if (fullFitScale < 0.0001f) fullFitScale = 1f; // safety

        prevTimeScale = Time.timeScale;
        Time.timeScale = timeScaleOnOpen;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        HideOtherUI();

        Vector2 miniCenterLocal = GetMiniCenterInRoot();
        Vector2 miniSize = miniPanel.rect.size;

        miniPanel.gameObject.SetActive(false);
        fullBackdrop.gameObject.SetActive(true);
        fullPanel.gameObject.SetActive(true);

        fullPanel.anchoredPosition = miniCenterLocal;
        fullPanel.sizeDelta = miniSize;

        Vector2 endSize = new(GetFullFrameWidth(), GetFullFrameHeight());
        Vector2 endPos  = Vector2.zero;

        float startScale = miniFitScale * minimapZoomLevels[Mathf.Clamp(miniZoomIndex, 0, minimapZoomLevels.Length - 1)];

        // НОВОЕ: финальный зум = fit-scale * fullInitialZoom
        fullZoom = Mathf.Clamp(fullInitialZoom, fullZoomMin, fullZoomMax);
        float endScale = fullFitScale * fullZoom;

        float startAngle = GetPlayerAngle();
        Quaternion startRot = Quaternion.Euler(0, 0, -startAngle);
        Quaternion endRot   = Quaternion.identity;

        Vector2 psAtStart = GetPlayerSchematicPosition();
        Vector3 rPsStart = startRot * new Vector3(psAtStart.x * startScale, psAtStart.y * startScale, 0f);
        Vector2 startContentPos = -new Vector2(rPsStart.x, rPsStart.y);

        // НОВОЕ: финальный центр — не весь mapCenter, а игрок (как в навигаторе после открытия)
        // Если хотите по центру карты — оставьте -mapCenter * endScale
        Vector3 rPsEnd = endRot * new Vector3(psAtStart.x * endScale, psAtStart.y * endScale, 0f);
        Vector2 endContentPos = -new Vector2(rPsEnd.x, rPsEnd.y);

        fullZoom = 1f;
        fullContentRoot.localScale = Vector3.one * startScale;
        fullContentRoot.localRotation = startRot;
        fullContentRoot.localPosition = startContentPos;

        float t = 0;
        while (t < 1)
        {
            t += Time.unscaledDeltaTime / openDuration;
            float e = EaseOutCubic(Mathf.Clamp01(t));

            fullPanel.sizeDelta = Vector2.Lerp(miniSize, endSize, e);
            fullPanel.anchoredPosition = Vector2.Lerp(miniCenterLocal, endPos, e);

            fullBackdropImage.color = new Color(
                backdropColor.r, backdropColor.g, backdropColor.b, backdropColor.a * e);
            fullBgImage.color = Color.Lerp(minimapBackground, fullMapBackground, e);

            float sc = Mathf.Lerp(startScale, endScale, e);
            fullContentRoot.localScale = Vector3.one * sc;
            fullContentRoot.localRotation = Quaternion.Slerp(startRot, endRot, e);
            fullContentRoot.localPosition = Vector2.Lerp(startContentPos, endContentPos, e);

            yield return null;
        }

        fullPanel.sizeDelta = endSize;
        fullPanel.anchoredPosition = endPos;
        fullBackdropImage.color = backdropColor;
        fullBgImage.color = fullMapBackground;
        fullContentRoot.localScale = Vector3.one * endScale;
        fullContentRoot.localRotation = Quaternion.identity;
        fullContentRoot.localPosition = endContentPos;

        isTransitioning = false;
    }

    private IEnumerator AnimateClose()
    {
        isTransitioning = true;

        Vector2 miniCenterLocal = GetMiniCenterInRoot();
        Vector2 miniSize = minimapSize;

        Vector2 startSize = fullPanel.sizeDelta;
        Vector2 startPos  = fullPanel.anchoredPosition;

        float startScale = fullContentRoot.localScale.x;
        float endScale   = miniFitScale * minimapZoomLevels[Mathf.Clamp(miniZoomIndex, 0, minimapZoomLevels.Length - 1)];

        Quaternion startRot = fullContentRoot.localRotation;
        float endAngle = GetPlayerAngle();
        Quaternion endRot = Quaternion.Euler(0, 0, -endAngle);

        Vector2 startContentPos = fullContentRoot.localPosition;
        Vector2 psAtEnd = GetPlayerSchematicPosition();
        Vector3 rPsEnd = endRot * new Vector3(psAtEnd.x * endScale, psAtEnd.y * endScale, 0f);
        Vector2 endContentPos = -new Vector2(rPsEnd.x, rPsEnd.y);

        Color startBackdrop = fullBackdropImage.color;
        Color startBg       = fullBgImage.color;

        float t = 0;
        while (t < 1)
        {
            t += Time.unscaledDeltaTime / closeDuration;
            float e = EaseInCubic(Mathf.Clamp01(t));

            fullPanel.sizeDelta = Vector2.Lerp(startSize, miniSize, e);
            fullPanel.anchoredPosition = Vector2.Lerp(startPos, miniCenterLocal, e);

            fullBackdropImage.color = new Color(startBackdrop.r, startBackdrop.g, startBackdrop.b,
                                                startBackdrop.a * (1f - e));
            fullBgImage.color = Color.Lerp(startBg, minimapBackground, e);

            float sc = Mathf.Lerp(startScale, endScale, e);
            fullContentRoot.localScale = Vector3.one * sc;
            fullContentRoot.localRotation = Quaternion.Slerp(startRot, endRot, e);
            fullContentRoot.localPosition = Vector2.Lerp(startContentPos, endContentPos, e);

            yield return null;
        }

        fullBackdrop.gameObject.SetActive(false);
        fullPanel.gameObject.SetActive(false);
        miniPanel.gameObject.SetActive(true);

        Time.timeScale = prevTimeScale;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        isFullOpen = false;
        isTransitioning = false;
        UpdateMiniTransform();
        RestoreOtherUI();
    }

    private Vector2 GetMiniCenterInRoot()
    {
        Vector3[] corners = new Vector3[4];
        miniPanel.GetWorldCorners(corners);
        Vector2 centerWorld = (corners[0] + corners[2]) * 0.5f;
        Vector2 centerScreen = RectTransformUtility.WorldToScreenPoint(null, centerWorld);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            rootRect, centerScreen, null, out Vector2 local);
        return local;
    }

    private static float EaseOutCubic(float t) => 1f - Mathf.Pow(1f - t, 3f);
    private static float EaseInCubic(float t)  => t * t * t;

    // ------- Скрытие других UI (по образцу PauseMenuController) -------

    private void HideOtherUI()
    {
        var hud = TrainHUD.Instance;
        if (hud == null) return;

        _savedHudDotVisible   = hud.IsDotVisible;
        _savedHudMenuVisible  = hud.IsMenuVisible;
        _savedHudHotkeyActive = hud.HotkeyEnabled;
        _hudStateSaved        = true;

        hud.SetHotkeyActive(false);
        hud.HideAll();
    }

    private void RestoreOtherUI()
    {
        if (!_hudStateSaved) return;
        _hudStateSaved = false;

        var hud = TrainHUD.Instance;
        if (hud == null) return;

        hud.SetDotVisible(_savedHudDotVisible);
        hud.SetMenuVisible(_savedHudMenuVisible);
        hud.SetHotkeyActive(_savedHudHotkeyActive);
    }

    // ------- Анонс станций -------

    private void UpdateStationAnnouncement()
    {
        if (!enableStationAnnouncement || data == null) return;
        if (Time.unscaledTime < _nextAnnounceCheck) return;
        _nextAnnounceCheck = Time.unscaledTime + Mathf.Max(0.02f, announceCheckInterval);

        if (!TryGetPlayerWorld(out Vector3 world)) return;

        float s = (data.settings != null && data.settings.schematicScale > 0.0001f)
            ? data.settings.schematicScale
            : 0.05f;
        Vector2 playerSche = new(world.x / s, -world.z / s);

        // Радиус в схемных единицах (world -> sche = делим на s)
        float radiusSche   = announceTickerSpeed > 0 ? stationAnnounceRadius / s : stationAnnounceRadius / s;
        float radiusScheSq = radiusSche * radiusSche;

        string activeId = lineSwitcher != null ? lineSwitcher.CurrentLineId : null;

        StationData nearest  = null;
        LineData    nearestLn = null;
        float       nearestD2 = float.MaxValue;

        foreach (var line in data.lines)
        {
            if (line.stations == null) continue;
            if (announceOnlyActiveLine && !string.IsNullOrEmpty(activeId) && line.id != activeId) continue;

            foreach (var st in line.stations)
            {
                if (st?.pos == null || st.pos.Length < 2) continue;
                Vector2 sp = new(st.pos[0], st.pos[1]);
                float d2 = (sp - playerSche).sqrMagnitude;
                if (d2 < nearestD2) { nearestD2 = d2; nearest = st; nearestLn = line; }
            }
        }

        if (nearest == null) return;

        // Снаружи всех радиусов — сбрасываем «последнюю», чтобы повторный вход сработал
        if (nearestD2 > radiusScheSq)
        {
            _lastAnnouncedStation = null;
            return;
        }

        // Та же станция — не спамим
        if (_lastAnnouncedStation == nearest) return;

        // Кулдаун между разными станциями
        if (Time.unscaledTime - _lastAnnounceTime < stationAnnounceCooldown) return;

        _lastAnnouncedStation = nearest;
        _lastAnnounceTime     = Time.unscaledTime;

        string stName = !string.IsNullOrEmpty(nearest.name)
            ? nearest.name
            : (nearestLn != null && !string.IsNullOrEmpty(nearestLn.name) ? nearestLn.name : "Станция");

        string msg = string.IsNullOrEmpty(stationAnnounceFormat)
            ? stName
            : string.Format(stationAnnounceFormat, stName);

        NewsTicker.Show(msg, 1, announceTickerSpeed);

        // Сообщаем системам станции, что поезд подъезжает (например, для спавна пассажиров).
        OnStationAnnounced?.Invoke(nearest);

        // Звук анонса станции
        PlayStationAnnounceSound();
    }

    private void PlayStationAnnounceSound()
    {
        if (stationAnnounceClip == null) return;
        if (_announceAudioSource == null) return;

        _announceAudioSource.ignoreListenerPause = stationAnnounceIgnoreListenerPause;
        _announceAudioSource.PlayOneShot(stationAnnounceClip, Mathf.Clamp01(stationAnnounceVolume));
    }

    private void BuildStationLabels()
    {
        ClearStationLabels(miniLabels);
        ClearStationLabels(fullLabels);

        if (!showStationLabels || data?.lines == null) return;

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        foreach (var line in data.lines)
        {
            if (line?.stations == null) continue;

            foreach (var st in line.stations)
            {
                if (st?.pos == null || st.pos.Length < 2) continue;

                string fullName = string.IsNullOrWhiteSpace(st.name) ? st.id : st.name.Trim();
                if (string.IsNullOrEmpty(fullName)) continue;

                string firstLetter = GetFirstLetter(fullName);

                miniLabels.Add(CreateSingleLabel(
                    $"MiniLabel_{st.id ?? fullName}",
                    miniContentRoot,
                    font,
                    firstLetter,
                    miniLabelFontSize,
                    miniLabelColor,
                    Color.clear,
                    st,
                    line
                ));

                fullLabels.Add(CreateSingleLabel(
                    $"FullLabel_{st.id ?? fullName}",
                    fullContentRoot,
                    font,
                    fullName,
                    fullLabelFontSize,
                    fullLabelColor,
                    fullLabelBgColor,
                    st,
                    line
                ));
            }
        }
    }

    private StationLabelEntry CreateSingleLabel(
        string objName,
        Transform parent,
        Font font,
        string labelText,
        int fontSize,
        Color textColor,
        Color bgColor,
        StationData station,
        LineData line)
    {
        var rt = NewRect(objName, parent);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = new Vector2(station.pos[0], station.pos[1]) + stationLabelOffset;

        Image bg = null;
        if (bgColor.a > 0.001f)
        {
            bg = rt.gameObject.AddComponent<Image>();
            bg.color = bgColor;
            bg.raycastTarget = false;
        }

        int bakedFontSize = Mathf.Max(12, fontSize * FontOversample);
        float invOversample = 1f / FontOversample;

        var textRT = NewRect("Text", rt);
        textRT.anchorMin = textRT.anchorMax = new Vector2(0f, 0.5f);
        textRT.pivot = new Vector2(0f, 0.5f);
        textRT.anchoredPosition = new Vector2(bg != null ? 5f : 0f, 0f);
        textRT.localScale = Vector3.one * invOversample;

        var txt = textRT.gameObject.AddComponent<Text>();
        txt.font = font;
        txt.fontSize = bakedFontSize;
        txt.fontStyle = FontStyle.Bold;
        txt.color = textColor;
        txt.text = labelText;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;

        float scaledW = txt.preferredWidth * invOversample;
        float scaledH = txt.preferredHeight * invOversample;
        float padX = bg != null ? 10f : 0f;
        float padY = bg != null ? 4f : 0f;

        rt.sizeDelta = new Vector2(scaledW + padX, scaledH + padY);
        textRT.sizeDelta = new Vector2(txt.preferredWidth, txt.preferredHeight);

        // Обводка только на большой карте, где есть полноценные названия и больше места
        if (bg != null)
        {
            var outline = textRT.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(FontOversample, -FontOversample);
        }

        return new StationLabelEntry
        {
            station = station,
            line = line,
            rect = rt,
            text = txt,
            bg = bg
        };
    }

    private void RefreshStationLabels()
    {
        string activeId = lineSwitcher != null ? lineSwitcher.CurrentLineId : null;

        ApplyLineStyleToLabels(miniLabels, activeId, miniLabelColor, false);
        ApplyLineStyleToLabels(fullLabels, activeId, fullLabelColor, true);
    }

    private void ApplyLineStyleToLabels(
        List<StationLabelEntry> list,
        string activeLineId,
        Color baseColor,
        bool isFull)
    {
        foreach (var entry in list)
        {
            if (entry.text == null) continue;
            bool isActive = string.IsNullOrEmpty(activeLineId) || entry.line?.id == activeLineId;

            Color c = baseColor;
            c.a *= isActive ? 1f : (isFull ? 0.55f : 0.45f);
            entry.text.color = c;

            if (entry.bg != null)
            {
                Color b = fullLabelBgColor;
                b.a *= isActive ? 1f : 0.5f;
                entry.bg.color = b;
            }
        }
    }

    private void UpdateStationLabelsTransform()
    {
        if (!showStationLabels) return;

        // На мини-карте Content вращается на -angle, поэтому компенсируем поворот,
        // чтобы буквы не переворачивались вверх ногами.
        float miniContentScale = (miniContentRoot != null && Mathf.Abs(miniContentRoot.localScale.x) > 0.0001f)
            ? miniContentRoot.localScale.x
            : 1f;
        float miniAngle = miniContentRoot != null ? -miniContentRoot.localEulerAngles.z : 0f;
        Quaternion uprightRot = Quaternion.Euler(0f, 0f, miniAngle);

        foreach (var entry in miniLabels)
        {
            if (entry.rect == null) continue;
            entry.rect.localRotation = uprightRot;
            // Держим размер буквы читаемым независимо от зума мини-карты
            entry.rect.localScale = Vector3.one / miniContentScale;
        }

        // На большой карте делаем лёгкую компенсацию зума, чтобы названия не становились гигантскими
        float fullContentScale = (fullContentRoot != null && Mathf.Abs(fullContentRoot.localScale.x) > 0.0001f)
            ? fullContentRoot.localScale.x
            : 1f;
        float compScale = 1f / Mathf.Pow(fullContentScale, 0.55f);

        foreach (var entry in fullLabels)
        {
            if (entry.rect == null) continue;
            entry.rect.localScale = Vector3.one * compScale;
        }
    }

    private static void ClearStationLabels(List<StationLabelEntry> list)
    {
        foreach (var entry in list)
        {
            if (entry.rect != null)
                Destroy(entry.rect.gameObject);
        }
        list.Clear();
    }

    private static string GetFirstLetter(string value)
    {
        foreach (char ch in value)
        {
            if (char.IsLetterOrDigit(ch))
                return char.ToUpperInvariant(ch).ToString();
        }
        return value.Substring(0, 1).ToUpperInvariant();
    }
}