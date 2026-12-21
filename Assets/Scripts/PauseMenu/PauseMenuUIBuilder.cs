using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PauseMenu
{
    public class PauseMenuUIBuilder : MonoBehaviour
    {
        public const string PrefMusicVolume = "PauseMenu_MusicVolume";
        public const string PrefSfxVolume = "PauseMenu_SfxVolume";
        public const string PrefVibration = "PauseMenu_Vibration";
        public const string PrefSensitivity = "PauseMenu_Sensitivity";
        public const string PrefControlScheme = "PauseMenu_ControlScheme";
        public const string PrefQualityLevel = "PauseMenu_QualityLevel";

        public static float InputSensitivity { get; private set; } = 1f;
        public static int ControlSchemeIndex { get; private set; } = 0;
        public static bool VibrationEnabled { get; private set; } = true;

        public static event Action<float> OnSensitivityChanged;
        public static event Action<int> OnControlSchemeChanged;
        public static event Action<bool> OnVibrationChanged;

        [Header("Items (веер главного меню паузы)")]
        [SerializeField] private string[] itemLabels = { "Продолжить", "Настройки", "Заново", "В главное меню" };
        [SerializeField] private Vector2 buttonSize = new Vector2(296f, 72f);

        [Header("Main Menu Scene")]
        [SerializeField] private string mainMenuSceneName = "MainMenu";
        [SerializeField] private int mainMenuSceneBuildIndex = 0;
        [SerializeField] private bool useBuildIndexIfSceneMissing = true;

        [Header("Audio & Settings")]
        [SerializeField] private AudioMixer audioMixer;
        [SerializeField] private string musicVolumeParam = "MusicVolume";
        [SerializeField] private string sfxVolumeParam = "SFXVolume";
        [SerializeField] private AudioSource[] musicSources;
        [SerializeField] private AudioSource[] sfxSources;
        [SerializeField] private string[] controlSchemeNames = { "Раскладка A (Обычная)", "Раскладка B (Инверсия)" };

        [Header("UI Sound Effects (опционально)")]
        [SerializeField] private AudioClip hoverClip;
        [SerializeField] private AudioClip clickClip;
        [SerializeField, Range(0f, 1f)] private float hoverClipVolume = 0.45f;
        [SerializeField, Range(0f, 1f)] private float clickClipVolume = 0.75f;

        [Header("Fan Layout (в референсных пикселях)")]
        [SerializeField] private float fanRadius = 700f;
        [Range(0f, 180f)]
        [SerializeField] private float fanAngle = 90f;
        [SerializeField] private Vector2 fanCenterOffset = new Vector2(0f, -250f);

        [Header("Fan Animation")]
        [SerializeField] private float itemRevealDuration = 0.42f;
        [SerializeField] private float delayBetweenItems = 0.075f;
        [SerializeField] private AnimationCurve revealCurve;

        [Header("Living Motion (оживление меню)")]
        [Tooltip("Плавный сдвиг веера за курсором (в пикселях).")]
        [SerializeField] private float cursorParallaxStrength = 22f;
        [Tooltip("Скорость отклика параллакса курсора.")]
        [SerializeField] private float cursorParallaxLerp = 6f;
        [Tooltip("Лёгкое дыхание/покачивание кнопок веера в пикселях.")]
        [SerializeField] private float buttonIdleFloatAmp = 4.5f;
        [Tooltip("Скорость покачивания кнопок веера.")]
        [SerializeField] private float buttonIdleFloatSpeed = 1.6f;

        [Header("Header & Hint")]
        [SerializeField] private bool showHeaderBadge = true;
        [SerializeField] private string pauseTitleText = "ПАУЗА";
        [SerializeField] private string pauseSubtitleText = "Esc — продолжить · выберите действие";

        [Header("Living Background (как в Main Menu)")]
        [SerializeField] private bool enableLivingBackground = true;
        [Tooltip("Непрозрачность всего фона паузы (0.72–0.92 хорошо сочетается с 3D-поездом/snapshot).")]
        [SerializeField, Range(0f, 1f)] private float backdropAlpha = 0.84f;
        [SerializeField] private float backdropFadeDuration = 0.45f;
        [SerializeField] private Color bgInner = new Color(0.09f, 0.12f, 0.20f);
        [SerializeField] private Color bgOuter = new Color(0.02f, 0.03f, 0.06f);
        [SerializeField] private Color livingBlob1Color = new Color(0.22f, 0.55f, 1.00f);
        [SerializeField] private Color livingBlob2Color = new Color(0.60f, 0.28f, 0.90f);
        [SerializeField] private Color livingBlob3Color = new Color(0.20f, 0.75f, 0.75f);
        [SerializeField] private float livingMovementSpeed = 1f;
        [SerializeField] private float livingPulseSpeed = 1f;
        [SerializeField] private float livingIntensity = 1f;

        [Header("SubMenu Slide Animation")]
        [SerializeField] private float subMenuSlideDuration = 0.45f;
        [SerializeField] private float fanExitOffsetX = -1600f;
        [SerializeField] private float subMenuOffscreenOffsetX = 1600f;
        [SerializeField] private Vector2 subMenuPanelSize = new Vector2(820f, 780f);
        [SerializeField] private AnimationCurve subMenuSlideCurve;

        [Header("Style")]
        [SerializeField] private Font font;
        [SerializeField] private int fontSize = 26;
        [SerializeField] private float cornerRadius = 22f;
        [SerializeField] private Color panelColor = new Color(0.08f, 0.10f, 0.16f, 0.92f);
        [SerializeField] private Color subPanelColor = new Color(0.07f, 0.09f, 0.15f, 0.96f);
        [SerializeField] private Color accentColor = new Color(0.42f, 0.72f, 1f, 1f);
        [SerializeField] private Color dangerColor = new Color(0.84f, 0.26f, 0.32f, 1f);
        [SerializeField] private Color textColor = new Color(0.94f, 0.96f, 1f, 1f);

        [Header("Canvas")]
        [SerializeField] private Vector2 referenceResolution = new Vector2(1920f, 1080f);
        [SerializeField] private int canvasSortingOrder = 100;

        [Header("Fan Direction")]
        [Tooltip("0 — вверх, 90 — вправо, -90 — влево, 180 — вниз. Промежуточные — по вкусу.")]
        [SerializeField] private float fanBaseAngle = -90f;

        [Header("Fall Down Exit")]
        [SerializeField] private float fallDuration = 0.58f;
        [Tooltip("На сколько пикселей вниз падают пункты. Должно хватать, чтобы уйти за нижний край экрана.")]
        [SerializeField] private float fallDistance = 1500f;
        [SerializeField] private float fallTilt = 18f;
        [SerializeField] private float fallStagger = 0.04f;
        [SerializeField] private AnimationCurve fallCurve;
        [SerializeField] private bool fadeWhileFalling = true;

        private Canvas _canvas;
        private CanvasGroup _backdropGroup;
        private CanvasGroup _headerGroup;
        private Image _bgBaseImage;
        private RectTransform _fanRoot;
        private CanvasGroup _fanCanvasGroup;
        private RectTransform _settingsPanel;
        private CanvasGroup _settingsCanvasGroup;
        private GameObject _confirmDialog;
        private CanvasGroup _confirmCanvasGroup;
        private RectTransform _confirmRT;
        private Coroutine _confirmRoutine;
        private Coroutine _backdropRoutine;

        private Sprite _roundedButtonSprite;
        private Sprite _roundedBorderSprite;
        private Sprite _roundedPanelSprite;
        private Sprite _roundedPanelBorderSprite;
        private Sprite _circleSprite;
        private Sprite _glowSprite;
        private AudioSource _uiAudioSource;

        private readonly List<RectTransform> _items = new List<RectTransform>();
        private readonly List<Vector2> _fanTargetPositions = new List<Vector2>();
        private readonly List<bool> _itemRevealed = new List<bool>();
        private bool _isFallingOut;
        private float _idleTime;
        private Vector2 _currentParallax;

        private Vector2 _fanBaseAnchoredPos;
        private Vector2 _settingsCenterPos;

        private Slider _musicSlider;
        private Slider _sfxSlider;
        private Toggle _vibrationToggle;
        private Slider _sensitivitySlider;
        private Text _sensitivityValueText;
        private Button _controlSchemeButton;
        private Text _controlSchemeText;
        private readonly Button[] _qualityButtons = new Button[3];

        private float _musicVol = 0.8f;
        private float _sfxVol = 0.8f;
        private int _qualityIdx = 1;

        // ---------- Auto-discovered audio sources ----------
        private RadioController[] _discoveredRadios;
        private TrainSoundController[] _discoveredTrainSounds;
        private AudioSource[] _discoveredSfxSources;

        public int ItemCount => _items.Count;
        public bool IsSubMenuOpen { get; private set; }
        public bool IsConfirmDialogOpen => _confirmDialog != null && _confirmDialog.activeSelf;
        public float SubMenuSlideDuration => Mathf.Max(0.01f, subMenuSlideDuration);

        private void Awake()
        {
            EnsureDefaultCurves();
            GenerateVisualAssets();
            EnsureUIAudioSource();
            LoadSavedSettings();
            EnsureEventSystem();
            DiscoverAudioSources();
            BuildUI();
            SyncSettingsUI();
            ApplyAllSettings();
            HideAll();
        }

        private void Update()
        {
            if (_items.Count == 0) return;

            float dt = Time.unscaledDeltaTime;
            _idleTime += dt;

            // Плавный параллакс веера от положения курсора (только когда веер активен)
            if (_fanRoot != null && !IsSubMenuOpen && !_isFallingOut && cursorParallaxStrength > 0.01f)
            {
                Vector2 normMouse = new Vector2(
                    Mathf.Clamp((Input.mousePosition.x / Mathf.Max(1f, Screen.width)) * 2f - 1f, -1f, 1f),
                    Mathf.Clamp((Input.mousePosition.y / Mathf.Max(1f, Screen.height)) * 2f - 1f, -1f, 1f));
                Vector2 targetParallax = normMouse * cursorParallaxStrength;
                _currentParallax = Vector2.Lerp(_currentParallax, targetParallax, Mathf.Clamp01(dt * cursorParallaxLerp));
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos + _currentParallax;
            }
            else
            {
                _currentParallax = Vector2.Lerp(_currentParallax, Vector2.zero, Mathf.Clamp01(dt * cursorParallaxLerp));
            }

            // Лёгкое дыхание уже раскрытых кнопок веера
            if (!_isFallingOut && !IsSubMenuOpen && buttonIdleFloatAmp > 0.01f)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (i >= _itemRevealed.Count || !_itemRevealed[i] || i >= _fanTargetPositions.Count) continue;
                    float phase = i * 1.15f;
                    float fx = Mathf.Cos(_idleTime * buttonIdleFloatSpeed + phase) * buttonIdleFloatAmp * 0.65f;
                    float fy = Mathf.Sin(_idleTime * buttonIdleFloatSpeed * 1.25f + phase) * buttonIdleFloatAmp;
                    _items[i].anchoredPosition = _fanTargetPositions[i] + new Vector2(fx, fy);
                }
            }
        }

        private void OnDestroy()
        {
            DestroySpriteAndTexture(_roundedButtonSprite);
            DestroySpriteAndTexture(_roundedBorderSprite);
            DestroySpriteAndTexture(_roundedPanelSprite);
            DestroySpriteAndTexture(_roundedPanelBorderSprite);
            DestroySpriteAndTexture(_circleSprite);
            DestroySpriteAndTexture(_glowSprite);
        }

        private static void DestroySpriteAndTexture(Sprite s)
        {
            if (s == null) return;
            var tex = s.texture;
            Destroy(s);
            if (tex != null) Destroy(tex);
        }

        private void EnsureDefaultCurves()
        {
            if (revealCurve == null || revealCurve.length == 0)
                revealCurve = CreateOvershootCurve(1.12f);

            if (subMenuSlideCurve == null || subMenuSlideCurve.length == 0)
                subMenuSlideCurve = CreateSmoothCubicOutCurve();

            if (fallCurve == null || fallCurve.length == 0)
                fallCurve = CreateAccelerateCurve();
        }

        // ---------- Auto-discovery of audio sources ----------

        private void DiscoverAudioSources()
        {
            _discoveredRadios      = FindObjectsOfType<RadioController>(true);
            _discoveredTrainSounds = FindObjectsOfType<TrainSoundController>(true);

            // «Музыка» = AudioSource'ы внутри RadioController.
            var radioSources = new HashSet<AudioSource>();
            foreach (var radio in _discoveredRadios)
            {
                if (radio == null) continue;
                var src = radio.RadioAudioSource;
                if (src == null) src = radio.GetComponent<AudioSource>();
                if (src != null) radioSources.Add(src);
            }

            // AudioSource'ы под TrainSoundController — их НЕ трогаем напрямую:
            // контроллер перезаписывает volume каждый кадр своим расчётом,
            // поэтому для них используем SfxVolumeMultiplier.
            var trainManagedSources = new HashSet<AudioSource>();
            foreach (var ts in _discoveredTrainSounds)
            {
                if (ts == null) continue;
                var arr = ts.ManagedSources;
                if (arr == null) continue;
                foreach (var s in arr)
                    if (s != null) trainManagedSources.Add(s);
            }

            // Всё остальное — «звуки». Исключаем:
            //  - RadioController (это музыка),
            //  - TrainSoundController-managed (управляются через множитель),
            //  - собственный UI-источник (он умножает volumeScale на _sfxVol в PlayOneShot).
            var all = FindObjectsOfType<AudioSource>(true);
            var sfxList = new List<AudioSource>();
            foreach (var src in all)
            {
                if (src == null) continue;
                if (radioSources.Contains(src)) continue;
                if (trainManagedSources.Contains(src)) continue;
                if (src == _uiAudioSource) continue;
                sfxList.Add(src);
            }

            _discoveredSfxSources = sfxList.ToArray();
        }

        // ---------- Default animation curves ----------

        private static AnimationCurve CreateOvershootCurve(float overshoot)
        {
            var keys = new Keyframe[24];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (float)(keys.Length - 1);
                float inv = 1f - t;
                float ease = 1f - inv * inv * inv;
                float wave = Mathf.Sin(t * Mathf.PI) * (1f - t) * (overshoot - 1f) * 2.2f;
                float val = (i == keys.Length - 1) ? 1f : ease + wave;
                keys[i] = new Keyframe(t, val);
            }
            return new AnimationCurve(keys);
        }

        private static AnimationCurve CreateSmoothCubicOutCurve()
        {
            var keys = new Keyframe[16];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (float)(keys.Length - 1);
                float inv = 1f - t;
                float val = (i == keys.Length - 1) ? 1f : 1f - inv * inv * inv;
                keys[i] = new Keyframe(t, val);
            }
            return new AnimationCurve(keys);
        }

        private static AnimationCurve CreateAccelerateCurve()
        {
            var keys = new Keyframe[16];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (float)(keys.Length - 1);
                float val = (i == keys.Length - 1) ? 1f : t * t * (0.4f + 0.6f * t);
                keys[i] = new Keyframe(t, val);
            }
            return new AnimationCurve(keys);
        }

        // ---------- Procedural sprite generation ----------

        private void GenerateVisualAssets()
        {
            float btnRadius = Mathf.Clamp(cornerRadius, 12f, Mathf.Min(buttonSize.x, buttonSize.y) * 0.48f);
            float panelRadius = Mathf.Clamp(cornerRadius * 1.35f, 16f, 44f);

            _roundedButtonSprite = CreateRoundedRectSprite(160, btnRadius, 0f);
            _roundedBorderSprite = CreateRoundedRectSprite(160, btnRadius, 2.5f);
            _roundedPanelSprite = CreateRoundedRectSprite(192, panelRadius, 0f);
            _roundedPanelBorderSprite = CreateRoundedRectSprite(192, panelRadius, 2f);
            _circleSprite = CreateCircleSprite(128);
            _glowSprite = CreateRadialGlowSprite(160);
        }

        private Sprite CreateRoundedRectSprite(int texSize, float radiusPx, float borderThicknessPx)
        {
            var tex = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float half = texSize * 0.5f;
            float r = Mathf.Clamp(radiusPx, 2f, half - 2f);
            float innerHalfX = half - r;
            float innerHalfY = half - r;

            var px = new Color[texSize * texSize];
            for (int y = 0; y < texSize; y++)
            {
                for (int x = 0; x < texSize; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs((x + 0.5f) - half) - innerHalfX, 0f);
                    float dy = Mathf.Max(Mathf.Abs((y + 0.5f) - half) - innerHalfY, 0f);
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

        private Sprite CreateCircleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float c = size * 0.5f;
            float radius = c - 1.5f;
            var px = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float dy = (y + 0.5f) - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(radius - d + 0.5f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        private Sprite CreateRadialGlowSprite(int size)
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
                    float dx = ((x + 0.5f) - c) / c;
                    float dy = ((y + 0.5f) - c) / c;
                    float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float falloff = Mathf.Pow(1f - d, 2.4f);
                    px[y * size + x] = new Color(1f, 1f, 1f, falloff);
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        private Sprite CreateRadialGradientSprite(int size, Color inner, Color outer)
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

        private Texture2D CreateGridTexture(int size, int lineWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool onLine = x < lineWidth || y < lineWidth;
                    px[y * size + x] = onLine ? Color.white : Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private Sprite CreateVignetteSprite(int size)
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
                    float a = Mathf.Clamp01((d - 0.35f) / 0.65f);
                    a = a * a;
                    px[y * size + x] = new Color(0f, 0f, 0f, a * 0.7f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        // ---------- UI sound effects ----------

        private void EnsureUIAudioSource()
        {
            if (hoverClip == null && clickClip == null) return;
            _uiAudioSource = gameObject.AddComponent<AudioSource>();
            _uiAudioSource.playOnAwake = false;
            _uiAudioSource.loop = false;
            _uiAudioSource.spatialBlend = 0f;
        }

        private void PlayHoverFx()
        {
            if (_uiAudioSource != null && hoverClip != null)
                _uiAudioSource.PlayOneShot(hoverClip, hoverClipVolume * _sfxVol);
        }

        private void PlayClickFx()
        {
            if (_uiAudioSource != null && clickClip != null)
                _uiAudioSource.PlayOneShot(clickClip, clickClipVolume * _sfxVol);
        }

        private void EnsureEventSystem()
        {
            if (FindObjectOfType<EventSystem>() != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        private void LoadSavedSettings()
        {
            _musicVol = PlayerPrefs.GetFloat(PrefMusicVolume, 0.8f);
            _sfxVol = PlayerPrefs.GetFloat(PrefSfxVolume, 0.8f);
            VibrationEnabled = PlayerPrefs.GetInt(PrefVibration, 1) == 1;
            InputSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefSensitivity, 1f), 0.1f, 3f);
            ControlSchemeIndex = Mathf.Max(0, PlayerPrefs.GetInt(PrefControlScheme, 0));

            int defaultQual = Mathf.Clamp(QualitySettings.GetQualityLevel(), 0, 2);
            _qualityIdx = Mathf.Clamp(PlayerPrefs.GetInt(PrefQualityLevel, defaultQual), 0, 2);
        }

        private void ApplyAllSettings()
        {
            ApplyMusicVolume(_musicVol);
            ApplySfxVolume(_sfxVol);
            ApplyQuality(_qualityIdx);
            OnSensitivityChanged?.Invoke(InputSensitivity);
            OnControlSchemeChanged?.Invoke(ControlSchemeIndex);
            OnVibrationChanged?.Invoke(VibrationEnabled);
        }

        // ---------- UI construction ----------

        private void BuildUI()
        {
            var canvasGO = new GameObject("PauseMenuCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);

            _canvas = canvasGO.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = canvasSortingOrder;

            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = referenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // Живой фон как в MetroMapMenu (самый нижний слой Canvas)
            BuildLivingBackdrop(canvasGO.transform);

            // Лёгкая шапка-плашка паузы сверху
            if (showHeaderBadge)
                BuildPauseHeader(canvasGO.transform);

            // Уровень 1: Главное меню паузы (веер)
            var fanGO = new GameObject("FanRoot", typeof(RectTransform), typeof(CanvasGroup));
            fanGO.transform.SetParent(canvasGO.transform, false);
            _fanRoot = (RectTransform)fanGO.transform;
            _fanCanvasGroup = fanGO.GetComponent<CanvasGroup>();
            _fanRoot.anchorMin = _fanRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _fanRoot.pivot = new Vector2(0.5f, 0.5f);
            _fanRoot.anchoredPosition = fanCenterOffset;
            _fanRoot.sizeDelta = Vector2.zero;
            _fanBaseAnchoredPos = fanCenterOffset;

            _items.Clear();
            _fanTargetPositions.Clear();
            _itemRevealed.Clear();
            int total = itemLabels.Length;
            for (int i = 0; i < total; i++)
            {
                _items.Add(CreateItem(i));
                _fanTargetPositions.Add(ComputeFanTargetPosition(i, total));
                _itemRevealed.Add(false);
            }

            // Уровень 2: Подменю «Настройки»
            BuildSettingsSubMenu(canvasGO.transform);

            // Модальное окно подтверждения «В главное меню»
            BuildConfirmDialog(canvasGO.transform);
        }

        private void BuildLivingBackdrop(Transform parent)
        {
            var bgRoot = new GameObject("LivingPauseBackdrop", typeof(RectTransform), typeof(CanvasGroup));
            bgRoot.transform.SetParent(parent, false);
            var rt = (RectTransform)bgRoot.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;

            _backdropGroup = bgRoot.GetComponent<CanvasGroup>();
            _backdropGroup.alpha = 0f;
            _backdropGroup.blocksRaycasts = false;
            _backdropGroup.interactable = false;

            var baseGO = new GameObject("BaseGradient", typeof(RectTransform), typeof(Image));
            baseGO.transform.SetParent(rt, false);
            var bRT = (RectTransform)baseGO.transform;
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            _bgBaseImage = baseGO.GetComponent<Image>();
            _bgBaseImage.sprite = CreateRadialGradientSprite(512, bgInner, bgOuter);
            _bgBaseImage.color = Color.white;
            _bgBaseImage.raycastTarget = false;

            if (enableLivingBackground)
            {
                var livingGO = new GameObject("LivingBlobs", typeof(RectTransform));
                livingGO.transform.SetParent(rt, false);
                var lRT = (RectTransform)livingGO.transform;
                lRT.anchorMin = Vector2.zero;
                lRT.anchorMax = Vector2.one;
                lRT.offsetMin = lRT.offsetMax = Vector2.zero;

                var living = livingGO.AddComponent<MetroMapMenu.LivingBackground>();
                var blobSprite = CreateRadialGradientSprite(256, Color.white, new Color(1f, 1f, 1f, 0f));

                var blobs = new[]
                {
                    new MetroMapMenu.LivingBackground.BlobDef
                    {
                        color       = livingBlob1Color,
                        basePos     = new Vector2(-0.32f,  0.25f),
                        baseSize    = 1700f,
                        phase       = 0f,
                        orbitRadius = 130f,
                        orbitSpeed  = 0.12f,
                        pulseSpeed  = 0.22f,
                        alphaBase   = 0.42f,
                        alphaAmp    = 0.10f,
                        colorDrift  = 0.06f
                    },
                    new MetroMapMenu.LivingBackground.BlobDef
                    {
                        color       = livingBlob2Color,
                        basePos     = new Vector2( 0.40f, -0.30f),
                        baseSize    = 1500f,
                        phase       = 2.1f,
                        orbitRadius = 160f,
                        orbitSpeed  = 0.09f,
                        pulseSpeed  = 0.18f,
                        alphaBase   = 0.35f,
                        alphaAmp    = 0.09f,
                        colorDrift  = 0.08f
                    },
                    new MetroMapMenu.LivingBackground.BlobDef
                    {
                        color       = livingBlob3Color,
                        basePos     = new Vector2( 0.28f,  0.35f),
                        baseSize    = 1300f,
                        phase       = 4.3f,
                        orbitRadius = 150f,
                        orbitSpeed  = 0.11f,
                        pulseSpeed  = 0.26f,
                        alphaBase   = 0.30f,
                        alphaAmp    = 0.08f,
                        colorDrift  = 0.10f
                    }
                };

                for (int i = 0; i < blobs.Length; i++)
                {
                    blobs[i].orbitSpeed *= livingMovementSpeed;
                    blobs[i].pulseSpeed *= livingPulseSpeed;
                    blobs[i].alphaBase = Mathf.Clamp01(blobs[i].alphaBase * livingIntensity);
                    blobs[i].alphaAmp = Mathf.Clamp01(blobs[i].alphaAmp * livingIntensity);
                }

                living.Initialize(blobSprite, blobs, _bgBaseImage);
            }

            var gridGO = new GameObject("Grid", typeof(RectTransform), typeof(RawImage));
            gridGO.transform.SetParent(rt, false);
            var gRT = (RectTransform)gridGO.transform;
            gRT.anchorMin = Vector2.zero;
            gRT.anchorMax = Vector2.one;
            gRT.offsetMin = gRT.offsetMax = Vector2.zero;
            var gridRaw = gridGO.GetComponent<RawImage>();
            gridRaw.texture = CreateGridTexture(120, 1);
            gridRaw.color = new Color(0.35f, 0.5f, 0.8f, 0.055f);
            gridRaw.raycastTarget = false;
            gridRaw.uvRect = new Rect(0, 0, referenceResolution.x / 120f, referenceResolution.y / 120f);

            var vigGO = new GameObject("Vignette", typeof(RectTransform), typeof(Image));
            vigGO.transform.SetParent(rt, false);
            var vRT = (RectTransform)vigGO.transform;
            vRT.anchorMin = Vector2.zero;
            vRT.anchorMax = Vector2.one;
            vRT.offsetMin = vRT.offsetMax = Vector2.zero;
            var vigImg = vigGO.GetComponent<Image>();
            vigImg.sprite = CreateVignetteSprite(512);
            vigImg.color = Color.white;
            vigImg.raycastTarget = false;
        }

        private void BuildPauseHeader(Transform parent)
        {
            var headGO = new GameObject("PauseHeader", typeof(RectTransform), typeof(CanvasGroup));
            headGO.transform.SetParent(parent, false);
            var rt = (RectTransform)headGO.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -34f);
            rt.sizeDelta = new Vector2(540f, 88f);

            _headerGroup = headGO.GetComponent<CanvasGroup>();
            _headerGroup.alpha = 0f;
            _headerGroup.blocksRaycasts = false;
            _headerGroup.interactable = false;

            var glowGO = new GameObject("HeaderGlow", typeof(RectTransform), typeof(Image));
            glowGO.transform.SetParent(rt, false);
            var glRT = (RectTransform)glowGO.transform;
            glRT.anchorMin = glRT.anchorMax = new Vector2(0.5f, 0.5f);
            glRT.sizeDelta = new Vector2(680f, 120f);
            var glImg = glowGO.GetComponent<Image>();
            glImg.sprite = CreateRadialGradientSprite(128,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.20f),
                new Color(accentColor.r, accentColor.g, accentColor.b, 0f));
            glImg.raycastTarget = false;

            var title = CreateLabel(rt, pauseTitleText, TextAnchor.UpperCenter, fontSize + 14);
            title.fontStyle = FontStyle.Bold;
            title.color = accentColor;
            var tRT = title.GetComponent<RectTransform>();
            tRT.anchorMin = new Vector2(0f, 0.42f);
            tRT.anchorMax = new Vector2(1f, 1f);
            tRT.offsetMin = tRT.offsetMax = Vector2.zero;

            var sub = CreateLabel(rt, pauseSubtitleText, TextAnchor.LowerCenter, Mathf.Max(16, fontSize - 8));
            sub.color = new Color(textColor.r, textColor.g, textColor.b, 0.68f);
            var sRT = sub.GetComponent<RectTransform>();
            sRT.anchorMin = new Vector2(0f, 0f);
            sRT.anchorMax = new Vector2(1f, 0.45f);
            sRT.offsetMin = sRT.offsetMax = Vector2.zero;

            var lineGO = new GameObject("HeaderLine", typeof(RectTransform), typeof(Image));
            lineGO.transform.SetParent(rt, false);
            var lRT = (RectTransform)lineGO.transform;
            lRT.anchorMin = new Vector2(0.24f, 0.44f);
            lRT.anchorMax = new Vector2(0.76f, 0.44f);
            lRT.sizeDelta = new Vector2(0f, 2f);
            var lImg = lineGO.GetComponent<Image>();
            lImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.45f);
            lImg.raycastTarget = false;
        }

        public void ShowBackdrop(bool instant = false)
        {
            if (_backdropRoutine != null)
            {
                StopCoroutine(_backdropRoutine);
                _backdropRoutine = null;
            }

            float target = Mathf.Clamp01(backdropAlpha);
            if (instant || backdropFadeDuration <= 0.01f)
            {
                if (_backdropGroup != null) _backdropGroup.alpha = target;
                if (_headerGroup != null) _headerGroup.alpha = 1f;
                return;
            }

            _backdropRoutine = StartCoroutine(AnimateBackdrop(target, 1f, backdropFadeDuration));
        }

        public void FadeOutBackdrop(float fallDuration = 0.4f)
        {
            if (_backdropRoutine != null)
            {
                StopCoroutine(_backdropRoutine);
                _backdropRoutine = null;
            }

            float dur = Mathf.Max(0.05f, Mathf.Min(backdropFadeDuration, fallDuration));
            _backdropRoutine = StartCoroutine(AnimateBackdrop(0f, 0f, dur));
        }

        private IEnumerator AnimateBackdrop(float targetBgAlpha, float targetHeaderAlpha, float dur)
        {
            float startBg = _backdropGroup != null ? _backdropGroup.alpha : 0f;
            float startHd = _headerGroup != null ? _headerGroup.alpha : 0f;
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float smooth = t * t * (3f - 2f * t);
                if (_backdropGroup != null) _backdropGroup.alpha = Mathf.Lerp(startBg, targetBgAlpha, smooth);
                if (_headerGroup != null) _headerGroup.alpha = Mathf.Lerp(startHd, targetHeaderAlpha, smooth);
                yield return null;
            }

            if (_backdropGroup != null) _backdropGroup.alpha = targetBgAlpha;
            if (_headerGroup != null) _headerGroup.alpha = targetHeaderAlpha;
            _backdropRoutine = null;
        }

        private Vector2 ComputeFanTargetPosition(int index, int total)
        {
            float t01 = total <= 1 ? 0.5f : (float)index / (total - 1);
            float spread = Mathf.Lerp(-fanAngle * 0.5f, fanAngle * 0.5f, t01);
            float angle = fanBaseAngle + spread;
            float rad = angle * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * fanRadius;
        }

        private Color ResolveItemAccent(string label)
        {
            string l = (label ?? string.Empty).Trim().ToLowerInvariant();
            if (l.Contains("меню") || l.Contains("menu") || l.Contains("выход"))
                return dangerColor;
            if (l.Contains("продолж") || l.Contains("resume"))
                return accentColor;
            return Color.Lerp(accentColor, textColor, 0.35f);
        }

        private RectTransform CreateItem(int index)
        {
            string label = itemLabels[index];
            Color itemAccent = ResolveItemAccent(label);

            var go = new GameObject($"PauseItem_{index}",
                typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(_fanRoot, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = buttonSize;

            var glowGO = new GameObject("Glow", typeof(RectTransform), typeof(Image));
            glowGO.transform.SetParent(go.transform, false);
            var glowRT = (RectTransform)glowGO.transform;
            glowRT.anchorMin = new Vector2(0.5f, 0.5f);
            glowRT.anchorMax = new Vector2(0.5f, 0.5f);
            glowRT.sizeDelta = new Vector2(buttonSize.x * 1.38f, buttonSize.y * 2.15f);
            var glowImg = glowGO.GetComponent<Image>();
            glowImg.sprite = _glowSprite;
            glowImg.color = new Color(itemAccent.r, itemAccent.g, itemAccent.b, 0f);
            glowImg.raycastTarget = false;

            var bodyGO = new GameObject("Body", typeof(RectTransform), typeof(Image), typeof(Button));
            bodyGO.transform.SetParent(go.transform, false);
            var bodyRT = (RectTransform)bodyGO.transform;
            bodyRT.anchorMin = Vector2.zero;
            bodyRT.anchorMax = Vector2.one;
            bodyRT.offsetMin = bodyRT.offsetMax = Vector2.zero;

            var img = bodyGO.GetComponent<Image>();
            img.sprite = _roundedButtonSprite;
            img.type = Image.Type.Sliced;
            img.color = panelColor;
            img.raycastTarget = true;

            var borderGO = new GameObject("Border", typeof(RectTransform), typeof(Image));
            borderGO.transform.SetParent(bodyGO.transform, false);
            var borderRT = (RectTransform)borderGO.transform;
            borderRT.anchorMin = Vector2.zero;
            borderRT.anchorMax = Vector2.one;
            borderRT.offsetMin = borderRT.offsetMax = Vector2.zero;
            var borderImg = borderGO.GetComponent<Image>();
            borderImg.sprite = _roundedBorderSprite;
            borderImg.type = Image.Type.Sliced;
            borderImg.color = new Color(itemAccent.r, itemAccent.g, itemAccent.b, 0.35f);
            borderImg.raycastTarget = false;

            var pillGO = new GameObject("AccentPill", typeof(RectTransform), typeof(Image));
            pillGO.transform.SetParent(bodyGO.transform, false);
            var pillRT = (RectTransform)pillGO.transform;
            pillRT.anchorMin = new Vector2(0f, 0.5f);
            pillRT.anchorMax = new Vector2(0f, 0.5f);
            pillRT.pivot = new Vector2(0f, 0.5f);
            pillRT.anchoredPosition = new Vector2(14f, 0f);
            pillRT.sizeDelta = new Vector2(5f, buttonSize.y * 0.44f);
            var pillImg = pillGO.GetComponent<Image>();
            pillImg.sprite = _roundedButtonSprite;
            pillImg.type = Image.Type.Sliced;
            pillImg.color = new Color(itemAccent.r, itemAccent.g, itemAccent.b, 0.85f);
            pillImg.raycastTarget = false;

            var textGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
            textGO.transform.SetParent(bodyGO.transform, false);
            var trt = (RectTransform)textGO.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(26f, 0f);
            trt.offsetMax = new Vector2(-16f, 0f);

            var txt = textGO.GetComponent<Text>();
            txt.font = ResolveFont();
            txt.text = label;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = textColor;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.raycastTarget = false;

            var fx = bodyGO.AddComponent<MenuButtonFx>();
            fx.targetScaleRoot = rt;
            fx.background = img;
            fx.border = borderImg;
            fx.glow = glowImg;
            fx.label = txt;
            fx.baseBgColor = panelColor;
            fx.hoverBgColor = Color.Lerp(panelColor, itemAccent, 0.24f);
            fx.idleBorderColor = new Color(itemAccent.r, itemAccent.g, itemAccent.b, 0.35f);
            fx.hoverBorderColor = new Color(itemAccent.r, itemAccent.g, itemAccent.b, 0.95f);
            fx.glowColor = itemAccent;
            fx.baseTextColor = textColor;
            fx.hoverTextColor = Color.white;
            fx.onHoverEnter = PlayHoverFx;
            fx.onClickSound = PlayClickFx;

            var btn = bodyGO.GetComponent<Button>();
            int captured = index;
            btn.onClick.AddListener(() => OnItemClicked(captured));

            return rt;
        }

        private void BuildSettingsSubMenu(Transform parent)
        {
            var panelGO = new GameObject("SettingsSubMenuPanel",
                typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            panelGO.transform.SetParent(parent, false);

            _settingsPanel = (RectTransform)panelGO.transform;
            _settingsCanvasGroup = panelGO.GetComponent<CanvasGroup>();
            _settingsPanel.anchorMin = _settingsPanel.anchorMax = new Vector2(0.5f, 0.5f);
            _settingsPanel.pivot = new Vector2(0.5f, 0.5f);
            _settingsPanel.sizeDelta = subMenuPanelSize;
            _settingsCenterPos = Vector2.zero;
            _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;

            var bg = panelGO.GetComponent<Image>();
            bg.sprite = _roundedPanelSprite;
            bg.type = Image.Type.Sliced;
            bg.color = subPanelColor;

            var borderGO = new GameObject("PanelBorder", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            borderGO.transform.SetParent(panelGO.transform, false);
            borderGO.GetComponent<LayoutElement>().ignoreLayout = true;
            var bRT = (RectTransform)borderGO.transform;
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            var bImg = borderGO.GetComponent<Image>();
            bImg.sprite = _roundedPanelBorderSprite;
            bImg.type = Image.Type.Sliced;
            bImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.32f);
            bImg.raycastTarget = false;

            var vlg = panelGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(48, 48, 36, 36);
            vlg.spacing = 18f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            CreateSectionTitle(_settingsPanel, "НАСТРОЙКИ");

            _musicSlider = CreateSliderRow(_settingsPanel, "Музыка (Music)", 0f, 1f, v =>
            {
                _musicVol = v;
                PlayerPrefs.SetFloat(PrefMusicVolume, v);
                ApplyMusicVolume(v);
            });

            _sfxSlider = CreateSliderRow(_settingsPanel, "Эффекты (SFX)", 0f, 1f, v =>
            {
                _sfxVol = v;
                PlayerPrefs.SetFloat(PrefSfxVolume, v);
                ApplySfxVolume(v);
            });

            _vibrationToggle = CreateToggleRow(_settingsPanel, "Вибрация (Vibration)", isOn =>
            {
                VibrationEnabled = isOn;
                PlayerPrefs.SetInt(PrefVibration, isOn ? 1 : 0);
                OnVibrationChanged?.Invoke(isOn);
                if (isOn) PulseMobileVibration();
            });

            _sensitivitySlider = CreateSliderRow(_settingsPanel, "Чувствительность", 0.2f, 2.5f, v =>
            {
                InputSensitivity = v;
                PlayerPrefs.SetFloat(PrefSensitivity, v);
                UpdateSensitivityLabel(v);
                OnSensitivityChanged?.Invoke(v);
            }, out _sensitivityValueText);

            var schemeRow = CreateRowContainer(_settingsPanel, 62f);
            _controlSchemeButton = CreateStyledButton(schemeRow, "Раскладка", panelColor, accentColor, () =>
            {
                int count = (controlSchemeNames != null && controlSchemeNames.Length > 0)
                    ? controlSchemeNames.Length
                    : 2;
                ControlSchemeIndex = (ControlSchemeIndex + 1) % count;
                PlayerPrefs.SetInt(PrefControlScheme, ControlSchemeIndex);
                UpdateControlSchemeLabel();
                OnControlSchemeChanged?.Invoke(ControlSchemeIndex);
            });
            _controlSchemeText = _controlSchemeButton.GetComponentInChildren<Text>();

            var qualTitleRow = CreateRowContainer(_settingsPanel, 34f);
            var qTitle = CreateLabel(qualTitleRow, "Графика", TextAnchor.MiddleLeft, Mathf.Max(20, fontSize - 2));
            var qRT = qTitle.GetComponent<RectTransform>();
            qRT.anchorMin = Vector2.zero;
            qRT.anchorMax = Vector2.one;
            qRT.offsetMin = qRT.offsetMax = Vector2.zero;

            var qualRow = CreateRowContainer(_settingsPanel, 60f);
            var hlg = qualRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 16f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            string[] qualLabels = { "Низкое", "Среднее", "Высокое" };
            for (int q = 0; q < 3; q++)
            {
                int capturedQ = q;
                _qualityButtons[q] = CreateStyledButton(qualRow, qualLabels[q], panelColor, accentColor, () =>
                {
                    _qualityIdx = capturedQ;
                    PlayerPrefs.SetInt(PrefQualityLevel, capturedQ);
                    ApplyQuality(capturedQ);
                    UpdateQualityButtonsVisual();
                });
            }

            var backRow = CreateRowContainer(_settingsPanel, 68f);
            CreateStyledButton(backRow, "Назад",
                Color.Lerp(panelColor, accentColor, 0.22f), accentColor, () =>
                {
                    if (PauseMenuController.Instance != null)
                        PauseMenuController.Instance.NavigateBackFromSubMenu();
                });

            panelGO.SetActive(false);
        }

        private void BuildConfirmDialog(Transform parent)
        {
            _confirmDialog = new GameObject("ConfirmMainMenuDialog",
                typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            _confirmDialog.transform.SetParent(parent, false);

            _confirmRT = _confirmDialog.GetComponent<RectTransform>();
            _confirmCanvasGroup = _confirmDialog.GetComponent<CanvasGroup>();
            _confirmRT.anchorMin = _confirmRT.anchorMax = new Vector2(0.5f, 0.5f);
            _confirmRT.pivot = new Vector2(0.5f, 0.5f);
            _confirmRT.sizeDelta = new Vector2(560f, 270f);

            var img = _confirmDialog.GetComponent<Image>();
            img.sprite = _roundedPanelSprite;
            img.type = Image.Type.Sliced;
            img.color = new Color(0.05f, 0.06f, 0.10f, 0.98f);

            var borderGO = new GameObject("DialogBorder", typeof(RectTransform), typeof(Image));
            borderGO.transform.SetParent(_confirmDialog.transform, false);
            var bRT = (RectTransform)borderGO.transform;
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            var bImg = borderGO.GetComponent<Image>();
            bImg.sprite = _roundedPanelBorderSprite;
            bImg.type = Image.Type.Sliced;
            bImg.color = new Color(dangerColor.r, dangerColor.g, dangerColor.b, 0.55f);
            bImg.raycastTarget = false;

            var msgGO = new GameObject("Message", typeof(RectTransform), typeof(Text));
            msgGO.transform.SetParent(_confirmDialog.transform, false);
            var msgRT = msgGO.GetComponent<RectTransform>();
            msgRT.anchorMin = new Vector2(0.08f, 0.42f);
            msgRT.anchorMax = new Vector2(0.92f, 0.88f);
            msgRT.offsetMin = msgRT.offsetMax = Vector2.zero;

            var msgTxt = msgGO.GetComponent<Text>();
            msgTxt.font = ResolveFont();
            msgTxt.text = "Выйти в меню? Прогресс будет потерян";
            msgTxt.alignment = TextAnchor.MiddleCenter;
            msgTxt.color = textColor;
            msgTxt.fontSize = fontSize;
            msgTxt.raycastTarget = false;

            var yesBtn = CreateStyledButton(_confirmDialog.transform, "Да",
                Color.Lerp(panelColor, dangerColor, 0.35f), dangerColor, ConfirmExitToMainMenu);
            var yesRT = yesBtn.GetComponent<RectTransform>();
            yesRT.anchorMin = new Vector2(0.11f, 0.13f);
            yesRT.anchorMax = new Vector2(0.46f, 0.36f);
            yesRT.offsetMin = yesRT.offsetMax = Vector2.zero;

            var noBtn = CreateStyledButton(_confirmDialog.transform, "Нет",
                panelColor, accentColor, CloseConfirmDialog);
            var noRT = noBtn.GetComponent<RectTransform>();
            noRT.anchorMin = new Vector2(0.54f, 0.13f);
            noRT.anchorMax = new Vector2(0.89f, 0.36f);
            noRT.offsetMin = noRT.offsetMax = Vector2.zero;

            _confirmDialog.SetActive(false);
        }

        private RectTransform CreateRowContainer(Transform parent, float height)
        {
            var go = new GameObject("Row", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(0f, height);
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = height;
            le.flexibleWidth = 1f;
            return rt;
        }

        private void CreateSectionTitle(Transform parent, string title)
        {
            var row = CreateRowContainer(parent, 54f);
            var txt = CreateLabel(row, title, TextAnchor.MiddleCenter, fontSize + 8);
            txt.fontStyle = FontStyle.Bold;
            txt.color = accentColor;
            var rt = txt.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;

            var lineGO = new GameObject("TitleUnderline", typeof(RectTransform), typeof(Image));
            lineGO.transform.SetParent(row, false);
            var lRT = (RectTransform)lineGO.transform;
            lRT.anchorMin = new Vector2(0.22f, 0f);
            lRT.anchorMax = new Vector2(0.78f, 0f);
            lRT.sizeDelta = new Vector2(0f, 2f);
            lRT.anchoredPosition = new Vector2(0f, 2f);
            var lImg = lineGO.GetComponent<Image>();
            lImg.sprite = _roundedButtonSprite;
            lImg.type = Image.Type.Sliced;
            lImg.color = new Color(accentColor.r, accentColor.g, accentColor.b, 0.45f);
            lImg.raycastTarget = false;
        }

        private Text CreateLabel(Transform parent, string text, TextAnchor align, int size)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = ResolveFont();
            txt.text = text;
            txt.alignment = align;
            txt.color = textColor;
            txt.fontSize = size;
            txt.raycastTarget = false;
            return txt;
        }

        private Slider CreateSliderRow(Transform parent, string label, float min, float max, UnityAction<float> onChanged, out Text valueLabel)
        {
            var row = CreateRowContainer(parent, 58f);

            var lbl = CreateLabel(row, label, TextAnchor.MiddleLeft, Mathf.Max(20, fontSize - 2));
            lbl.resizeTextForBestFit = true;
            lbl.resizeTextMinSize = 14;
            lbl.resizeTextMaxSize = Mathf.Max(20, fontSize - 2);
            var lblRT = lbl.GetComponent<RectTransform>();
            lblRT.anchorMin = new Vector2(0f, 0f);
            lblRT.anchorMax = new Vector2(0.44f, 1f);
            lblRT.offsetMin = lblRT.offsetMax = Vector2.zero;

            var sliderGO = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            sliderGO.transform.SetParent(row, false);
            var sRT = sliderGO.GetComponent<RectTransform>();
            sRT.anchorMin = new Vector2(0.46f, 0f);
            sRT.anchorMax = new Vector2(0.84f, 1f);
            sRT.offsetMin = sRT.offsetMax = Vector2.zero;

            const float trackHeight = 12f;
            const float handleSize = 28f;

            var bgGO = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGO.transform.SetParent(sliderGO.transform, false);
            var bgRT = bgGO.GetComponent<RectTransform>();
            bgRT.anchorMin = new Vector2(0f, 0.5f);
            bgRT.anchorMax = new Vector2(1f, 0.5f);
            bgRT.sizeDelta = new Vector2(0f, trackHeight);
            bgRT.anchoredPosition = Vector2.zero;
            var bgImg = bgGO.GetComponent<Image>();
            bgImg.sprite = _roundedButtonSprite;
            bgImg.type = Image.Type.Sliced;
            bgImg.color = new Color(0.18f, 0.21f, 0.28f, 1f);

            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderGO.transform, false);
            var faRT = fillArea.GetComponent<RectTransform>();
            faRT.anchorMin = new Vector2(0f, 0.5f);
            faRT.anchorMax = new Vector2(1f, 0.5f);
            faRT.sizeDelta = new Vector2(0f, trackHeight);
            faRT.anchoredPosition = Vector2.zero;

            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            var fRT = fill.GetComponent<RectTransform>();
            fRT.anchorMin = Vector2.zero;
            fRT.anchorMax = new Vector2(0f, 1f);
            fRT.sizeDelta = Vector2.zero;
            var fillImg = fill.GetComponent<Image>();
            fillImg.sprite = _roundedButtonSprite;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = accentColor;

            var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderGO.transform, false);
            var haRT = handleArea.GetComponent<RectTransform>();
            haRT.anchorMin = new Vector2(0f, 0.5f);
            haRT.anchorMax = new Vector2(1f, 0.5f);
            haRT.sizeDelta = new Vector2(-handleSize, handleSize);
            haRT.anchoredPosition = Vector2.zero;

            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(handleArea.transform, false);
            var hRT = handle.GetComponent<RectTransform>();
            hRT.sizeDelta = new Vector2(handleSize, 0f);
            var handleImg = handle.GetComponent<Image>();
            handleImg.sprite = _circleSprite;
            handleImg.preserveAspect = true;
            handleImg.color = Color.white;

            var valTxt = CreateLabel(row, "0%", TextAnchor.MiddleRight, Mathf.Max(20, fontSize - 2));
            valTxt.color = accentColor;
            var vRT = valTxt.GetComponent<RectTransform>();
            vRT.anchorMin = new Vector2(0.86f, 0f);
            vRT.anchorMax = new Vector2(1f, 1f);
            vRT.offsetMin = vRT.offsetMax = Vector2.zero;
            valueLabel = valTxt;

            var slider = sliderGO.GetComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.fillRect = fRT;
            slider.handleRect = hRT;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;

            Text capturedVal = valTxt;
            slider.onValueChanged.AddListener(val =>
            {
                capturedVal.text = Mathf.RoundToInt(Mathf.InverseLerp(min, max, val) * 100f) + "%";
                onChanged?.Invoke(val);
            });

            return slider;
        }

        private Slider CreateSliderRow(Transform parent, string label, float min, float max, UnityAction<float> onChanged)
        {
            return CreateSliderRow(parent, label, min, max, onChanged, out _);
        }

        private Toggle CreateToggleRow(Transform parent, string label, UnityAction<bool> onChanged)
        {
            var row = CreateRowContainer(parent, 58f);

            var lbl = CreateLabel(row, label, TextAnchor.MiddleLeft, Mathf.Max(20, fontSize - 2));
            lbl.resizeTextForBestFit = true;
            lbl.resizeTextMinSize = 14;
            lbl.resizeTextMaxSize = Mathf.Max(20, fontSize - 2);
            var lblRT = lbl.GetComponent<RectTransform>();
            lblRT.anchorMin = new Vector2(0f, 0f);
            lblRT.anchorMax = new Vector2(0.82f, 1f);
            lblRT.offsetMin = lblRT.offsetMax = Vector2.zero;

            var toggleGO = new GameObject("Toggle", typeof(RectTransform), typeof(Toggle));
            toggleGO.transform.SetParent(row, false);
            var tRT = toggleGO.GetComponent<RectTransform>();
            tRT.anchorMin = new Vector2(1f, 0.5f);
            tRT.anchorMax = new Vector2(1f, 0.5f);
            tRT.pivot = new Vector2(1f, 0.5f);
            tRT.sizeDelta = new Vector2(42f, 42f);
            tRT.anchoredPosition = Vector2.zero;

            var boxGO = new GameObject("Background", typeof(RectTransform), typeof(Image));
            boxGO.transform.SetParent(toggleGO.transform, false);
            var bRT = boxGO.GetComponent<RectTransform>();
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            var boxImg = boxGO.GetComponent<Image>();
            boxImg.sprite = _roundedButtonSprite;
            boxImg.type = Image.Type.Sliced;
            boxImg.color = new Color(0.18f, 0.22f, 0.30f, 1f);

            var checkGO = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
            checkGO.transform.SetParent(boxGO.transform, false);
            var cRT = checkGO.GetComponent<RectTransform>();
            cRT.anchorMin = new Vector2(0.22f, 0.22f);
            cRT.anchorMax = new Vector2(0.78f, 0.78f);
            cRT.offsetMin = cRT.offsetMax = Vector2.zero;
            var checkImg = checkGO.GetComponent<Image>();
            checkImg.sprite = _roundedButtonSprite;
            checkImg.type = Image.Type.Sliced;
            checkImg.color = accentColor;

            var toggle = toggleGO.GetComponent<Toggle>();
            toggle.graphic = checkImg;
            toggle.targetGraphic = boxImg;
            toggle.onValueChanged.AddListener(onChanged);

            return toggle;
        }

        private Button CreateStyledButton(Transform parent, string label, Color bgColor, Color ringAccent, UnityAction onClick)
        {
            var go = new GameObject("Button_" + label,
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var btnRT = (RectTransform)go.transform;
            btnRT.anchorMin = Vector2.zero;
            btnRT.anchorMax = Vector2.one;
            btnRT.offsetMin = btnRT.offsetMax = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.sprite = _roundedButtonSprite;
            img.type = Image.Type.Sliced;
            img.color = bgColor;

            var borderGO = new GameObject("Border", typeof(RectTransform), typeof(Image));
            borderGO.transform.SetParent(go.transform, false);
            var bRT = (RectTransform)borderGO.transform;
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            var bImg = borderGO.GetComponent<Image>();
            bImg.sprite = _roundedBorderSprite;
            bImg.type = Image.Type.Sliced;
            bImg.color = new Color(ringAccent.r, ringAccent.g, ringAccent.b, 0.38f);
            bImg.raycastTarget = false;

            int maxBtnFontSize = Mathf.Max(20, fontSize - 1);
            var txt = CreateLabel(go.transform, label, TextAnchor.MiddleCenter, maxBtnFontSize);
            txt.fontStyle = FontStyle.Bold;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 14;
            txt.resizeTextMaxSize = maxBtnFontSize;
            var tRT = txt.GetComponent<RectTransform>();
            tRT.anchorMin = Vector2.zero;
            tRT.anchorMax = Vector2.one;
            tRT.offsetMin = new Vector2(18f, 4f);
            tRT.offsetMax = new Vector2(-18f, -4f);

            var fx = go.AddComponent<MenuButtonFx>();
            fx.targetScaleRoot = (RectTransform)go.transform;
            fx.background = img;
            fx.border = bImg;
            fx.label = txt;
            fx.baseBgColor = bgColor;
            fx.hoverBgColor = Color.Lerp(bgColor, ringAccent, 0.25f);
            fx.idleBorderColor = new Color(ringAccent.r, ringAccent.g, ringAccent.b, 0.38f);
            fx.hoverBorderColor = new Color(ringAccent.r, ringAccent.g, ringAccent.b, 0.92f);
            fx.glowColor = ringAccent;
            fx.baseTextColor = textColor;
            fx.hoverTextColor = Color.white;
            fx.hoverScale = 1.035f;
            fx.onHoverEnter = PlayHoverFx;
            fx.onClickSound = PlayClickFx;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(onClick);
            return btn;
        }

        // ---------- Settings UI helpers ----------

        private void SyncSettingsUI()
        {
            if (_musicSlider != null)
            {
                _musicSlider.SetValueWithoutNotify(_musicVol);
                UpdateSliderPercentText(_musicSlider, _musicVol);
            }

            if (_sfxSlider != null)
            {
                _sfxSlider.SetValueWithoutNotify(_sfxVol);
                UpdateSliderPercentText(_sfxSlider, _sfxVol);
            }

            if (_vibrationToggle != null)
                _vibrationToggle.SetIsOnWithoutNotify(VibrationEnabled);

            if (_sensitivitySlider != null)
            {
                _sensitivitySlider.SetValueWithoutNotify(InputSensitivity);
                UpdateSensitivityLabel(InputSensitivity);
            }

            UpdateControlSchemeLabel();
            UpdateQualityButtonsVisual();
        }

        private void UpdateSliderPercentText(Slider slider, float val)
        {
            var parentRow = slider.transform.parent;
            if (parentRow == null) return;
            var texts = parentRow.GetComponentsInChildren<Text>();
            if (texts.Length > 0)
            {
                var pctText = texts[texts.Length - 1];
                pctText.text = Mathf.RoundToInt(Mathf.InverseLerp(slider.minValue, slider.maxValue, val) * 100f) + "%";
            }
        }

        private void UpdateSensitivityLabel(float val)
        {
            if (_sensitivityValueText != null)
                _sensitivityValueText.text = val.ToString("0.0") + "x";
        }

        private void UpdateControlSchemeLabel()
        {
            if (_controlSchemeText == null) return;
            if (controlSchemeNames != null && controlSchemeNames.Length > 0)
                _controlSchemeText.text = controlSchemeNames[ControlSchemeIndex % controlSchemeNames.Length];
            else
                _controlSchemeText.text = ControlSchemeIndex == 0 ? "Раскладка A (Обычная)" : "Раскладка B (Инверсия)";
        }

        private void UpdateQualityButtonsVisual()
        {
            for (int i = 0; i < _qualityButtons.Length; i++)
            {
                if (_qualityButtons[i] == null) continue;
                var fx = _qualityButtons[i].GetComponent<MenuButtonFx>();
                bool active = (i == _qualityIdx);
                Color baseCol = active ? Color.Lerp(panelColor, accentColor, 0.34f) : panelColor;
                Color borderCol = active
                    ? new Color(accentColor.r, accentColor.g, accentColor.b, 0.95f)
                    : new Color(accentColor.r, accentColor.g, accentColor.b, 0.35f);

                _qualityButtons[i].GetComponent<Image>().color = baseCol;
                if (fx != null)
                {
                    fx.baseBgColor = baseCol;
                    fx.idleBorderColor = borderCol;
                    if (fx.border != null) fx.border.color = borderCol;
                    if (fx.label != null) fx.label.color = active ? Color.white : textColor;
                }
            }
        }

        // ---------- Apply audio / graphics ----------

        private void ApplyMusicVolume(float normalized01)
        {
            if (audioMixer != null && !string.IsNullOrEmpty(musicVolumeParam))
            {
                float db = normalized01 <= 0.0001f ? -80f : Mathf.Log10(normalized01) * 20f;
                audioMixer.SetFloat(musicVolumeParam, db);
            }

            // Музыка = RadioController. Устанавливаем BaseVolume — RadioController
            // сам применит его во время ближайшего fade-in (или сразу, если не подавлен).
            if (_discoveredRadios != null)
            {
                foreach (var radio in _discoveredRadios)
                {
                    if (radio == null) continue;
                    radio.BaseVolume = normalized01;
                }
            }

            // Ручные оверрайды (опционально).
            if (musicSources != null)
            {
                foreach (var src in musicSources)
                    if (src != null) src.volume = normalized01;
            }
        }

        private void ApplySfxVolume(float normalized01)
        {
            if (audioMixer != null && !string.IsNullOrEmpty(sfxVolumeParam))
            {
                float db = normalized01 <= 0.0001f ? -80f : Mathf.Log10(normalized01) * 20f;
                audioMixer.SetFloat(sfxVolumeParam, db);
            }

            // TrainSoundController — через множитель, потому что его Update()
            // перезаписывает volume каждый кадр своим расчётом.
            if (_discoveredTrainSounds != null)
            {
                foreach (var ts in _discoveredTrainSounds)
                {
                    if (ts == null) continue;
                    ts.SfxVolumeMultiplier = normalized01;
                }
            }

            // Остальные SFX-источники — напрямую.
            if (_discoveredSfxSources != null)
            {
                foreach (var src in _discoveredSfxSources)
                {
                    if (src == null) continue;
                    src.volume = normalized01;
                }
            }

            // Ручные оверрайды (опционально).
            if (sfxSources != null)
            {
                foreach (var src in sfxSources)
                    if (src != null) src.volume = normalized01;
            }
        }

        private void ApplyQuality(int index)
        {
            int count = QualitySettings.names.Length;
            if (count <= 0) return;

            int targetIndex = Mathf.Clamp(
                Mathf.RoundToInt((index / 2f) * (count - 1)),
                0,
                count - 1);
            QualitySettings.SetQualityLevel(targetIndex, true);
        }

        private void PulseMobileVibration()
        {
#if UNITY_ANDROID || UNITY_IOS
            if (VibrationEnabled)
                Handheld.Vibrate();
#endif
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

        // ---------- Item clicks ----------

        private void OnItemClicked(int index)
        {
            if (PauseMenuController.Instance != null && PauseMenuController.Instance.IsBusy)
                return;

            string label = (index >= 0 && index < itemLabels.Length)
                ? itemLabels[index].Trim().ToLowerInvariant()
                : string.Empty;

            if (label.Contains("продолж") || label.Contains("resume"))
            {
                PauseMenuController.Instance?.ResumeGame();
            }
            else if (label.Contains("настрой") || label.Contains("settings"))
            {
                PauseMenuController.Instance?.OpenSettingsSubMenu();
            }
            else if (label.Contains("заново") || label.Contains("restart"))
            {
                RestartCurrentRun();
            }
            else if (label.Contains("меню") || label.Contains("menu") || label.Contains("выход"))
            {
                OpenConfirmDialog();
            }
            else
            {
                Debug.Log($"[PauseMenu] Клик по пункту '{itemLabels[index]}' (index {index}).");
            }
        }

        // ---------- Confirm dialog ----------

        public void OpenConfirmDialog()
        {
            if (_confirmDialog == null) return;
            _confirmDialog.SetActive(true);
            if (_confirmRoutine != null) StopCoroutine(_confirmRoutine);
            _confirmRoutine = StartCoroutine(AnimateConfirmDialog(true));
        }

        public void CloseConfirmDialog()
        {
            if (_confirmDialog == null) return;
            if (!_confirmDialog.activeSelf) return;
            if (_confirmRoutine != null) StopCoroutine(_confirmRoutine);
            _confirmRoutine = StartCoroutine(AnimateConfirmDialog(false));
        }

        private IEnumerator AnimateConfirmDialog(bool show)
        {
            float dur = 0.22f;
            float elapsed = 0f;
            float startAlpha = _confirmCanvasGroup != null ? _confirmCanvasGroup.alpha : (show ? 0f : 1f);
            float endAlpha = show ? 1f : 0f;
            Vector3 startScale = _confirmRT != null ? _confirmRT.localScale : (show ? Vector3.one * 0.88f : Vector3.one);
            Vector3 endScale = show ? Vector3.one : Vector3.one * 0.9f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float inv = 1f - t;
                float e = show ? (1f - inv * inv * inv) : (t * t);

                if (_confirmCanvasGroup != null) _confirmCanvasGroup.alpha = Mathf.Lerp(startAlpha, endAlpha, e);
                if (_confirmRT != null) _confirmRT.localScale = Vector3.LerpUnclamped(startScale, endScale, e);
                yield return null;
            }

            if (_confirmCanvasGroup != null) _confirmCanvasGroup.alpha = endAlpha;
            if (_confirmRT != null) _confirmRT.localScale = endScale;
            if (!show && _confirmDialog != null) _confirmDialog.SetActive(false);
            _confirmRoutine = null;
        }

        // ---------- Scene navigation ----------

        public void RestartCurrentRun()
        {
            Time.timeScale = 1f;
            var active = SceneManager.GetActiveScene();
            SceneManager.LoadScene(active.buildIndex);
        }

        public void ConfirmExitToMainMenu()
        {
            if (_confirmDialog != null) _confirmDialog.SetActive(false);
            Time.timeScale = 1f;

            if (!string.IsNullOrEmpty(mainMenuSceneName) && Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            {
                SceneManager.LoadScene(mainMenuSceneName);
            }
            else if (useBuildIndexIfSceneMissing && mainMenuSceneBuildIndex >= 0 && mainMenuSceneBuildIndex < SceneManager.sceneCountInBuildSettings)
            {
                SceneManager.LoadScene(mainMenuSceneBuildIndex);
            }
            else
            {
                Debug.LogWarning($"[PauseMenu] Сцена главного меню '{mainMenuSceneName}' не найдена в Build Settings.");
            }
        }

        // ---------- Interactivity / visibility ----------

        public void SetInteractable(bool interactable)
        {
            if (_fanCanvasGroup != null)
            {
                _fanCanvasGroup.interactable = interactable;
                _fanCanvasGroup.blocksRaycasts = interactable;
            }

            if (_settingsCanvasGroup != null)
            {
                _settingsCanvasGroup.interactable = interactable;
                _settingsCanvasGroup.blocksRaycasts = interactable;
            }
        }

        /// <summary>Мгновенно сбрасывает все элементы в «невидимое» состояние перед открытием.</summary>
        public void HideAll()
        {
            EnsureDefaultCurves();
            IsSubMenuOpen = false;
            _isFallingOut = false;
            _currentParallax = Vector2.zero;
            if (_backdropRoutine != null) { StopCoroutine(_backdropRoutine); _backdropRoutine = null; }
            if (_confirmRoutine != null) { StopCoroutine(_confirmRoutine); _confirmRoutine = null; }
            if (_confirmDialog != null) _confirmDialog.SetActive(false);
            if (_backdropGroup != null) _backdropGroup.alpha = 0f;
            if (_headerGroup != null) _headerGroup.alpha = 0f;

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;
            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 1f;

            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                it.localScale = Vector3.zero;
                it.anchoredPosition = Vector2.zero;
                it.localRotation = Quaternion.identity;
                var cg = it.GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 0f;
                if (i < _itemRevealed.Count) _itemRevealed[i] = false;
            }

            if (_settingsPanel != null)
            {
                _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;
                _settingsPanel.gameObject.SetActive(false);
            }
            if (_settingsCanvasGroup != null)
                _settingsCanvasGroup.alpha = 0f;

            SetInteractable(true);
        }

        /// <summary>Останавливает все внутренние анимации (AnimateItem), запущенные на этом билдере.</summary>
        public void CancelRunningAnimations()
        {
            StopAllCoroutines();
        }

        // ---------- Animations (public API) ----------

        public IEnumerator RevealFan()
        {
            EnsureDefaultCurves();
            DiscoverAudioSources();
            ApplyMusicVolume(_musicVol);
            ApplySfxVolume(_sfxVol);
            IsSubMenuOpen = false;
            _isFallingOut = false;
            if (_confirmDialog != null) _confirmDialog.SetActive(false);

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;
            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 1f;

            if (_settingsPanel != null)
            {
                _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;
                _settingsPanel.gameObject.SetActive(false);
            }

            SetInteractable(true);

            int n = _items.Count;
            if (n == 0) yield break;

            for (int i = 0; i < n; i++)
            {
                if (i < _itemRevealed.Count) _itemRevealed[i] = false;
                StartCoroutine(AnimateItem(i, n));
                if (i < n - 1)
                    yield return new WaitForSecondsRealtime(delayBetweenItems);
            }

            yield return new WaitForSecondsRealtime(itemRevealDuration);
        }

        /// <summary>Плавно сдвигает веер влево за экран, а подменю настроек выдвигает справа на центр.</summary>
        public IEnumerator SlideToSubMenu()
        {
            EnsureDefaultCurves();
            if (_confirmDialog != null) _confirmDialog.SetActive(false);
            SetInteractable(false);

            if (_settingsPanel != null)
            {
                _settingsPanel.gameObject.SetActive(true);
                _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;
            }
            if (_settingsCanvasGroup != null)
                _settingsCanvasGroup.alpha = 0f;

            Vector2 fanStart = _fanRoot != null ? _fanRoot.anchoredPosition : _fanBaseAnchoredPos;
            Vector2 fanEnd = _fanBaseAnchoredPos + Vector2.left * Mathf.Abs(fanExitOffsetX);
            Vector2 subStart = _settingsPanel != null
                ? _settingsPanel.anchoredPosition
                : _settingsCenterPos + Vector2.right * Mathf.Abs(subMenuOffscreenOffsetX);
            Vector2 subEnd = _settingsCenterPos;

            float dur = Mathf.Max(0.0001f, subMenuSlideDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = subMenuSlideCurve.Evaluate(t);

                if (_fanRoot != null)
                    _fanRoot.anchoredPosition = Vector2.LerpUnclamped(fanStart, fanEnd, e);
                if (_fanCanvasGroup != null)
                    _fanCanvasGroup.alpha = Mathf.Lerp(1f, 0.25f, e);

                if (_settingsPanel != null)
                    _settingsPanel.anchoredPosition = Vector2.LerpUnclamped(subStart, subEnd, e);
                if (_settingsCanvasGroup != null)
                    _settingsCanvasGroup.alpha = Mathf.Lerp(0f, 1f, Mathf.Clamp01(t * 1.4f));

                yield return null;
            }

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = fanEnd;
            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 0f;

            if (_settingsPanel != null)
                _settingsPanel.anchoredPosition = subEnd;
            if (_settingsCanvasGroup != null)
                _settingsCanvasGroup.alpha = 1f;

            IsSubMenuOpen = true;
            SetInteractable(true);
        }

        /// <summary>Плавно сдвигает подменю вправо за экран и возвращает веер слева на исходные позиции.</summary>
        public IEnumerator SlideBackFromSubMenu()
        {
            EnsureDefaultCurves();
            if (_confirmDialog != null) _confirmDialog.SetActive(false);
            SetInteractable(false);

            for (int i = 0; i < _items.Count; i++)
            {
                if (i < _fanTargetPositions.Count)
                    _items[i].anchoredPosition = _fanTargetPositions[i];
                _items[i].localScale = Vector3.one;
                _items[i].localRotation = Quaternion.identity;
                var cg = _items[i].GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 1f;
                if (i < _itemRevealed.Count) _itemRevealed[i] = true;
            }

            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 0.25f;

            Vector2 subStart = _settingsPanel != null ? _settingsPanel.anchoredPosition : _settingsCenterPos;
            Vector2 subEnd = _settingsCenterPos + Vector2.right * Mathf.Abs(subMenuOffscreenOffsetX);

            Vector2 fanStart = _fanRoot != null
                ? _fanRoot.anchoredPosition
                : _fanBaseAnchoredPos + Vector2.left * Mathf.Abs(fanExitOffsetX);
            Vector2 fanEnd = _fanBaseAnchoredPos;

            float dur = Mathf.Max(0.0001f, subMenuSlideDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = subMenuSlideCurve.Evaluate(t);

                if (_settingsPanel != null)
                    _settingsPanel.anchoredPosition = Vector2.LerpUnclamped(subStart, subEnd, e);
                if (_settingsCanvasGroup != null)
                    _settingsCanvasGroup.alpha = Mathf.Lerp(1f, 0f, Mathf.Clamp01(t * 1.3f));

                if (_fanRoot != null)
                    _fanRoot.anchoredPosition = Vector2.LerpUnclamped(fanStart, fanEnd, e);
                if (_fanCanvasGroup != null)
                    _fanCanvasGroup.alpha = Mathf.Lerp(0.25f, 1f, Mathf.Clamp01(t * 1.25f));

                yield return null;
            }

            if (_settingsPanel != null)
            {
                _settingsPanel.anchoredPosition = subEnd;
                _settingsPanel.gameObject.SetActive(false);
            }
            if (_settingsCanvasGroup != null)
                _settingsCanvasGroup.alpha = 0f;

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = fanEnd;
            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 1f;

            IsSubMenuOpen = false;
            SetInteractable(true);
        }

        /// <summary>Плавно роняет все пункты вниз и завершается, когда все уже вне кадра.</summary>
        public IEnumerator FallDownAll()
        {
            EnsureDefaultCurves();
            _isFallingOut = true;
            if (_confirmDialog != null) _confirmDialog.SetActive(false);
            SetInteractable(false);

            if (_settingsPanel != null && _settingsPanel.gameObject.activeSelf)
                _settingsPanel.gameObject.SetActive(false);

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;
            if (_fanCanvasGroup != null)
                _fanCanvasGroup.alpha = 1f;

            int n = _items.Count;
            if (n == 0) yield break;

            int remaining = n;
            for (int i = 0; i < n; i++)
            {
                StartCoroutine(FallItem(i, () => remaining--));
                if (i < n - 1 && fallStagger > 0f)
                    yield return new WaitForSecondsRealtime(fallStagger);
            }

            while (remaining > 0) yield return null;
        }

        private IEnumerator AnimateItem(int index, int total)
        {
            var rt = _items[index];
            var cg = rt.GetComponent<CanvasGroup>();

            Vector2 target = index < _fanTargetPositions.Count
                ? _fanTargetPositions[index]
                : ComputeFanTargetPosition(index, total);

            float t01 = total <= 1 ? 0.5f : (float)index / (total - 1);
            float spread = Mathf.Lerp(-fanAngle * 0.5f, fanAngle * 0.5f, t01);
            float angle = fanBaseAngle + spread;
            Quaternion startRot = Quaternion.Euler(0f, 0f, -angle * 0.65f);
            Quaternion endRot = Quaternion.identity;

            float dur = Mathf.Max(0.0001f, itemRevealDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = revealCurve.Evaluate(t);

                rt.anchoredPosition = Vector2.LerpUnclamped(Vector2.zero, target, e);
                rt.localScale = Vector3.one * Mathf.Max(0f, e);
                rt.localRotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                if (cg != null)
                    cg.alpha = Mathf.Clamp01(t * 2.2f);

                yield return null;
            }

            rt.anchoredPosition = target;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            if (cg != null) cg.alpha = 1f;
            if (index < _itemRevealed.Count) _itemRevealed[index] = true;
        }

        private IEnumerator FallItem(int index, Action onDone)
        {
            var rt = _items[index];
            var cg = rt.GetComponent<CanvasGroup>();

            Vector2 startPos = rt.anchoredPosition;
            Vector2 endPos = startPos + Vector2.down * fallDistance;

            Quaternion startRot = rt.localRotation;
            float dirSign = (index % 2 == 0) ? 1f : -1f;
            Quaternion endRot = startRot * Quaternion.Euler(0f, 0f, fallTilt * dirSign);

            Vector3 startScale = rt.localScale;
            Vector3 endScale = startScale * 0.65f;

            float startAlpha = cg != null ? cg.alpha : 1f;

            float dur = Mathf.Max(0.0001f, fallDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = fallCurve.Evaluate(t);

                rt.anchoredPosition = Vector2.LerpUnclamped(startPos, endPos, e);
                rt.localRotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                rt.localScale = Vector3.LerpUnclamped(startScale, endScale, e);
                if (fadeWhileFalling && cg != null)
                    cg.alpha = Mathf.Lerp(startAlpha, 0f, e);

                yield return null;
            }

            rt.anchoredPosition = endPos;
            rt.localRotation = endRot;
            rt.localScale = endScale;
            if (cg != null) cg.alpha = 0f;

            onDone?.Invoke();
        }

        // ---------- Button FX ----------

        private sealed class MenuButtonFx : MonoBehaviour,
            IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
        {
            public RectTransform targetScaleRoot;
            public Image background;
            public Image border;
            public Image glow;
            public Text label;

            public Color baseBgColor;
            public Color hoverBgColor;
            public Color idleBorderColor;
            public Color hoverBorderColor;
            public Color glowColor;
            public Color baseTextColor;
            public Color hoverTextColor;
            public float hoverScale = 1.05f;

            public Action onHoverEnter;
            public Action onClickSound;

            private bool _hovered;
            private bool _pressed;
            private float _hoverAmt;
            private float _pulsePhase;

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (!_hovered)
                {
                    _hovered = true;
                    onHoverEnter?.Invoke();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _hovered = false;
                _pressed = false;
            }

            public void OnPointerDown(PointerEventData eventData)
            {
                _pressed = true;
                onClickSound?.Invoke();
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                _pressed = false;
            }

            private void OnDisable()
            {
                _hovered = false;
                _pressed = false;
                _hoverAmt = 0f;
            }

            private void Update()
            {
                float dt = Time.unscaledDeltaTime;
                float target = _hovered ? 1f : 0f;
                _hoverAmt = Mathf.Lerp(_hoverAmt, target, dt * 13f);
                _pulsePhase += dt * 4f;

                float pressMult = _pressed ? 0.96f : 1f;
                float scale = Mathf.Lerp(1f, hoverScale, _hoverAmt) * pressMult;

                if (targetScaleRoot != null && targetScaleRoot.localScale.x > 0.001f)
                {
                    if (targetScaleRoot.parent != null && targetScaleRoot.parent.name == "FanRoot")
                    {
                        float currentMag = targetScaleRoot.localScale.x;
                        if (currentMag > 0.85f)
                            targetScaleRoot.localScale = Vector3.one * scale;
                    }
                    else
                    {
                        targetScaleRoot.localScale = Vector3.one * scale;
                    }
                }

                if (background != null)
                    background.color = Color.Lerp(baseBgColor, hoverBgColor, _hoverAmt);

                if (border != null)
                    border.color = Color.Lerp(idleBorderColor, hoverBorderColor, _hoverAmt);

                if (label != null)
                    label.color = Color.Lerp(baseTextColor, hoverTextColor, _hoverAmt);

                if (glow != null)
                {
                    float pulse = 0.85f + 0.15f * Mathf.Sin(_pulsePhase);
                    float gAlpha = _hoverAmt * 0.42f * pulse;
                    glow.color = new Color(glowColor.r, glowColor.g, glowColor.b, gAlpha);
                }
            }
        }
    }
}