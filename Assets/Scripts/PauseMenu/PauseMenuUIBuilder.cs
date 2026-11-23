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
        [SerializeField] private Vector2 buttonSize = new Vector2(280f, 70f);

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

        [Header("Fan Layout (в референсных пикселях)")]
        [SerializeField] private float fanRadius = 700f;
        [Range(0f, 180f)]
        [SerializeField] private float fanAngle = 90f;
        [SerializeField] private Vector2 fanCenterOffset = new Vector2(0f, -250f);

        [Header("Fan Animation")]
        [SerializeField] private float itemRevealDuration = 0.35f;
        [SerializeField] private float delayBetweenItems = 0.08f;
        [SerializeField] private AnimationCurve revealCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("SubMenu Slide Animation")]
        [SerializeField] private float subMenuSlideDuration = 0.45f;
        [SerializeField] private float fanExitOffsetX = -1600f;
        [SerializeField] private float subMenuOffscreenOffsetX = 1600f;
        [SerializeField] private Vector2 subMenuPanelSize = new Vector2(620f, 680f);
        [SerializeField] private AnimationCurve subMenuSlideCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Style")]
        [SerializeField] private Font font;
        [SerializeField] private int fontSize = 26;
        [SerializeField] private Color panelColor = new Color(0.06f, 0.07f, 0.09f, 0.92f);
        [SerializeField] private Color subPanelColor = new Color(0.07f, 0.08f, 0.11f, 0.95f);
        [SerializeField] private Color accentColor = new Color(0.18f, 0.52f, 0.95f, 1f);
        [SerializeField] private Color dangerColor = new Color(0.78f, 0.22f, 0.22f, 1f);
        [SerializeField] private Color textColor = Color.white;

        [Header("Canvas")]
        [SerializeField] private Vector2 referenceResolution = new Vector2(1920f, 1080f);
        [SerializeField] private int canvasSortingOrder = 100;

        [Header("Fan Direction")]
        [Tooltip("0 — вверх, 90 — вправо, -90 — влево, 180 — вниз. Промежуточные — по вкусу.")]
        [SerializeField] private float fanBaseAngle = -90f;

        [Header("Fall Down Exit")]
        [SerializeField] private float fallDuration = 0.6f;
        [Tooltip("На сколько пикселей вниз падают пункты. Должно хватать, чтобы уйти за нижний край экрана.")]
        [SerializeField] private float fallDistance = 1500f;
        [SerializeField] private float fallTilt = 18f;
        [SerializeField] private float fallStagger = 0.04f;
        [SerializeField] private AnimationCurve fallCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField] private bool fadeWhileFalling = true;

        private Canvas _canvas;
        private RectTransform _fanRoot;
        private CanvasGroup _fanCanvasGroup;
        private RectTransform _settingsPanel;
        private CanvasGroup _settingsCanvasGroup;
        private GameObject _confirmDialog;

        private readonly List<RectTransform> _items = new List<RectTransform>();
        private readonly List<Vector2> _fanTargetPositions = new List<Vector2>();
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

        public int ItemCount => _items.Count;
        public bool IsSubMenuOpen { get; private set; }
        public bool IsConfirmDialogOpen => _confirmDialog != null && _confirmDialog.activeSelf;
        public float SubMenuSlideDuration => Mathf.Max(0.01f, subMenuSlideDuration);

        private void Awake()
        {
            LoadSavedSettings();
            EnsureEventSystem();
            BuildUI();
            SyncSettingsUI();
            ApplyAllSettings();
            HideAll();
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
            int total = itemLabels.Length;
            for (int i = 0; i < total; i++)
            {
                _items.Add(CreateItem(i));
                _fanTargetPositions.Add(ComputeFanTargetPosition(i, total));
            }

            // Уровень 2: Подменю «Настройки»
            BuildSettingsSubMenu(canvasGO.transform);

            // Модальное окно подтверждения «В главное меню»
            BuildConfirmDialog(canvasGO.transform);
        }

        private Vector2 ComputeFanTargetPosition(int index, int total)
        {
            float t01 = total <= 1 ? 0.5f : (float)index / (total - 1);
            float spread = Mathf.Lerp(-fanAngle * 0.5f, fanAngle * 0.5f, t01);
            float angle = fanBaseAngle + spread;
            float rad = angle * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * fanRadius;
        }

        private RectTransform CreateItem(int index)
        {
            var go = new GameObject($"PauseItem_{index}",
                typeof(RectTransform), typeof(Image), typeof(Button), typeof(CanvasGroup));
            go.transform.SetParent(_fanRoot, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = buttonSize;

            var img = go.GetComponent<Image>();
            img.color = panelColor;
            img.raycastTarget = true;

            var textGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
            textGO.transform.SetParent(go.transform, false);
            var trt = (RectTransform)textGO.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            var txt = textGO.GetComponent<Text>();
            txt.font = ResolveFont();
            txt.text = itemLabels[index];
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = textColor;
            txt.fontSize = fontSize;
            txt.raycastTarget = false;

            var btn = go.GetComponent<Button>();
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
            bg.color = subPanelColor;

            var vlg = panelGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(36, 36, 28, 28);
            vlg.spacing = 14f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            CreateSectionTitle(_settingsPanel, "НАСТРОЙКИ");

            // Звук: Музыка, Эффекты (SFX), Вибрация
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

            // Управление: Чувствительность, Раскладка/Инверсия
            _sensitivitySlider = CreateSliderRow(_settingsPanel, "Чувствительность", 0.2f, 2.5f, v =>
            {
                InputSensitivity = v;
                PlayerPrefs.SetFloat(PrefSensitivity, v);
                UpdateSensitivityLabel(v);
                OnSensitivityChanged?.Invoke(v);
            }, out _sensitivityValueText);

            var schemeRow = CreateRowContainer(_settingsPanel, 52f);
            _controlSchemeButton = CreateStyledButton(schemeRow, "Раскладка", panelColor, () =>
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

            // Графика: Низкое / Среднее / Высокое
            var qualTitleRow = CreateRowContainer(_settingsPanel, 30f);
            var qTitle = CreateLabel(qualTitleRow, "Графика", TextAnchor.MiddleLeft, Mathf.Max(18, fontSize - 4));
            qTitle.GetComponent<RectTransform>().anchorMin = Vector2.zero;
            qTitle.GetComponent<RectTransform>().anchorMax = Vector2.one;

            var qualRow = CreateRowContainer(_settingsPanel, 50f);
            var hlg = qualRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            string[] qualLabels = { "Низкое", "Среднее", "Высокое" };
            for (int q = 0; q < 3; q++)
            {
                int capturedQ = q;
                _qualityButtons[q] = CreateStyledButton(qualRow, qualLabels[q], panelColor, () =>
                {
                    _qualityIdx = capturedQ;
                    PlayerPrefs.SetInt(PrefQualityLevel, capturedQ);
                    ApplyQuality(capturedQ);
                    UpdateQualityButtonsVisual();
                });
            }

            // Назад
            var backRow = CreateRowContainer(_settingsPanel, 58f);
            CreateStyledButton(backRow, "Назад", accentColor, () =>
            {
                if (PauseMenuController.Instance != null)
                    PauseMenuController.Instance.NavigateBackFromSubMenu();
            });

            panelGO.SetActive(false);
        }

        private void BuildConfirmDialog(Transform parent)
        {
            _confirmDialog = new GameObject("ConfirmMainMenuDialog",
                typeof(RectTransform), typeof(Image));
            _confirmDialog.transform.SetParent(parent, false);

            var rt = _confirmDialog.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(520f, 250f);

            var img = _confirmDialog.GetComponent<Image>();
            img.color = new Color(0.04f, 0.05f, 0.07f, 0.98f);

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

            var yesBtn = CreateStyledButton(_confirmDialog.transform, "Да", dangerColor, ConfirmExitToMainMenu);
            var yesRT = yesBtn.GetComponent<RectTransform>();
            yesRT.anchorMin = new Vector2(0.12f, 0.12f);
            yesRT.anchorMax = new Vector2(0.46f, 0.34f);
            yesRT.offsetMin = yesRT.offsetMax = Vector2.zero;

            var noBtn = CreateStyledButton(_confirmDialog.transform, "Нет", panelColor, CloseConfirmDialog);
            var noRT = noBtn.GetComponent<RectTransform>();
            noRT.anchorMin = new Vector2(0.54f, 0.12f);
            noRT.anchorMax = new Vector2(0.88f, 0.34f);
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
            var row = CreateRowContainer(parent, 44f);
            var txt = CreateLabel(row, title, TextAnchor.MiddleCenter, fontSize + 6);
            txt.fontStyle = FontStyle.Bold;
            var rt = txt.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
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
            var row = CreateRowContainer(parent, 48f);

            var lbl = CreateLabel(row, label, TextAnchor.MiddleLeft, Mathf.Max(18, fontSize - 3));
            var lblRT = lbl.GetComponent<RectTransform>();
            lblRT.anchorMin = new Vector2(0f, 0f);
            lblRT.anchorMax = new Vector2(0.42f, 1f);
            lblRT.offsetMin = lblRT.offsetMax = Vector2.zero;

            var sliderGO = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            sliderGO.transform.SetParent(row, false);
            var sRT = sliderGO.GetComponent<RectTransform>();
            sRT.anchorMin = new Vector2(0.44f, 0.2f);
            sRT.anchorMax = new Vector2(0.82f, 0.8f);
            sRT.offsetMin = sRT.offsetMax = Vector2.zero;

            var bgGO = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGO.transform.SetParent(sliderGO.transform, false);
            var bgRT = bgGO.GetComponent<RectTransform>();
            bgRT.anchorMin = new Vector2(0f, 0.25f);
            bgRT.anchorMax = new Vector2(1f, 0.75f);
            bgRT.offsetMin = bgRT.offsetMax = Vector2.zero;
            bgGO.GetComponent<Image>().color = new Color(0.2f, 0.22f, 0.26f, 1f);

            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderGO.transform, false);
            var faRT = fillArea.GetComponent<RectTransform>();
            faRT.anchorMin = new Vector2(0f, 0.25f);
            faRT.anchorMax = new Vector2(1f, 0.75f);
            faRT.offsetMin = faRT.offsetMax = Vector2.zero;

            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            var fRT = fill.GetComponent<RectTransform>();
            fRT.anchorMin = Vector2.zero;
            fRT.anchorMax = new Vector2(0f, 1f);
            fRT.sizeDelta = Vector2.zero;
            fill.GetComponent<Image>().color = accentColor;

            var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderGO.transform, false);
            var haRT = handleArea.GetComponent<RectTransform>();
            haRT.anchorMin = new Vector2(0f, 0.1f);
            haRT.anchorMax = new Vector2(1f, 0.9f);
            haRT.offsetMin = haRT.offsetMax = Vector2.zero;

            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(handleArea.transform, false);
            var hRT = handle.GetComponent<RectTransform>();
            hRT.sizeDelta = new Vector2(24f, 0f);
            handle.GetComponent<Image>().color = Color.white;

            var valTxt = CreateLabel(row, "0%", TextAnchor.MiddleRight, Mathf.Max(18, fontSize - 3));
            var vRT = valTxt.GetComponent<RectTransform>();
            vRT.anchorMin = new Vector2(0.84f, 0f);
            vRT.anchorMax = new Vector2(1f, 1f);
            vRT.offsetMin = vRT.offsetMax = Vector2.zero;
            valueLabel = valTxt;

            var slider = sliderGO.GetComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.fillRect = fRT;
            slider.handleRect = hRT;
            slider.targetGraphic = handle.GetComponent<Image>();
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
            var row = CreateRowContainer(parent, 48f);

            var lbl = CreateLabel(row, label, TextAnchor.MiddleLeft, Mathf.Max(18, fontSize - 3));
            var lblRT = lbl.GetComponent<RectTransform>();
            lblRT.anchorMin = new Vector2(0f, 0f);
            lblRT.anchorMax = new Vector2(0.75f, 1f);
            lblRT.offsetMin = lblRT.offsetMax = Vector2.zero;

            var toggleGO = new GameObject("Toggle", typeof(RectTransform), typeof(Toggle));
            toggleGO.transform.SetParent(row, false);
            var tRT = toggleGO.GetComponent<RectTransform>();
            tRT.anchorMin = new Vector2(0.78f, 0.12f);
            tRT.anchorMax = new Vector2(0.98f, 0.88f);
            tRT.offsetMin = tRT.offsetMax = Vector2.zero;

            var boxGO = new GameObject("Background", typeof(RectTransform), typeof(Image));
            boxGO.transform.SetParent(toggleGO.transform, false);
            var bRT = boxGO.GetComponent<RectTransform>();
            bRT.anchorMin = Vector2.zero;
            bRT.anchorMax = Vector2.one;
            bRT.offsetMin = bRT.offsetMax = Vector2.zero;
            boxGO.GetComponent<Image>().color = new Color(0.22f, 0.25f, 0.3f, 1f);

            var checkGO = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
            checkGO.transform.SetParent(boxGO.transform, false);
            var cRT = checkGO.GetComponent<RectTransform>();
            cRT.anchorMin = new Vector2(0.2f, 0.2f);
            cRT.anchorMax = new Vector2(0.8f, 0.8f);
            cRT.offsetMin = cRT.offsetMax = Vector2.zero;
            checkGO.GetComponent<Image>().color = accentColor;

            var toggle = toggleGO.GetComponent<Toggle>();
            toggle.graphic = checkGO.GetComponent<Image>();
            toggle.targetGraphic = boxGO.GetComponent<Image>();
            toggle.onValueChanged.AddListener(onChanged);

            return toggle;
        }

        private Button CreateStyledButton(Transform parent, string label, Color bgColor, UnityAction onClick)
        {
            var go = new GameObject("Button_" + label,
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var img = go.GetComponent<Image>();
            img.color = bgColor;

            var txt = CreateLabel(go.transform, label, TextAnchor.MiddleCenter, Mathf.Max(18, fontSize - 2));
            var tRT = txt.GetComponent<RectTransform>();
            tRT.anchorMin = Vector2.zero;
            tRT.anchorMax = Vector2.one;
            tRT.offsetMin = tRT.offsetMax = Vector2.zero;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(onClick);
            return btn;
        }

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
                var img = _qualityButtons[i].GetComponent<Image>();
                img.color = (i == _qualityIdx) ? accentColor : panelColor;
            }
        }

        private void ApplyMusicVolume(float normalized01)
        {
            if (audioMixer != null && !string.IsNullOrEmpty(musicVolumeParam))
            {
                float db = normalized01 <= 0.0001f ? -80f : Mathf.Log10(normalized01) * 20f;
                audioMixer.SetFloat(musicVolumeParam, db);
            }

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

        public void OpenConfirmDialog()
        {
            if (_confirmDialog != null)
                _confirmDialog.SetActive(true);
        }

        public void CloseConfirmDialog()
        {
            if (_confirmDialog != null)
                _confirmDialog.SetActive(false);
        }

        public void RestartCurrentRun()
        {
            Time.timeScale = 1f;
            var active = SceneManager.GetActiveScene();
            SceneManager.LoadScene(active.buildIndex);
        }

        public void ConfirmExitToMainMenu()
        {
            CloseConfirmDialog();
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
            IsSubMenuOpen = false;
            CloseConfirmDialog();

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;

            foreach (var it in _items)
            {
                it.localScale = Vector3.zero;
                it.anchoredPosition = Vector2.zero;
                it.localRotation = Quaternion.identity;
                var cg = it.GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 1f;
            }

            if (_settingsPanel != null)
            {
                _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;
                _settingsPanel.gameObject.SetActive(false);
            }

            SetInteractable(true);
        }

        /// <summary>Останавливает все внутренние анимации (AnimateItem), запущенные на этом билдере.</summary>
        public void CancelRunningAnimations()
        {
            StopAllCoroutines();
        }

        public IEnumerator RevealFan()
        {
            IsSubMenuOpen = false;
            CloseConfirmDialog();

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;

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
                StartCoroutine(AnimateItem(i, n));
                if (i < n - 1)
                    yield return new WaitForSecondsRealtime(delayBetweenItems);
            }

            yield return new WaitForSecondsRealtime(itemRevealDuration);
        }

        /// <summary>Плавно сдвигает веер влево за экран, а подменю настроек выдвигает справа на центр.</summary>
        public IEnumerator SlideToSubMenu()
        {
            CloseConfirmDialog();
            SetInteractable(false);

            if (_settingsPanel != null)
            {
                _settingsPanel.gameObject.SetActive(true);
                _settingsPanel.anchoredPosition = _settingsCenterPos + Vector2.right * subMenuOffscreenOffsetX;
            }

            Vector2 fanStart = _fanRoot != null ? _fanRoot.anchoredPosition : _fanBaseAnchoredPos;
            Vector2 fanEnd = _fanBaseAnchoredPos + Vector2.left * Mathf.Abs(fanExitOffsetX);
            Vector2 subStart = _settingsPanel != null
                ? _settingsPanel.anchoredPosition
                : _settingsCenterPos + Vector2.right * Mathf.Abs(subMenuOffscreenOffsetX);
            Vector2 subEnd = _settingsCenterPos;

            AnimationCurve curve = (subMenuSlideCurve == null || subMenuSlideCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : subMenuSlideCurve;

            float dur = Mathf.Max(0.0001f, subMenuSlideDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);

                if (_fanRoot != null)
                    _fanRoot.anchoredPosition = Vector2.LerpUnclamped(fanStart, fanEnd, e);

                if (_settingsPanel != null)
                    _settingsPanel.anchoredPosition = Vector2.LerpUnclamped(subStart, subEnd, e);

                yield return null;
            }

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = fanEnd;

            if (_settingsPanel != null)
                _settingsPanel.anchoredPosition = subEnd;

            IsSubMenuOpen = true;
            SetInteractable(true);
        }

        /// <summary>Плавно сдвигает подменю вправо за экран и возвращает веер слева на исходные позиции.</summary>
        public IEnumerator SlideBackFromSubMenu()
        {
            CloseConfirmDialog();
            SetInteractable(false);

            for (int i = 0; i < _items.Count; i++)
            {
                if (i < _fanTargetPositions.Count)
                    _items[i].anchoredPosition = _fanTargetPositions[i];
                _items[i].localScale = Vector3.one;
                _items[i].localRotation = Quaternion.identity;
                var cg = _items[i].GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 1f;
            }

            Vector2 subStart = _settingsPanel != null ? _settingsPanel.anchoredPosition : _settingsCenterPos;
            Vector2 subEnd = _settingsCenterPos + Vector2.right * Mathf.Abs(subMenuOffscreenOffsetX);

            Vector2 fanStart = _fanRoot != null
                ? _fanRoot.anchoredPosition
                : _fanBaseAnchoredPos + Vector2.left * Mathf.Abs(fanExitOffsetX);
            Vector2 fanEnd = _fanBaseAnchoredPos;

            AnimationCurve curve = (subMenuSlideCurve == null || subMenuSlideCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : subMenuSlideCurve;

            float dur = Mathf.Max(0.0001f, subMenuSlideDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);

                if (_settingsPanel != null)
                    _settingsPanel.anchoredPosition = Vector2.LerpUnclamped(subStart, subEnd, e);

                if (_fanRoot != null)
                    _fanRoot.anchoredPosition = Vector2.LerpUnclamped(fanStart, fanEnd, e);

                yield return null;
            }

            if (_settingsPanel != null)
            {
                _settingsPanel.anchoredPosition = subEnd;
                _settingsPanel.gameObject.SetActive(false);
            }

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = fanEnd;

            IsSubMenuOpen = false;
            SetInteractable(true);
        }

        /// <summary>Плавно роняет все пункты вниз и завершается, когда все уже вне кадра.</summary>
        public IEnumerator FallDownAll()
        {
            CloseConfirmDialog();
            SetInteractable(false);

            if (_settingsPanel != null && _settingsPanel.gameObject.activeSelf)
                _settingsPanel.gameObject.SetActive(false);

            if (_fanRoot != null)
                _fanRoot.anchoredPosition = _fanBaseAnchoredPos;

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

            Vector2 target = index < _fanTargetPositions.Count
                ? _fanTargetPositions[index]
                : ComputeFanTargetPosition(index, total);

            float t01 = total <= 1 ? 0.5f : (float)index / (total - 1);
            float spread = Mathf.Lerp(-fanAngle * 0.5f, fanAngle * 0.5f, t01);
            float angle = fanBaseAngle + spread;
            Quaternion startRot = Quaternion.Euler(0f, 0f, -angle);
            Quaternion endRot = Quaternion.identity;

            AnimationCurve curve = (revealCurve == null || revealCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : revealCurve;

            float dur = Mathf.Max(0.0001f, itemRevealDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);

                rt.anchoredPosition = Vector2.LerpUnclamped(Vector2.zero, target, e);
                rt.localScale = Vector3.one * e;
                rt.localRotation = Quaternion.Slerp(startRot, endRot, e);
                yield return null;
            }

            rt.anchoredPosition = target;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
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

            AnimationCurve curve = (fallCurve == null || fallCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : fallCurve;

            float dur = Mathf.Max(0.0001f, fallDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);

                rt.anchoredPosition = Vector2.LerpUnclamped(startPos, endPos, e);
                rt.localRotation = Quaternion.Slerp(startRot, endRot, e);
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
    }
}