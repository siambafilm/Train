using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[AddComponentMenu("Radio/Radio Controller")]
[DisallowMultipleComponent]
public class RadioController : MonoBehaviour
{
    public enum ScreenCorner
    {
        TopRight,
        BottomRight,
        TopLeft,
        BottomLeft,
    }

    [Serializable]
    public class RadioStation
    {
        public string name = "Station";

        [Tooltip("Если true — станция 'выключена': тишина, треки не играют. Удобно для режима 'радио выкл'.")]
        public bool isOff;

        public AudioClip[] tracks;
    }

    [Header("Stations")]
    [SerializeField] private RadioStation[] stations;

    [Header("Audio")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private float baseVolume = 0.7f;
    [SerializeField] private float fadeDuration = 0.4f;

    [Header("Input")]
    [SerializeField] private KeyCode switchKey = KeyCode.Tab;

    [Header("UI")]
    [SerializeField] private ScreenCorner corner = ScreenCorner.BottomRight;
    [SerializeField] private Vector2 uiMargin = new Vector2(24, 24);
    [SerializeField] private float uiWidth = 280f;
    [SerializeField] private float uiHeight = 52f;
    [SerializeField] private int fontSize = 22;
    [Tooltip("Расстояние между центрами соседних подписей на 'барабане'.")]
    [SerializeField] private float labelSpacing = 44f;
    [Tooltip("Длительность анимации поворота барабана.")]
    [SerializeField] private float drumAnimationDuration = 0.45f;
    [SerializeField] private Color uiBackgroundColor = new Color(0.05f, 0.05f, 0.08f, 0.75f);
    [SerializeField] private Color labelColor = new Color(0.95f, 0.97f, 1f, 1f);
    [SerializeField] private Color accentColor = new Color(1f, 0.75f, 0.2f, 0.85f);

    // ---------- state ----------
    private int currentStationIndex;
    private int currentTrackIndex;
    private bool isPlaying;
    private bool isSuppressed;
    private bool trackAdvanceAllowed = true;

    // ---------- UI refs ----------
    private Canvas canvas;
    private CanvasGroup containerGroup;
    private RectTransform container;
    private RectTransform maskRect;
    private RectTransform contentRect;
    private readonly List<LabelEntry> labels = new();

    // ---------- animation ----------
    private float drumPos;
    private float targetDrumPos;
    private Coroutine switchRoutine;
    private Coroutine fadeRoutine;

    private class LabelEntry
    {
        public RectTransform rect;
        public Text text;
        public CanvasGroup group;
        public string stationName;
    }

    // ==================== Lifecycle ====================

    private void Awake()
    {
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.loop = false;
            audioSource.spatialBlend = 0f;
        }
        audioSource.volume = baseVolume;
    }

    private void Start()
    {
        BuildUI();

        if (stations != null && stations.Length > 0)
        {
            currentStationIndex = Mathf.Clamp(currentStationIndex, 0, stations.Length - 1);
            drumPos = targetDrumPos = currentStationIndex;
            PlayStation(currentStationIndex);
            UpdateLabels();
        }
    }

    private void Update()
    {
        HandleInput();
        HandleSuppression();
        HandleTrackAdvance();
    }

    private void OnDestroy()
    {
        if (audioSource != null) audioSource.Stop();
    }

    // ==================== Input / переключение ====================

    private void HandleInput()
    {
        if (isSuppressed) return;
        if (stations == null || stations.Length <= 1) return;

        if (Input.GetKeyDown(switchKey))
            SwitchStation(1);
    }

    public void SwitchStation(int direction)
    {
        if (stations == null || stations.Length <= 1) return;

        int newIndex = ((currentStationIndex + direction) % stations.Length + stations.Length) % stations.Length;
        if (newIndex == currentStationIndex) return;

        currentStationIndex = newIndex;
        targetDrumPos += direction;

        if (switchRoutine != null) StopCoroutine(switchRoutine);
        switchRoutine = StartCoroutine(AnimateDrum());

        PlayStation(newIndex);
    }

    private IEnumerator AnimateDrum()
    {
        float start = drumPos;
        float t = 0f;
        float dur = Mathf.Max(0.05f, drumAnimationDuration);

        while (t < 1f)
        {
            t += Time.unscaledDeltaTime / dur;
            float e = EaseOutQuart(Mathf.Clamp01(t));
            drumPos = Mathf.Lerp(start, targetDrumPos, e);
            UpdateLabels();
            yield return null;
        }

        drumPos = targetDrumPos;
        UpdateLabels();
        switchRoutine = null;
    }

    private static float EaseOutQuart(float t) => 1f - Mathf.Pow(1f - t, 4f);

    // ==================== Audio ====================

    private void PlayStation(int stationIndex)
    {
        if (stations == null || stationIndex < 0 || stationIndex >= stations.Length) return;
        var station = stations[stationIndex];

        // "Выключенная" станция — тишина, никаких треков.
        if (station == null || station.isOff)
        {
            audioSource.Stop();
            audioSource.clip = null;
            isPlaying = false;
            return;
        }

        if (station.tracks == null || station.tracks.Length == 0)
        {
            audioSource.Stop();
            audioSource.clip = null;
            isPlaying = false;
            return;
        }

        for (int i = 0; i < station.tracks.Length; i++)
        {
            if (station.tracks[i] != null)
            {
                currentTrackIndex = i;
                PlayTrackFromCurrentStation(i);
                return;
            }
        }

        audioSource.Stop();
        audioSource.clip = null;
        isPlaying = false;
    }

    private void PlayTrackFromCurrentStation(int trackIndex)
    {
        if (stations == null || currentStationIndex < 0 || currentStationIndex >= stations.Length) return;
        var station = stations[currentStationIndex];
        if (station == null || station.isOff) return;
        if (station.tracks == null || station.tracks.Length == 0) return;

        int idx = ((trackIndex % station.tracks.Length) + station.tracks.Length) % station.tracks.Length;
        var clip = station.tracks[idx];
        if (clip == null) return;

        currentTrackIndex = idx;
        audioSource.clip = clip;
        audioSource.loop = false;
        audioSource.Play();
        isPlaying = true;
    }

    private void AdvanceTrack()
    {
        if (stations == null || currentStationIndex < 0 || currentStationIndex >= stations.Length) return;
        var station = stations[currentStationIndex];
        if (station == null || station.isOff) return;
        if (station.tracks == null || station.tracks.Length == 0) return;

        int next = currentTrackIndex;
        for (int i = 0; i < station.tracks.Length; i++)
        {
            next = (next + 1) % station.tracks.Length;
            if (station.tracks[next] != null)
            {
                PlayTrackFromCurrentStation(next);
                return;
            }
        }

        audioSource.Stop();
        audioSource.clip = null;
        isPlaying = false;
    }

    private void HandleTrackAdvance()
    {
        if (!trackAdvanceAllowed || !isPlaying) return;
        if (audioSource.clip == null) return;
        if (audioSource.isPlaying) return;

        AdvanceTrack();
    }

    // ==================== Пауза / навигатор ====================

    private void HandleSuppression()
    {
        bool suppressed = false;

        var pm = PauseMenu.PauseMenuController.Instance;
        if (pm != null && (pm.IsPaused || pm.IsBusy)) suppressed = true;

        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen) suppressed = true;

        if (suppressed == isSuppressed) return;
        isSuppressed = suppressed;

        if (fadeRoutine != null) StopCoroutine(fadeRoutine);
        fadeRoutine = StartCoroutine(suppressed ? FadeOutRoutine() : FadeInRoutine());
    }

    private IEnumerator FadeOutRoutine()
    {
        trackAdvanceAllowed = false;

        float startVol = audioSource.volume;
        float startAlpha = containerGroup != null ? containerGroup.alpha : 1f;
        float t = 0f;
        float dur = Mathf.Max(0.05f, fadeDuration);

        while (t < 1f)
        {
            t += Time.unscaledDeltaTime / dur;
            float e = Mathf.Clamp01(t);
            audioSource.volume = Mathf.Lerp(startVol, 0f, e);
            if (containerGroup != null) containerGroup.alpha = Mathf.Lerp(startAlpha, 0f, e);
            yield return null;
        }

        audioSource.volume = 0f;
        if (isPlaying && audioSource.clip != null)
            audioSource.Pause();
        if (containerGroup != null) containerGroup.alpha = 0f;
        fadeRoutine = null;
    }

    private IEnumerator FadeInRoutine()
    {
        if (isPlaying && audioSource.clip != null)
            audioSource.UnPause();

        trackAdvanceAllowed = true;

        // Если трек закончился, пока были на паузе — переключим на следующий
        if (isPlaying && audioSource.clip != null && !audioSource.isPlaying)
            AdvanceTrack();

        float startVol = audioSource.volume;
        float startAlpha = containerGroup != null ? containerGroup.alpha : 0f;
        float t = 0f;
        float dur = Mathf.Max(0.05f, fadeDuration);

        while (t < 1f)
        {
            t += Time.unscaledDeltaTime / dur;
            float e = Mathf.Clamp01(t);
            audioSource.volume = Mathf.Lerp(startVol, baseVolume, e);
            if (containerGroup != null) containerGroup.alpha = Mathf.Lerp(startAlpha, 1f, e);
            yield return null;
        }

        audioSource.volume = baseVolume;
        if (containerGroup != null) containerGroup.alpha = 1f;
        fadeRoutine = null;
    }

    // ==================== UI ====================

    private void BuildUI()
    {
        var canvasGO = new GameObject("RadioUICanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;

        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        var rootRect = canvasGO.GetComponent<RectTransform>();

        container = NewRect("Container", rootRect);
        container.sizeDelta = new Vector2(uiWidth, uiHeight);
        ApplyCorner(container);

        containerGroup = container.gameObject.AddComponent<CanvasGroup>();
        containerGroup.alpha = 1f;
        containerGroup.interactable = false;
        containerGroup.blocksRaycasts = false;

        var bgRT = NewRect("Bg", container);
        StretchFull(bgRT);
        var bgImg = bgRT.gameObject.AddComponent<Image>();
        bgImg.color = uiBackgroundColor;
        bgImg.raycastTarget = false;

        var borderRT = NewRect("Border", container);
        borderRT.sizeDelta = new Vector2(0f, 2f);
        var borderImg = borderRT.gameObject.AddComponent<Image>();
        borderImg.color = accentColor;
        borderImg.raycastTarget = false;
        ApplyBorderCorner(borderRT, borderImg);

        maskRect = NewRect("Mask", container);
        maskRect.anchorMin = Vector2.zero;
        maskRect.anchorMax = Vector2.one;
        maskRect.pivot = new Vector2(0.5f, 0.5f);
        maskRect.offsetMin = new Vector2(2f, 2f);
        maskRect.offsetMax = new Vector2(-2f, -2f);
        maskRect.gameObject.AddComponent<RectMask2D>();

        contentRect = NewRect("Content", maskRect);
        contentRect.anchorMin = contentRect.anchorMax = new Vector2(0.5f, 0.5f);
        contentRect.pivot = new Vector2(0.5f, 0.5f);
        contentRect.sizeDelta = Vector2.zero;
        contentRect.anchoredPosition = Vector2.zero;

        if (stations != null)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            foreach (var station in stations)
            {
                if (station == null) continue;

                var labelRT = NewRect("Label_" + station.name, contentRect);
                labelRT.anchorMin = labelRT.anchorMax = new Vector2(0.5f, 0.5f);
                labelRT.pivot = new Vector2(0.5f, 0.5f);
                labelRT.sizeDelta = new Vector2(uiWidth - 12f, uiHeight - 4f);
                labelRT.anchoredPosition = Vector2.zero;

                var text = labelRT.gameObject.AddComponent<Text>();
                text.font = font;
                text.fontSize = fontSize;
                text.fontStyle = FontStyle.Bold;
                text.alignment = TextAnchor.MiddleCenter;
                text.color = labelColor;
                text.text = station.name;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                text.raycastTarget = false;

                var shadow = labelRT.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
                shadow.effectDistance = new Vector2(2f, -2f);

                var group = labelRT.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 1f;
                group.blocksRaycasts = false;

                labels.Add(new LabelEntry
                {
                    rect = labelRT,
                    text = text,
                    group = group,
                    stationName = station.name,
                });
            }
        }
    }

    private void ApplyCorner(RectTransform rt)
    {
        Vector2 anchor, pivot, offset;
        switch (corner)
        {
            case ScreenCorner.TopRight:
                anchor = new Vector2(1f, 1f); pivot = new Vector2(1f, 1f);
                offset = new Vector2(-uiMargin.x, -uiMargin.y);
                break;
            case ScreenCorner.BottomRight:
                anchor = new Vector2(1f, 0f); pivot = new Vector2(1f, 0f);
                offset = new Vector2(-uiMargin.x,  uiMargin.y);
                break;
            case ScreenCorner.TopLeft:
                anchor = new Vector2(0f, 1f); pivot = new Vector2(0f, 1f);
                offset = new Vector2( uiMargin.x, -uiMargin.y);
                break;
            default: // BottomLeft
                anchor = new Vector2(0f, 0f); pivot = new Vector2(0f, 0f);
                offset = new Vector2( uiMargin.x,  uiMargin.y);
                break;
        }
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = offset;
    }

    // Акцентная полоска: сверху для верхних углов, снизу для нижних.
    private void ApplyBorderCorner(RectTransform borderRT, Image borderImg)
    {
        bool top = corner == ScreenCorner.TopRight || corner == ScreenCorner.TopLeft;

        borderRT.anchorMin = top ? new Vector2(0f, 1f) : new Vector2(0f, 0f);
        borderRT.anchorMax = top ? new Vector2(1f, 1f) : new Vector2(1f, 0f);
        borderRT.pivot     = top ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0f);
        borderRT.anchoredPosition = Vector2.zero;

        // Небольшая корректировка цвета не нужна — просто оставляем accentColor.
        borderImg.color = accentColor;
    }

    private RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }

    private void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ==================== Анимация барабана ====================

    private void UpdateLabels()
    {
        int n = labels.Count;
        if (n == 0) return;

        float halfN = n * 0.5f;

        for (int i = 0; i < n; i++)
        {
            var entry = labels[i];
            if (entry.rect == null) continue;

            // «Расстояние» по барабану с зацикливанием в [-n/2, n/2)
            float delta = i - drumPos;
            while (delta >= halfN) delta -= n;
            while (delta < -halfN) delta += n;

            float absDelta = Mathf.Abs(delta);

            // Вертикальное положение
            float y = delta * labelSpacing;

            // Лёгкий горизонтальный «изгиб» для ощущения цилиндра
            float x = -Mathf.Sign(delta) * Mathf.Min(absDelta, 1.5f) * 6f;

            // Масштаб и прозрачность падают с удалением от центра
            float scale = 1f - Mathf.Clamp01(absDelta / 1.5f) * 0.45f;
            float alpha = 1f - Mathf.Clamp01(absDelta / 1.5f);

            entry.rect.anchoredPosition = new Vector2(x, y);
            entry.rect.localScale = Vector3.one * scale;
            if (entry.group != null) entry.group.alpha = alpha;
        }
    }

    // ==================== Public API ====================

    public int CurrentStationIndex => currentStationIndex;

    public string CurrentStationName
    {
        get
        {
            if (stations == null || currentStationIndex < 0 || currentStationIndex >= stations.Length) return "";
            var s = stations[currentStationIndex];
            return s != null ? s.name : "";
        }
    }

    public bool CurrentIsOff
    {
        get
        {
            if (stations == null || currentStationIndex < 0 || currentStationIndex >= stations.Length) return true;
            var s = stations[currentStationIndex];
            return s == null || s.isOff;
        }
    }

    /// <summary>
    /// Внутренний AudioSource радио. Нужен системам вроде настроек звука,
    /// чтобы отличать «музыку» от остальных SFX-источников.
    /// </summary>
    public AudioSource RadioAudioSource => audioSource;

    /// <summary>
    /// Базовая громкость (0..1). RadioController плавно возвращается к ней
    /// после снятия паузы, поэтому изменение этого значения во время паузы
    /// корректно применится при возобновлении.
    /// </summary>
    public float BaseVolume
    {
        get => baseVolume;
        set
        {
            baseVolume = Mathf.Clamp01(value);

            // Если радио сейчас не подавлено и не в процессе fade — применяем сразу,
            // чтобы изменение громкости было слышно без ожидания паузы.
            if (!isSuppressed && fadeRoutine == null && audioSource != null && isPlaying)
                audioSource.volume = baseVolume;
        }
    }
}