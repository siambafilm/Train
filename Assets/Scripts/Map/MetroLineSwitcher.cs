using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

[DisallowMultipleComponent]
[DefaultExecutionOrder(200)] // Start выполнится ПОСЛЕ MetroMapBuilder.Start()
[AddComponentMenu("Metro/Metro Line Switcher")]
public class MetroLineSwitcher : MonoBehaviour
{
    public enum TrainDirection { Forward, Reverse }

    [Serializable]
    public struct LineTrainPrefab
    {
        [Tooltip("ID линии (часть имени после 'Line_', например: Red, Blue, Line1).")]
        public string lineId;
        [Tooltip("Префаб головного поезда для этой линии/цвета.")]
        public GameObject trainPrefab;
        [Tooltip("Префаб вагона, соответствующий этому типу/цвету головного поезда.")]
        public GameObject wagonPrefab;
        [Tooltip("Сколько одинаковых вагонов создать и прицепить к этому головному поезду.")]
        [Min(0)]
        public int wagonCount;
    }

    [Header("References")]
    [SerializeField] private MetroMapBuilder mapBuilder;
    [Tooltip("Персональные префабы поездов для конкретных линий (например, 4 разных материала).")]
    [SerializeField] private List<LineTrainPrefab> lineTrainPrefabs = new List<LineTrainPrefab>();
    [Tooltip("Запасной префаб поезда, если для линии не задан свой в списке выше.")]
    [SerializeField] private GameObject fallbackTrainPrefab;

    [Header("Startup")]
    [Tooltip("Если у MetroMapBuilder ещё нет построенных линий — вызвать Build() в Start.")]
    [SerializeField] private bool buildMapIfMissing = true;
    [Tooltip("С какой линии стартовать в Play Mode. Пусто — первая в списке. " +
             "Перебивается назначенной линией из MetroSession/PlayerPrefs, если она есть.")]
    [SerializeField] private string startLineId = "";

    [Header("Train")]
    [Tooltip("Направление спавна:\n" +
             "Forward — по цепочке 'Markers' (прямой ход);\n" +
             "Reverse — по цепочке 'MarkersReverse' (обратный ход).")]
    [SerializeField] private TrainDirection trainDirection = TrainDirection.Forward;

    [Tooltip("Индекс маркера (0-based) в выбранной цепочке. 1 = ВТОРОЙ маркер от начала выбранного направления.")]
    [Min(0)]
    [SerializeField] private int trainStartMarkerIndex = 1;

    [Tooltip("Спавнить поезд при каждом переключении линии.")]
    [SerializeField] private bool spawnTrainOnSwitch = true;
    [Tooltip("Уничтожать предыдущий поезд перед спавном нового.")]
    [SerializeField] private bool destroyPreviousTrain = true;
    [Tooltip("Родитель для поездов. Если пусто — создаётся автоматически 'MetroTrains'.")]
    [SerializeField] private Transform trainRoot;

    [Header("Wagons")]
    [Tooltip("Расстояние между центрами TrainCar, если у сцепки не назначены обе точки (метры).")]
    [Min(0.1f)]
    [SerializeField] private float fallbackWagonSpacing = 12f;

    [Header("Debug")]
    [SerializeField] private bool logVerbose = true;

    // ---------------- Public state ----------------

    public string CurrentLineId { get; private set; }
    public GameObject CurrentTrain { get; private set; }
    public TrainTrackMarker CurrentTrainMarker { get; private set; }
    public IReadOnlyList<string> LineIds => _lineIds;
    public MetroMapBuilder MapBuilder => mapBuilder;
    public TrainDirection Direction => trainDirection;

    // ---------------- Events ----------------

    public event Action<string> OnLineSwitched;
    public event Action<GameObject, TrainTrackMarker> OnTrainSpawned;
    public event Action OnMapRebuilt;
    public event Action<TrainDirection> OnDirectionChanged;

    // ---------------- Internal ----------------

    private readonly List<string> _lineIds = new List<string>();
    private const string LinePrefix          = "Line_";
    private const string FwdMarkersRoot      = "Markers";
    private const string RevMarkersRoot      = "MarkersReverse";
    private const string TrainRootName       = "MetroTrains";
    private const string SessionLinePrefsKey = "Metro.SelectedLineId";
    private const string SessionNamePrefsKey = "Metro.SelectedLineName";
    private const string SessionColorPrefsKey = "Metro.SelectedLineColor";
    private const string SessionColorHexPrefsKey = "Metro.SelectedLineColorHex";
    private const string PromptQuestionText = "Желаете ли вы сменить ветку или остаться на этой?";

    [Header("Terminal Dialog")]
    [Tooltip("Показывать клавиатурный диалог смены ветки в конечном депо линии.")]
    [SerializeField] private bool enableTerminalDialog = true;
    [Tooltip("Задержка (неигровые секунды) после прибытия в конечное депо перед показом диалога.")]
    [SerializeField, Min(0f)] private float terminalPromptDelay = 0.55f;

    public bool IsTerminalDialogOpen => _promptOpen || _modalOpen;
    public bool IsLineModalOpen => _modalOpen;

    // ---------------- Terminal flow state ----------------

    private TrainMovement _handledTerminalMovement;
    private TrainMovement _terminalPendingMovement;
    private float _terminalPendingTimer;
    private bool _promptOpen;
    private bool _modalOpen;
    private bool _terminalSuppressionActive;
    private float _savedTimeScale = 1f;
    private CursorLockMode _savedCursorLockMode;
    private bool _savedCursorVisible;
    private bool _hudStateSaved;
    private bool _savedHudDotVisible;
    private bool _savedHudMenuVisible;
    private bool _savedHudHotkeyActive;

    private readonly List<Behaviour> _disabledBehaviours = new List<Behaviour>();
    private readonly List<GameObject> _disabledCanvases = new List<GameObject>();
    private readonly List<RadioSuspendState> _suspendedRadios = new List<RadioSuspendState>();

    private GameObject _modalCameraObject;
    private RenderTexture _snapshotRT;
    private bool _modalSelectionInProgress;

    // ---------------- Terminal / modal UI ----------------

    private GameObject _terminalCanvasGO;
    private Canvas _terminalCanvas;

    private GameObject _promptRootGO;
    private RectTransform _promptPanelRT;
    private CanvasGroup _promptCanvasGroup;
    private Image _promptBorderImage;
    private Image _promptGlowImage;
    private Text _promptKickerText;
    private float _promptAnim = 1f;

    private GameObject _modalRootGO;
    private RectTransform _modalPanelRT;
    private CanvasGroup _modalCanvasGroup;
    private CanvasGroup _modalBackdropGroup;
    private RawImage _snapshotRawImage;
    private Text _modalSubtitleText;
    private Text _modalSideInfoText;
    private RectTransform _mapRoot;
    private RectTransform _linesRoot;
    private RectTransform _stationsRoot;
    private bool _mapBuilt;
    private bool _mapLayoutValid;
    private bool _mapDataLoadAttempted;
    private MetroMapData _mapData;
    private Vector2 _mapCenter;
    private float _mapScale = 1f;
    private float _modalAnim = 1f;
    private string _hoveredModalLineId;
    private string _sidebarHoveredLineId;

    private readonly List<MapLineVisual> _mapLines = new List<MapLineVisual>();
    private readonly List<MapStationVis> _mapStations = new List<MapStationVis>();
    private readonly Dictionary<string, TerminalLineButton> _lineButtons =
        new Dictionary<string, TerminalLineButton>(StringComparer.OrdinalIgnoreCase);

    private Sprite _spButton;
    private Sprite _spButtonBorder;
    private Sprite _spPanel;
    private Sprite _spPanelBorder;
    private Sprite _spCircle;
    private Sprite _spRing;
    private Sprite _spWhite;
    private Sprite _spGlow;
    private Sprite _spRadialBg;
    private Sprite _spVignette;
    private Sprite _spBlob;
    private Texture2D _texGrid;

    private void Awake()
    {
        if (mapBuilder == null) mapBuilder = GetComponent<MetroMapBuilder>();
    }

    private void Start()
    {
        if (mapBuilder == null)
        {
            Debug.LogError("[MetroLineSwitcher] MetroMapBuilder не задан и не найден на этом объекте.", this);
            return;
        }

        if (mapBuilder.transform.childCount == 0)
        {
            if (buildMapIfMissing) mapBuilder.Build();
            else
            {
                Debug.LogWarning("[MetroLineSwitcher] Карта не построена, а buildMapIfMissing = false.", this);
                return;
            }
        }

        RefreshLineList();
        if (_lineIds.Count == 0)
        {
            Debug.LogWarning("[MetroLineSwitcher] В сцене нет ни одной линии (Line_*).", this);
            return;
        }

        ClearAllTrains();

        // Приоритет: назначенная линия (MetroSession/PlayerPrefs) → startLineId → первая в списке.
        string target = GetAssignedLineId();
        if (string.IsNullOrEmpty(target) || !_lineIds.Contains(target))
        {
            target = (!string.IsNullOrEmpty(startLineId) && _lineIds.Contains(startLineId))
                ? startLineId
                : _lineIds[0];
        }

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] Загружена назначенная линия: '{target}'", this);

        SwitchToLine(target);
    }

    private void Update()
    {
        UpdateSuspendedRadioFade(Time.unscaledDeltaTime);

        if (_modalOpen)
        {
            UpdateModalVisual(Time.unscaledDeltaTime);
            HandleModalInput();
            return;
        }

        if (_promptOpen)
        {
            UpdatePromptVisual(Time.unscaledDeltaTime);
            HandlePromptInput();
            return;
        }

        if (_terminalSuppressionActive) return;

        DetectTerminalArrival();
    }

    private void OnDestroy()
    {
        if (_terminalSuppressionActive)
            EndTerminalSuppression();

        CleanupTerminalUI();
    }

    // ---------------- Terminal flow ----------------

    private void DetectTerminalArrival()
    {
        if (!enableTerminalDialog)
        {
            _terminalPendingMovement = null;
            _terminalPendingTimer = 0f;
            return;
        }

        // Не перекрываем паузу или полноэкранную карту: дождёмся их закрытия.
        PauseMenu.PauseMenuController pause = PauseMenu.PauseMenuController.Instance;
        if (pause != null && (pause.IsPaused || pause.IsBusy)) return;

        MetroNavigator navigator = MetroNavigator.Instance;
        if (navigator != null && navigator.IsFullMapOpen) return;

        TrainMovement movement = CurrentTrain != null ? CurrentTrain.GetComponent<TrainMovement>() : null;
        if (movement == null)
        {
            _terminalPendingMovement = null;
            _terminalPendingTimer = 0f;
            return;
        }

        if (!movement.ReachedForwardTerminal)
        {
            if (_terminalPendingMovement == movement)
            {
                _terminalPendingMovement = null;
                _terminalPendingTimer = 0f;
            }
            return;
        }

        if (movement == _handledTerminalMovement) return;

        if (_terminalPendingMovement != movement)
        {
            _terminalPendingMovement = movement;
            _terminalPendingTimer = 0f;
        }

        _terminalPendingTimer += Time.unscaledDeltaTime;
        if (_terminalPendingTimer >= Mathf.Max(0f, terminalPromptDelay))
            ShowTerminalPrompt(movement);
    }

    private void ShowTerminalPrompt(TrainMovement movement)
    {
        _handledTerminalMovement = movement;
        _terminalPendingMovement = null;
        _terminalPendingTimer = 0f;

        EnsureTerminalUI();
        BeginTerminalSuppression();

        _modalOpen = false;
        _modalSelectionInProgress = false;
        _promptOpen = true;

        if (_modalRootGO != null) _modalRootGO.SetActive(false);
        HideModalSnapshot(false);

        RefreshPromptLineVisual(CurrentLineId);

        if (_promptRootGO != null)
        {
            _promptRootGO.SetActive(true);
            _promptAnim = 0f;
            if (_promptCanvasGroup != null) _promptCanvasGroup.alpha = 0f;
            if (_promptPanelRT != null) _promptPanelRT.localScale = new Vector3(0.965f, 0.965f, 1f);
        }

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] Прибытие в конечное депо линии '{CurrentLineId}' — показан диалог смены ветки.", this);
    }

    private void HandlePromptInput()
    {
        if (Input.GetKeyDown(KeyCode.Alpha9) || Input.GetKeyDown(KeyCode.Keypad9))
        {
            OpenLineModal();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0))
            StayOnCurrentLine();
    }

    private void StayOnCurrentLine()
    {
        if (!_promptOpen) return;

        _promptOpen = false;
        if (_promptRootGO != null) _promptRootGO.SetActive(false);

        _handledTerminalMovement = null;
        _terminalPendingMovement = null;
        _terminalPendingTimer = 0f;

        TrainDirection nextDirection = trainDirection == TrainDirection.Forward
            ? TrainDirection.Reverse
            : TrainDirection.Forward;

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] Игрок остался на линии '{CurrentLineId}' — переспавн в направлении {nextDirection}.", this);

        GameObject oldTrain = CurrentTrain;
        Camera oldCamera = ResolveGameplayCamera();
        GameObject oldCameraObject = oldCamera != null ? oldCamera.gameObject : null;
        if (oldCameraObject != null && oldCameraObject.activeSelf)
            oldCameraObject.SetActive(false);

        SetDirection(nextDirection, true);

        bool spawnedNewTrain = CurrentTrain != null && CurrentTrain != oldTrain;
        if (!spawnedNewTrain && oldCameraObject != null)
            oldCameraObject.SetActive(true);

        EndTerminalSuppression();
    }

    private void OpenLineModal()
    {
        if (!_promptOpen || _modalOpen) return;

        EnsureTerminalUI();

        _promptOpen = false;
        if (_promptRootGO != null) _promptRootGO.SetActive(false);

        _modalOpen = true;
        _modalSelectionInProgress = false;
        _hoveredModalLineId = null;
        _sidebarHoveredLineId = null;

        RefreshLineButtons();
        OnModalHoverChanged();

        if (_modalRootGO != null)
        {
            _modalRootGO.SetActive(true);
            _modalAnim = 0f;
            if (_modalCanvasGroup != null) _modalCanvasGroup.alpha = 0f;
            if (_modalPanelRT != null) _modalPanelRT.localScale = new Vector3(0.965f, 0.965f, 1f);
        }

        Canvas.ForceUpdateCanvases();
        LayoutModalMap();
        EnsureModalSnapshot();
    }

    private void HandleModalInput()
    {
        if (_modalSelectionInProgress) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            CloseModalToPrompt();
            return;
        }

        string mapHoveredId = null;
        if (_mapRoot != null && _mapLayoutValid && _mapScale > 0.0001f)
        {
            bool inside = RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _mapRoot, Input.mousePosition, null, out Vector2 localMouse);
            if (inside && _mapRoot.rect.Contains(localMouse))
            {
                Vector2 mapMouse = new Vector2(
                    localMouse.x / _mapScale + _mapCenter.x,
                    localMouse.y / _mapScale + _mapCenter.y);
                float best = 36f / _mapScale;
                foreach (MapLineVisual lv in _mapLines)
                {
                    float d = DistanceToMapLine(lv, mapMouse);
                    if (d < best)
                    {
                        best = d;
                        mapHoveredId = lv.data.id;
                    }
                }
            }
        }

        string hoveredId = mapHoveredId ?? _sidebarHoveredLineId;
        if (!string.Equals(hoveredId ?? string.Empty, _hoveredModalLineId ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            _hoveredModalLineId = hoveredId;
            OnModalHoverChanged();
        }

        if (mapHoveredId != null && Input.GetMouseButtonDown(0))
            SelectLineFromModal(mapHoveredId);
    }

    private void CloseModalToPrompt()
    {
        if (!_modalOpen) return;

        _modalOpen = false;
        _modalSelectionInProgress = false;
        _hoveredModalLineId = null;
        _sidebarHoveredLineId = null;

        if (_modalRootGO != null) _modalRootGO.SetActive(false);
        HideModalSnapshot(true);

        _promptOpen = true;
        RefreshPromptLineVisual(CurrentLineId);

        if (_promptRootGO != null)
        {
            _promptRootGO.SetActive(true);
            _promptAnim = 1f;
            if (_promptCanvasGroup != null) _promptCanvasGroup.alpha = 1f;
            if (_promptPanelRT != null) _promptPanelRT.localScale = Vector3.one;
        }
    }

    private void SelectLineFromModal(string lineId)
    {
        if (!_modalOpen || _modalSelectionInProgress || string.IsNullOrEmpty(lineId)) return;

        if (_lineIds.Count == 0) RefreshLineList();
        string resolvedId = null;
        for (int i = 0; i < _lineIds.Count; i++)
        {
            if (string.Equals(_lineIds[i], lineId, StringComparison.OrdinalIgnoreCase))
            {
                resolvedId = _lineIds[i];
                break;
            }
        }

        if (resolvedId == null)
        {
            Debug.LogWarning($"[MetroLineSwitcher] Линия '{lineId}' отсутствует в сцене — выбор отменён.", this);
            return;
        }

        _modalSelectionInProgress = true;

        string displayName = GetLineDisplayName(resolvedId);
        string colorKey = GetLineColorKey(resolvedId);
        Color lineColor = GetLineColor(resolvedId);
        ApplySelectedLine(resolvedId, displayName, colorKey, lineColor);

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] В модальном окне выбрана линия '{resolvedId}' ({displayName}).", this);

        GameObject oldTrain = CurrentTrain;
        GameObject oldCameraObject = _modalCameraObject;
        _modalCameraObject = null;

        if (_modalRootGO != null) _modalRootGO.SetActive(false);
        if (_snapshotRawImage != null)
        {
            _snapshotRawImage.texture = null;
            _snapshotRawImage.enabled = false;
        }
        _modalOpen = false;
        _promptOpen = false;
        _modalSelectionInProgress = false;
        if (_promptRootGO != null) _promptRootGO.SetActive(false);

        _handledTerminalMovement = null;
        _terminalPendingMovement = null;
        _terminalPendingTimer = 0f;

        SwitchToLine(resolvedId);

        // Если спавн не удался и старый поезд остался — возвращаем его камеру,
        // чтобы экран не остался без рендера.
        if (oldCameraObject != null && CurrentTrain == oldTrain)
            oldCameraObject.SetActive(true);

        EndTerminalSuppression();
    }

    private void ApplySelectedLine(string lineId, string displayName, string colorKey, Color color)
    {
        string colorHex = "#" + ColorUtility.ToHtmlStringRGB(color);

        MetroSession.SelectedLineId = lineId;
        MetroSession.SelectedLineName = displayName;
        MetroSession.SelectedLineColorKey = colorKey;
        MetroSession.SelectedLineColor = color;
        MetroSession.SelectedLineColorHex = colorHex;

        PlayerPrefs.SetString(SessionLinePrefsKey, lineId);
        PlayerPrefs.SetString(SessionNamePrefsKey, displayName);
        PlayerPrefs.SetString(SessionColorPrefsKey, colorKey);
        PlayerPrefs.SetString(SessionColorHexPrefsKey, colorHex);
        PlayerPrefs.Save();
    }

    // ---------------- Runtime suppression (pause-style) ----------------

    private void BeginTerminalSuppression()
    {
        if (_terminalSuppressionActive) return;
        _terminalSuppressionActive = true;

        _savedTimeScale = Time.timeScale;
        _savedCursorLockMode = Cursor.lockState;
        _savedCursorVisible = Cursor.visible;

        Time.timeScale = 0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        SaveAndHideHud();

        _disabledBehaviours.Clear();
        _disabledCanvases.Clear();
        _suspendedRadios.Clear();
        _modalCameraObject = null;

        PauseMenu.PauseMenuController pause = PauseMenu.PauseMenuController.Instance;
        if (pause == null) pause = FindFirstObjectByType<PauseMenu.PauseMenuController>();
        DisableBehaviour(pause);

        MetroNavigator navigator = MetroNavigator.Instance;
        if (navigator == null) navigator = FindFirstObjectByType<MetroNavigator>();
        if (navigator != null)
        {
            DisableBehaviour(navigator);
            Canvas navCanvas = navigator.GetComponentInChildren<Canvas>(true);
            if (navCanvas != null) DisableCanvas(navCanvas.gameObject);
        }

        CameraManager cameraManager = CameraManager.Instance;
        if (cameraManager == null) cameraManager = FindFirstObjectByType<CameraManager>();
        DisableBehaviour(cameraManager);

        RadioController[] radios = FindObjectsByType<RadioController>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < radios.Length; i++)
        {
            RadioController radio = radios[i];
            if (radio == null) continue;

            var state = new RadioSuspendState
            {
                controller = radio,
                wasEnabled = radio.enabled,
                source = radio.RadioAudioSource != null ? radio.RadioAudioSource : radio.GetComponent<AudioSource>()
            };

            if (state.source != null)
            {
                state.savedVolume = state.source.volume;
                state.wasPlaying = state.source.isPlaying;
            }

            Canvas radioCanvas = radio.GetComponentInChildren<Canvas>(true);
            if (radioCanvas != null) DisableCanvas(radioCanvas.gameObject);

            if (radio.enabled) radio.enabled = false;
            _suspendedRadios.Add(state);
        }

        CabinController[] cabinControllers = FindObjectsByType<CabinController>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < cabinControllers.Length; i++) DisableBehaviour(cabinControllers[i]);

        CabinKeyboardController[] keyboardControllers = FindObjectsByType<CabinKeyboardController>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < keyboardControllers.Length; i++) DisableBehaviour(keyboardControllers[i]);

        ThirdPersonCamera[] thirdPersonCameras = FindObjectsByType<ThirdPersonCamera>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < thirdPersonCameras.Length; i++) DisableBehaviour(thirdPersonCameras[i]);

        NewsTicker.Hide();
    }

    private void EndTerminalSuppression()
    {
        if (!_terminalSuppressionActive) return;

        if (_modalCameraObject != null)
        {
            _modalCameraObject.SetActive(true);
            _modalCameraObject = null;
        }

        RestoreHudState();
        RestoreDisabledCanvases();
        RestoreSuspendedRadios();

        for (int i = _disabledBehaviours.Count - 1; i >= 0; i--)
        {
            Behaviour behaviour = _disabledBehaviours[i];
            if (behaviour != null) behaviour.enabled = true;
        }
        _disabledBehaviours.Clear();

        Time.timeScale = _savedTimeScale;
        Cursor.lockState = _savedCursorLockMode;
        Cursor.visible = _savedCursorVisible;

        _terminalSuppressionActive = false;
    }

    private void DisableBehaviour(Behaviour behaviour)
    {
        if (behaviour == null || !behaviour.enabled) return;
        _disabledBehaviours.Add(behaviour);
        behaviour.enabled = false;
    }

    private void DisableCanvas(GameObject canvasObject)
    {
        if (canvasObject == null || canvasObject == _terminalCanvasGO) return;
        if (!canvasObject.activeSelf) return;
        _disabledCanvases.Add(canvasObject);
        canvasObject.SetActive(false);
    }

    private void RestoreDisabledCanvases()
    {
        for (int i = _disabledCanvases.Count - 1; i >= 0; i--)
        {
            GameObject canvasObject = _disabledCanvases[i];
            if (canvasObject != null) canvasObject.SetActive(true);
        }
        _disabledCanvases.Clear();
    }

    private void UpdateSuspendedRadioFade(float unscaledDt)
    {
        for (int i = 0; i < _suspendedRadios.Count; i++)
        {
            RadioSuspendState state = _suspendedRadios[i];
            if (state == null || state.source == null || !state.wasPlaying || state.pausedByUs) continue;

            state.fadeT += unscaledDt / 0.35f;
            float k = Mathf.Clamp01(state.fadeT);
            state.source.volume = Mathf.Lerp(state.savedVolume, 0f, k);
            if (k >= 1f && state.source.isPlaying)
            {
                state.source.Pause();
                state.pausedByUs = true;
            }
        }
    }

    private void RestoreSuspendedRadios()
    {
        for (int i = 0; i < _suspendedRadios.Count; i++)
        {
            RadioSuspendState state = _suspendedRadios[i];
            if (state == null) continue;

            AudioSource source = state.source;
            if (source != null)
            {
                if (state.pausedByUs && source.clip != null)
                    source.UnPause();
                source.volume = state.savedVolume;
            }

            if (state.controller != null)
                state.controller.enabled = state.wasEnabled;
        }
        _suspendedRadios.Clear();
    }

    private void SaveAndHideHud()
    {
        TrainHUD hud = ResolveCurrentHud();
        if (hud == null) return;

        _savedHudDotVisible = hud.IsDotVisible;
        _savedHudMenuVisible = hud.IsMenuVisible;
        _savedHudHotkeyActive = hud.HotkeyEnabled;
        _hudStateSaved = true;

        hud.SetHotkeyActive(false);
        hud.HideAll();
    }

    private void RestoreHudState()
    {
        if (!_hudStateSaved) return;
        _hudStateSaved = false;

        TrainHUD hud = ResolveCurrentHud();
        if (hud == null) return;

        hud.SetDotVisible(_savedHudDotVisible);
        hud.SetMenuVisible(_savedHudMenuVisible);
        hud.SetHotkeyActive(_savedHudHotkeyActive);
    }

    private TrainHUD ResolveCurrentHud()
    {
        if (CurrentTrain != null)
        {
            TrainHUD trainHud = CurrentTrain.GetComponentInChildren<TrainHUD>(true);
            if (trainHud != null) return trainHud;
        }
        return TrainHUD.Instance;
    }

    // ---------------- Snapshot background ----------------

    private Camera ResolveGameplayCamera()
    {
        if (CameraManager.Instance != null)
        {
            GameObject activeObject = CameraManager.Instance.ActiveCameraObject;
            if (activeObject != null && activeObject.activeInHierarchy)
            {
                Camera managed = activeObject.GetComponent<Camera>();
                if (managed != null && managed.enabled) return managed;
            }
        }

        if (CurrentTrain != null)
        {
            Camera[] trainCameras = CurrentTrain.GetComponentsInChildren<Camera>(true);
            for (int i = 0; i < trainCameras.Length; i++)
            {
                Camera c = trainCameras[i];
                if (c != null && c.gameObject.activeInHierarchy && c.enabled) return c;
            }
        }

        if (Camera.main != null && Camera.main.gameObject.activeInHierarchy && Camera.main.enabled)
            return Camera.main;

        Camera[] allCameras = FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < allCameras.Length; i++)
        {
            Camera c = allCameras[i];
            if (c != null && c.enabled && c.gameObject.activeInHierarchy && c.cameraType == CameraType.Game)
                return c;
        }
        return null;
    }

    private void EnsureModalSnapshot()
    {
        if (_snapshotRawImage == null) return;

        if (_snapshotRawImage.texture != null)
        {
            _snapshotRawImage.texture = null;
            _snapshotRawImage.enabled = false;
        }

        Camera sourceCamera = ResolveGameplayCamera();
        if (sourceCamera == null || !CaptureSnapshot(sourceCamera))
        {
            _modalCameraObject = null;
            return;
        }

        _snapshotRawImage.texture = _snapshotRT;
        _snapshotRawImage.enabled = true;

        _modalCameraObject = sourceCamera.gameObject;
        _modalCameraObject.SetActive(false);
    }

    private bool CaptureSnapshot(Camera sourceCamera)
    {
        if (sourceCamera == null) return false;

        int width = Mathf.Max(1, Screen.width);
        int height = Mathf.Max(1, Screen.height);
        RenderTextureFormat format = (sourceCamera.allowHDR && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.DefaultHDR))
            ? RenderTextureFormat.DefaultHDR
            : RenderTextureFormat.ARGB32;

        if (_snapshotRT == null ||
            _snapshotRT.width != width ||
            _snapshotRT.height != height ||
            _snapshotRT.format != format)
        {
            if (_snapshotRT != null)
            {
                _snapshotRT.Release();
                Destroy(_snapshotRT);
            }

            _snapshotRT = new RenderTexture(width, height, 24, format)
            {
                name = "MetroLineModalSnapshotRT"
            };
            _snapshotRT.Create();
        }

        bool wasObjectActive = sourceCamera.gameObject.activeSelf;
        bool wasCameraEnabled = sourceCamera.enabled;
        if (!wasObjectActive) sourceCamera.gameObject.SetActive(true);
        sourceCamera.enabled = true;

        RenderTexture previousTarget = sourceCamera.targetTexture;
        sourceCamera.targetTexture = _snapshotRT;
        sourceCamera.Render();
        sourceCamera.targetTexture = previousTarget;

        sourceCamera.enabled = wasCameraEnabled;
        if (!wasObjectActive) sourceCamera.gameObject.SetActive(false);

        return true;
    }

    private void HideModalSnapshot(bool reactivateCamera)
    {
        if (_snapshotRawImage != null)
        {
            _snapshotRawImage.texture = null;
            _snapshotRawImage.enabled = false;
        }

        if (_modalCameraObject != null)
        {
            if (reactivateCamera)
                _modalCameraObject.SetActive(true);
            _modalCameraObject = null;
        }
    }

    // ---------------- Public API ----------------

    public void RefreshLineList()
    {
        _lineIds.Clear();
        if (mapBuilder == null) return;
        var root = mapBuilder.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i);
            if (!c.name.StartsWith(LinePrefix, StringComparison.Ordinal)) continue;
            _lineIds.Add(c.name.Substring(LinePrefix.Length));
        }
    }

    public List<string> GetLineIdsSnapshot() => new List<string>(_lineIds);

    public GameObject GetTrainPrefabForLine(string lineId)
    {
        if (TryGetLineTrainEntry(lineId, out LineTrainPrefab entry) && entry.trainPrefab != null)
            return entry.trainPrefab;

        return fallbackTrainPrefab;
    }

    /// <summary>Префаб вагона, соответствующий головному поезду выбранной линии/цвета.</summary>
    public GameObject GetWagonPrefabForLine(string lineId)
    {
        return TryGetLineTrainEntry(lineId, out LineTrainPrefab entry)
            ? entry.wagonPrefab
            : null;
    }

    /// <summary>Количество вагонов для головного поезда выбранной линии/цвета.</summary>
    public int GetWagonCountForLine(string lineId)
    {
        return TryGetLineTrainEntry(lineId, out LineTrainPrefab entry)
            ? Mathf.Max(0, entry.wagonCount)
            : 0;
    }

    private bool TryGetLineTrainEntry(string lineId, out LineTrainPrefab result)
    {
        if (!string.IsNullOrWhiteSpace(lineId) && lineTrainPrefabs != null)
        {
            string trimmedId = lineId.Trim();
            for (int i = 0; i < lineTrainPrefabs.Count; i++)
            {
                LineTrainPrefab entry = lineTrainPrefabs[i];
                if (string.IsNullOrWhiteSpace(entry.lineId))
                    continue;

                if (string.Equals(entry.lineId.Trim(), trimmedId, StringComparison.OrdinalIgnoreCase))
                {
                    result = entry;
                    return true;
                }
            }
        }

        result = default;
        return false;
    }

    public void SwitchToLine(string lineId)
    {
        if (string.IsNullOrEmpty(lineId))
        {
            if (_lineIds.Count == 0) RefreshLineList();
            if (_lineIds.Count == 0) { Debug.LogWarning("[MetroLineSwitcher] Нет линий."); return; }
            lineId = _lineIds[0];
        }

        if (!_lineIds.Contains(lineId))
        {
            RefreshLineList();
            if (!_lineIds.Contains(lineId))
            {
                Debug.LogError($"[MetroLineSwitcher] Линия '{lineId}' не найдена.", this);
                return;
            }
        }

        ApplyVisibility(lineId);
        CurrentLineId = lineId;

        if (spawnTrainOnSwitch)
            SpawnTrainOnLine(lineId);

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] Активна линия '{lineId}' ({trainDirection})", this);

        OnLineSwitched?.Invoke(lineId);
    }

    public void SwitchToNextLine()
    {
        if (_lineIds.Count == 0) RefreshLineList();
        if (_lineIds.Count == 0) return;
        int idx = _lineIds.IndexOf(CurrentLineId);
        int next = (idx < 0) ? 0 : (idx + 1) % _lineIds.Count;
        SwitchToLine(_lineIds[next]);
    }

    public void SwitchToPreviousLine()
    {
        if (_lineIds.Count == 0) RefreshLineList();
        if (_lineIds.Count == 0) return;
        int idx = _lineIds.IndexOf(CurrentLineId);
        int prev = (idx < 0) ? _lineIds.Count - 1 : (idx - 1 + _lineIds.Count) % _lineIds.Count;
        SwitchToLine(_lineIds[prev]);
    }

    public void RebuildMapAndRespawn()
    {
        if (mapBuilder == null) { Debug.LogError("[MetroLineSwitcher] mapBuilder не задан."); return; }
        ClearAllTrains();
        mapBuilder.Build();
        RefreshLineList();
        if (_lineIds.Count == 0) return;
        string target = _lineIds.Contains(CurrentLineId) ? CurrentLineId : _lineIds[0];
        SwitchToLine(target);
        OnMapRebuilt?.Invoke();
    }

    /// <summary>Сменить направление спавна (Forward/Reverse). Опционально — сразу переспавнить поезд.</summary>
    public void SetDirection(TrainDirection dir, bool respawn = true)
    {
        bool changed = trainDirection != dir;
        trainDirection = dir;
        if (changed) OnDirectionChanged?.Invoke(dir);

        if (respawn && !string.IsNullOrEmpty(CurrentLineId))
            SpawnTrainOnLine(CurrentLineId);
    }

    /// <summary>Переключить Forward ↔ Reverse. Опционально — переспавнить.</summary>
    public void ToggleDirection(bool respawn = true)
    {
        SetDirection(trainDirection == TrainDirection.Forward
            ? TrainDirection.Reverse
            : TrainDirection.Forward, respawn);
    }

    public GameObject SpawnTrainOnLine(string lineId)
    {
        if (string.IsNullOrEmpty(lineId)) lineId = CurrentLineId;

        if (string.IsNullOrEmpty(lineId))
        {
            Debug.LogWarning("[MetroLineSwitcher] Не указана линия для спавна поезда.", this);
            return null;
        }

        GameObject prefabToSpawn = GetTrainPrefabForLine(lineId);
        if (prefabToSpawn == null)
        {
            Debug.LogWarning($"[MetroLineSwitcher] Не задан префаб поезда для линии '{lineId}' (и не указан Fallback Train Prefab).", this);
            return null;
        }

        var lineRoot = GetLineRoot(lineId);
        if (lineRoot == null)
        {
            Debug.LogWarning($"[MetroLineSwitcher] Не найден корень 'Line_{lineId}'.", this);
            return null;
        }

        var markers = CollectMarkers(lineRoot, trainDirection);
        if (markers.Count == 0)
        {
            Debug.LogWarning($"[MetroLineSwitcher] На линии '{lineId}' нет маркеров ({trainDirection}).", this);
            return null;
        }

        if (destroyPreviousTrain)
        {
            if (CurrentTrain != null) DestroySafe(CurrentTrain);
            CurrentTrain = null;
            CurrentTrainMarker = null;
        }

        int idx = Mathf.Clamp(trainStartMarkerIndex, 0, markers.Count - 1);
        var marker = markers[idx];

        var root = GetTrainRoot();
        var go = Instantiate(prefabToSpawn, marker.transform.position, marker.transform.rotation, root);
        go.name = $"Train_{lineId}_{trainDirection}";

        // Вагоны создаются до Start() у TrainMovement нового экземпляра,
        // поэтому TrainMovement сможет собрать весь состав из дочерних TrainCar.
        SpawnWagons(go, lineId);

        CurrentTrain = go;
        CurrentTrainMarker = marker;

        if (logVerbose)
            Debug.Log($"[MetroLineSwitcher] Поезд ({prefabToSpawn.name}, {trainDirection}) на линии '{lineId}', маркер #{idx} ({marker.name})", go);

        OnTrainSpawned?.Invoke(go, marker);

        // Автоматически настраиваем вагоны/двери/места у только что созданного состава.
        TrainDoorsController.NotifyTrainSpawned(go);

        return go;
    }

    private void SpawnWagons(GameObject train, string lineId)
    {
        if (train == null)
            return;

        GameObject wagonPrefab = GetWagonPrefabForLine(lineId);
        int wagonCount = GetWagonCountForLine(lineId);

        if (wagonCount <= 0)
        {
            if (logVerbose)
                Debug.Log($"[MetroLineSwitcher] Для линии '{lineId}' задано 0 дополнительных вагонов.", train);
            return;
        }

        if (wagonPrefab == null)
        {
            Debug.LogWarning(
                $"[MetroLineSwitcher] Для линии '{lineId}' задано количество вагонов {wagonCount}, " +
                "но не назначен Wagon Prefab в соответствующей записи Line Train Prefabs.",
                this);
            return;
        }

        TrainMovement movement = train.GetComponent<TrainMovement>();
        if (movement == null)
        {
            Debug.LogWarning(
                $"[MetroLineSwitcher] На префабе поезда '{train.name}' не найден TrainMovement. Вагоны не созданы.",
                train);
            return;
        }

        // Последний TrainCar в исходном префабе — точка, к которой прицепляем первый новый вагон.
        TrainCar[] existingCars = train.GetComponentsInChildren<TrainCar>(true);
        if (existingCars.Length == 0)
        {
            Debug.LogWarning(
                $"[MetroLineSwitcher] На префабе головного поезда '{train.name}' не найден TrainCar. Вагоны не созданы.",
                train);
            return;
        }

        TrainCar previousCar = existingCars[existingCars.Length - 1];
        int spawnedCount = 0;

        for (int i = 0; i < wagonCount; i++)
        {
            GameObject wagonObject = Instantiate(
                wagonPrefab,
                previousCar.transform.position,
                previousCar.transform.rotation,
                train.transform);

            wagonObject.name = $"{wagonPrefab.name}_{i + 1}";

            TrainCar wagonCar = wagonObject.GetComponent<TrainCar>();
            if (wagonCar == null)
                wagonCar = wagonObject.GetComponentInChildren<TrainCar>(true);

            if (wagonCar == null)
            {
                Debug.LogWarning(
                    $"[MetroLineSwitcher] На префабе вагона '{wagonPrefab.name}' не найден TrainCar. " +
                    $"Создание вагона №{i + 1} отменено.",
                    wagonObject);
                DestroySafe(wagonObject);
                continue;
            }

            PositionWagonBehind(previousCar, wagonObject, wagonCar);

            // Строим последовательную цепочку сцепки: голова -> вагон 1 -> вагон 2 -> ...
            previousCar.attachedRearCar = wagonCar;
            wagonCar.ParentTrain = movement;
            movement.RegisterSpawnedCar(wagonCar);

            previousCar = wagonCar;
            spawnedCount++;
        }

        if (logVerbose)
            Debug.Log(
                $"[MetroLineSwitcher] Для линии '{lineId}' создано и добавлено в состав вагонов: {spawnedCount}/{wagonCount}.",
                train);
    }

    private void PositionWagonBehind(TrainCar previousCar, GameObject wagonObject, TrainCar wagonCar)
    {
        Transform rearPoint = previousCar.RearCouplingPoint;
        Transform frontPoint = wagonCar.FrontCouplingPoint;

        if (rearPoint != null && frontPoint != null)
        {
            // Совмещаем заднюю сцепку предыдущего вагона с передней сцепкой нового.
            wagonObject.transform.position += rearPoint.position - frontPoint.position;
        }
        else
        {
            // Если точки сцепки не заданы, используем заданное расстояние между центрами.
            float spacing = Mathf.Max(0.1f, fallbackWagonSpacing);
            Vector3 targetPosition = previousCar.transform.position -
                                     previousCar.transform.forward * spacing;
            wagonObject.transform.position += targetPosition - wagonCar.transform.position;

            Debug.LogWarning(
                $"[MetroLineSwitcher] У '{previousCar.name}' или '{wagonCar.name}' не назначены обе точки сцепки. " +
                $"Использовано расстояние {spacing:F1} м.",
                wagonObject);
        }
    }

    public void ClearAllTrains()
    {
        if (CurrentTrain != null) DestroySafe(CurrentTrain);
        CurrentTrain = null;
        CurrentTrainMarker = null;

        Transform root = trainRoot;
        if (root == null) root = transform.Find(TrainRootName);
        if (root == null) return;

        for (int i = root.childCount - 1; i >= 0; i--)
            DestroySafe(root.GetChild(i).gameObject);
    }

    public GameObject GetLineRoot(string lineId)
    {
        if (mapBuilder == null || string.IsNullOrEmpty(lineId)) return null;
        var t = mapBuilder.transform.Find(LinePrefix + lineId);
        return t != null ? t.gameObject : null;
    }

    // ---------------- Terminal UI construction ----------------

    private void EnsureTerminalVisualAssets()
    {
        if (_spButton != null) return;

        _spButton = CreateRoundedRectSprite(160, 20f, 0f);
        _spButtonBorder = CreateRoundedRectSprite(160, 20f, 2.5f);
        _spPanel = CreateRoundedRectSprite(192, 30f, 0f);
        _spPanelBorder = CreateRoundedRectSprite(192, 30f, 2f);
        _spCircle = CreateCircleSprite(128);
        _spRing = CreateRingSprite(128, 12f);
        _spWhite = CreateSolidSprite();
        _spGlow = CreateRadialGlowSprite(160);
        _spRadialBg = CreateRadialGradientSprite(512,
            new Color(0.09f, 0.12f, 0.20f, 1f),
            new Color(0.02f, 0.03f, 0.06f, 1f));
        _spVignette = CreateVignetteSprite(512);
        _spBlob = CreateRadialGradientSprite(256, Color.white, new Color(1f, 1f, 1f, 0f));
        _texGrid = CreateGridTexture(120, 1);
    }

    private void EnsureTerminalUI()
    {
        if (_terminalCanvasGO != null) return;

        EnsureTerminalVisualAssets();
        EnsureEventSystem();

        // Canvas делаем корневым, чтобы позиция/поворот/масштаб поезда и свитчера
        // не влияли на экранный UI.
        _terminalCanvasGO = new GameObject("MetroTerminalCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

        _terminalCanvas = _terminalCanvasGO.GetComponent<Canvas>();
        _terminalCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _terminalCanvas.sortingOrder = 1000;

        CanvasScaler scaler = _terminalCanvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        BuildPromptUI(_terminalCanvasGO.transform);
        BuildModalUI(_terminalCanvasGO.transform);

        if (_promptRootGO != null) _promptRootGO.SetActive(false);
        if (_modalRootGO != null) _modalRootGO.SetActive(false);
    }

    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private void BuildPromptUI(Transform canvasTransform)
    {
        _promptRootGO = new GameObject("TerminalPromptRoot", typeof(RectTransform), typeof(CanvasGroup));
        _promptRootGO.transform.SetParent(canvasTransform, false);
        RectTransform rootRT = (RectTransform)_promptRootGO.transform;
        StretchRT(rootRT);
        _promptCanvasGroup = _promptRootGO.GetComponent<CanvasGroup>();
        _promptCanvasGroup.alpha = 0f;
        _promptCanvasGroup.interactable = true;
        _promptCanvasGroup.blocksRaycasts = true;

        Image scrim = CreateImage("PromptScrim", rootRT, null, new Color(0.01f, 0.02f, 0.05f, 0.30f), true);
        StretchRT(scrim.rectTransform);

        GameObject panelGO = new GameObject("PromptPanel", typeof(RectTransform), typeof(Image));
        panelGO.transform.SetParent(rootRT, false);
        _promptPanelRT = (RectTransform)panelGO.transform;
        _promptPanelRT.anchorMin = _promptPanelRT.anchorMax = new Vector2(0.5f, 0.5f);
        _promptPanelRT.pivot = new Vector2(0.5f, 0.5f);
        _promptPanelRT.anchoredPosition = new Vector2(0f, -8f);
        _promptPanelRT.sizeDelta = new Vector2(1080f, 252f);

        Image panelImage = panelGO.GetComponent<Image>();
        panelImage.sprite = _spPanel;
        panelImage.type = Image.Type.Sliced;
        panelImage.color = new Color(0.075f, 0.095f, 0.155f, 0.94f);
        panelImage.raycastTarget = true;

        _promptGlowImage = CreateImage("PanelGlow", _promptPanelRT, _spGlow,
            new Color(0.42f, 0.72f, 1f, 0.10f), false);
        RectTransform glowRT = _promptGlowImage.rectTransform;
        glowRT.anchorMin = glowRT.anchorMax = new Vector2(0.5f, 0.5f);
        glowRT.pivot = new Vector2(0.5f, 0.5f);
        glowRT.anchoredPosition = Vector2.zero;
        glowRT.sizeDelta = new Vector2(920f, 270f);

        _promptBorderImage = CreateImage("PanelBorder", _promptPanelRT, _spPanelBorder,
            new Color(0.42f, 0.72f, 1f, 0.48f), false);
        StretchRT(_promptBorderImage.rectTransform);

        _promptKickerText = CreateText("Kicker", _promptPanelRT,
            "ТЕРМИНАЛ · КОНЕЦ ВЕТКИ", 16, FontStyle.Bold,
            new Color(0.55f, 0.80f, 1f, 0.92f), TextAnchor.MiddleCenter);
        RectTransform kickerRT = _promptKickerText.rectTransform;
        kickerRT.anchorMin = new Vector2(0f, 1f);
        kickerRT.anchorMax = new Vector2(1f, 1f);
        kickerRT.pivot = new Vector2(0.5f, 1f);
        kickerRT.anchoredPosition = new Vector2(0f, -20f);
        kickerRT.sizeDelta = new Vector2(-100f, 26f);

        Text question = CreateText("Question", _promptPanelRT,
            PromptQuestionText, 28, FontStyle.Bold,
            new Color(0.94f, 0.96f, 1f, 1f), TextAnchor.MiddleCenter);
        RectTransform questionRT = question.rectTransform;
        questionRT.anchorMin = new Vector2(0.04f, 0.39f);
        questionRT.anchorMax = new Vector2(0.96f, 0.79f);
        questionRT.offsetMin = Vector2.zero;
        questionRT.offsetMax = Vector2.zero;

        Color promptAccent = new Color(0.42f, 0.72f, 1f, 1f);
        CreatePromptHint(_promptPanelRT, "9", "Да — сменить ветку",
            new Vector2(-242f, -72f), promptAccent);
        CreatePromptHint(_promptPanelRT, "0", "Нет — остаться на этой",
            new Vector2(242f, -72f), promptAccent);
    }

    private void CreatePromptHint(RectTransform parent, string key, string label, Vector2 anchoredPos, Color accent)
    {
        GameObject container = NewUI("Hint_" + key, parent);
        RectTransform containerRT = (RectTransform)container.transform;
        containerRT.anchorMin = containerRT.anchorMax = new Vector2(0.5f, 0.5f);
        containerRT.pivot = new Vector2(0.5f, 0.5f);
        containerRT.anchoredPosition = anchoredPos;
        containerRT.sizeDelta = new Vector2(438f, 56f);

        GameObject chipGO = new GameObject("KeyChip", typeof(RectTransform), typeof(Image));
        chipGO.transform.SetParent(containerRT, false);
        RectTransform chipRT = (RectTransform)chipGO.transform;
        chipRT.anchorMin = chipRT.anchorMax = new Vector2(0f, 0.5f);
        chipRT.pivot = new Vector2(0f, 0.5f);
        chipRT.anchoredPosition = Vector2.zero;
        chipRT.sizeDelta = new Vector2(56f, 50f);

        Image chipImage = chipGO.GetComponent<Image>();
        chipImage.sprite = _spButton;
        chipImage.type = Image.Type.Sliced;
        chipImage.color = Color.Lerp(new Color(0.075f, 0.095f, 0.155f, 0.98f), accent, 0.28f);
        chipImage.raycastTarget = false;

        Image chipBorder = CreateImage("KeyChipBorder", chipRT, _spButtonBorder,
            new Color(accent.r, accent.g, accent.b, 0.78f), false);
        StretchRT(chipBorder.rectTransform);

        Text keyText = CreateText("KeyText", chipRT, key, 26, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
        StretchRT(keyText.rectTransform);

        Text labelText = CreateText("HintLabel", containerRT, label, 21, FontStyle.Bold,
            new Color(0.94f, 0.96f, 1f, 0.96f), TextAnchor.MiddleLeft);
        RectTransform labelRT = labelText.rectTransform;
        labelRT.anchorMin = new Vector2(0f, 0f);
        labelRT.anchorMax = new Vector2(1f, 1f);
        labelRT.offsetMin = new Vector2(72f, 0f);
        labelRT.offsetMax = new Vector2(0f, 0f);
        labelText.resizeTextForBestFit = true;
        labelText.resizeTextMinSize = 15;
        labelText.resizeTextMaxSize = 21;
    }

    private void BuildModalUI(Transform canvasTransform)
    {
        _modalRootGO = new GameObject("LineModalRoot", typeof(RectTransform), typeof(CanvasGroup));
        _modalRootGO.transform.SetParent(canvasTransform, false);
        RectTransform rootRT = (RectTransform)_modalRootGO.transform;
        StretchRT(rootRT);
        _modalCanvasGroup = _modalRootGO.GetComponent<CanvasGroup>();
        _modalCanvasGroup.alpha = 0f;
        _modalCanvasGroup.interactable = true;
        _modalCanvasGroup.blocksRaycasts = true;

        // 1. Снимок игрового кадра (как в PauseMenuController), под полупрозрачным фоном.
        GameObject snapshotGO = new GameObject("GameplaySnapshot", typeof(RectTransform), typeof(RawImage));
        snapshotGO.transform.SetParent(rootRT, false);
        RectTransform snapshotRT = (RectTransform)snapshotGO.transform;
        StretchRT(snapshotRT);
        _snapshotRawImage = snapshotGO.GetComponent<RawImage>();
        _snapshotRawImage.color = new Color(0.58f, 0.61f, 0.70f, 1f);
        _snapshotRawImage.raycastTarget = false;
        _snapshotRawImage.enabled = false;

        // 2. Живой фон как в MetroMapMenu / PauseMenuUIBuilder, но полупрозрачный.
        GameObject livingRoot = new GameObject("LivingBackdrop", typeof(RectTransform), typeof(CanvasGroup));
        livingRoot.transform.SetParent(rootRT, false);
        RectTransform livingRT = (RectTransform)livingRoot.transform;
        StretchRT(livingRT);
        _modalBackdropGroup = livingRoot.GetComponent<CanvasGroup>();
        _modalBackdropGroup.alpha = 0.62f;
        _modalBackdropGroup.interactable = false;
        _modalBackdropGroup.blocksRaycasts = false;
        BuildLivingBackdropContent(livingRT);

        // 3. Компактная панель выбора линии (чуть меньше всего экрана).
        GameObject panelGO = new GameObject("LineModalPanel", typeof(RectTransform), typeof(Image));
        panelGO.transform.SetParent(rootRT, false);
        _modalPanelRT = (RectTransform)panelGO.transform;
        _modalPanelRT.anchorMin = _modalPanelRT.anchorMax = new Vector2(0.5f, 0.5f);
        _modalPanelRT.pivot = new Vector2(0.5f, 0.5f);
        _modalPanelRT.anchoredPosition = Vector2.zero;
        _modalPanelRT.sizeDelta = new Vector2(1640f, 880f);

        Image panelImage = panelGO.GetComponent<Image>();
        panelImage.sprite = _spPanel;
        panelImage.type = Image.Type.Sliced;
        panelImage.color = new Color(0.07f, 0.09f, 0.15f, 0.82f);
        panelImage.raycastTarget = true;

        Image border = CreateImage("PanelBorder", _modalPanelRT, _spPanelBorder,
            new Color(0.42f, 0.72f, 1f, 0.32f), false);
        StretchRT(border.rectTransform);

        Image panelGlow = CreateImage("PanelGlow", _modalPanelRT, _spGlow,
            new Color(0.42f, 0.72f, 1f, 0.09f), false);
        RectTransform panelGlowRT = panelGlow.rectTransform;
        panelGlowRT.anchorMin = panelGlowRT.anchorMax = new Vector2(0f, 1f);
        panelGlowRT.pivot = new Vector2(0f, 1f);
        panelGlowRT.anchoredPosition = new Vector2(-20f, 20f);
        panelGlowRT.sizeDelta = new Vector2(720f, 360f);

        Text titleText = CreateText("ModalTitle", _modalPanelRT, "СМЕНА ВЕТКИ", 32, FontStyle.Bold,
            new Color(0.42f, 0.72f, 1f, 1f), TextAnchor.MiddleLeft);
        RectTransform titleRT = titleText.rectTransform;
        titleRT.anchorMin = titleRT.anchorMax = new Vector2(0f, 1f);
        titleRT.pivot = new Vector2(0f, 1f);
        titleRT.anchoredPosition = new Vector2(42f, -24f);
        titleRT.sizeDelta = new Vector2(760f, 42f);

        _modalSubtitleText = CreateText("ModalSubtitle", _modalPanelRT,
            "Выберите линию на схеме или в списке справа · Esc — вернуться", 18, FontStyle.Normal,
            new Color(0.55f, 0.62f, 0.80f, 0.92f), TextAnchor.MiddleLeft);
        RectTransform subtitleRT = _modalSubtitleText.rectTransform;
        subtitleRT.anchorMin = subtitleRT.anchorMax = new Vector2(0f, 1f);
        subtitleRT.pivot = new Vector2(0f, 1f);
        subtitleRT.anchoredPosition = new Vector2(42f, -70f);
        subtitleRT.sizeDelta = new Vector2(1200f, 26f);

        Text escHint = CreateText("EscHint", _modalPanelRT, "Esc — назад", 18, FontStyle.Bold,
            new Color(0.55f, 0.62f, 0.80f, 0.85f), TextAnchor.MiddleRight);
        RectTransform escRT = escHint.rectTransform;
        escRT.anchorMin = escRT.anchorMax = new Vector2(1f, 1f);
        escRT.pivot = new Vector2(1f, 1f);
        escRT.anchoredPosition = new Vector2(-42f, -36f);
        escRT.sizeDelta = new Vector2(320f, 30f);

        Image headerLine = CreateImage("HeaderLine", _modalPanelRT, _spButton,
            new Color(0.42f, 0.72f, 1f, 0.25f), false);
        RectTransform headerLineRT = headerLine.rectTransform;
        headerLineRT.anchorMin = new Vector2(0f, 1f);
        headerLineRT.anchorMax = new Vector2(1f, 1f);
        headerLineRT.pivot = new Vector2(0.5f, 1f);
        headerLineRT.anchoredPosition = new Vector2(0f, -108f);
        headerLineRT.sizeDelta = new Vector2(-84f, 2f);

        // ---- Левая область: схема линий ----
        GameObject mapFrameGO = new GameObject("MapFrame", typeof(RectTransform), typeof(Image));
        mapFrameGO.transform.SetParent(_modalPanelRT, false);
        RectTransform mapFrameRT = (RectTransform)mapFrameGO.transform;
        mapFrameRT.anchorMin = mapFrameRT.anchorMax = new Vector2(0f, 1f);
        mapFrameRT.pivot = new Vector2(0f, 1f);
        mapFrameRT.anchoredPosition = new Vector2(42f, -124f);
        mapFrameRT.sizeDelta = new Vector2(1100f, 714f);

        Image mapFrameImage = mapFrameGO.GetComponent<Image>();
        mapFrameImage.sprite = _spPanel;
        mapFrameImage.type = Image.Type.Sliced;
        mapFrameImage.color = new Color(0.045f, 0.06f, 0.11f, 0.74f);
        mapFrameImage.raycastTarget = false;

        GameObject mapMaskGO = NewUI("MapMask", mapFrameRT);
        RectTransform mapMaskRT = (RectTransform)mapMaskGO.transform;
        StretchRT(mapMaskRT);
        mapMaskRT.offsetMin = new Vector2(2f, 2f);
        mapMaskRT.offsetMax = new Vector2(-2f, -2f);
        mapMaskGO.AddComponent<RectMask2D>();

        GameObject mapRootGO = NewUI("MapRoot", mapMaskRT);
        _mapRoot = (RectTransform)mapRootGO.transform;
        StretchRT(_mapRoot);
        _mapRoot.offsetMin = new Vector2(12f, 12f);
        _mapRoot.offsetMax = new Vector2(-12f, -12f);

        GameObject linesRootGO = NewUI("LinesRoot", _mapRoot);
        _linesRoot = (RectTransform)linesRootGO.transform;
        StretchRT(_linesRoot);

        GameObject stationsRootGO = NewUI("StationsRoot", _mapRoot);
        _stationsRoot = (RectTransform)stationsRootGO.transform;
        StretchRT(_stationsRoot);

        Image mapFrameBorder = CreateImage("MapFrameBorder", mapFrameRT, _spPanelBorder,
            new Color(0.42f, 0.72f, 1f, 0.18f), false);
        StretchRT(mapFrameBorder.rectTransform);

        // ---- Правая область: кнопки линий ----
        GameObject sideGO = NewUI("LineList", _modalPanelRT);
        RectTransform sideRT = (RectTransform)sideGO.transform;
        sideRT.anchorMin = sideRT.anchorMax = new Vector2(1f, 1f);
        sideRT.pivot = new Vector2(1f, 1f);
        sideRT.anchoredPosition = new Vector2(-42f, -124f);
        sideRT.sizeDelta = new Vector2(430f, 714f);

        Text sideTitle = CreateText("SideTitle", sideRT, "ДОСТУПНЫЕ ЛИНИИ", 19, FontStyle.Bold,
            new Color(0.42f, 0.72f, 1f, 0.95f), TextAnchor.MiddleLeft);
        RectTransform sideTitleRT = sideTitle.rectTransform;
        sideTitleRT.anchorMin = sideTitleRT.anchorMax = new Vector2(0f, 1f);
        sideTitleRT.pivot = new Vector2(0f, 1f);
        sideTitleRT.anchoredPosition = new Vector2(0f, -2f);
        sideTitleRT.sizeDelta = new Vector2(430f, 28f);

        _modalSideInfoText = CreateText("SideInfo", sideRT,
            "Выберите линию, чтобы продолжить путь по ней.", 17, FontStyle.Normal,
            new Color(0.55f, 0.62f, 0.80f, 0.82f), TextAnchor.UpperCenter);
        RectTransform sideInfoRT = _modalSideInfoText.rectTransform;
        sideInfoRT.anchorMin = new Vector2(0f, 0f);
        sideInfoRT.anchorMax = new Vector2(1f, 0f);
        sideInfoRT.pivot = new Vector2(0.5f, 0f);
        sideInfoRT.anchoredPosition = new Vector2(0f, 8f);
        sideInfoRT.sizeDelta = new Vector2(0f, 74f);

        EnsureMapDataLoaded();
        BuildModalMap();

        if (_lineIds.Count == 0) RefreshLineList();
        _lineButtons.Clear();
        const float buttonHeight = 126f;
        const float buttonSpacing = 16f;
        const float listTop = 46f;
        for (int i = 0; i < _lineIds.Count; i++)
        {
            string lineId = _lineIds[i];
            string displayName = GetLineDisplayName(lineId);
            Color lineColor = GetLineColor(lineId);
            int stationCount = GetLineStationCount(lineId);
            Vector2 pos = new Vector2(0f, -listTop - i * (buttonHeight + buttonSpacing));
            TerminalLineButton button = CreateLineButton(sideRT, lineId, displayName, lineColor, stationCount, pos);
            _lineButtons[lineId] = button;
        }

        _modalSideInfoText.text = "Выберите линию, чтобы продолжить путь по ней.\nЛКМ по схеме или кнопке · Esc — назад";
    }

    private void BuildLivingBackdropContent(RectTransform parent)
    {
        Image baseGradient = CreateImage("BaseGradient", parent, _spRadialBg, Color.white, false);
        StretchRT(baseGradient.rectTransform);

        GameObject livingBlobsGO = NewUI("LivingBlobs", parent);
        RectTransform livingBlobsRT = (RectTransform)livingBlobsGO.transform;
        StretchRT(livingBlobsRT);

        MetroMapMenu.LivingBackground living = livingBlobsGO.AddComponent<MetroMapMenu.LivingBackground>();
        var blobs = new[]
        {
            new MetroMapMenu.LivingBackground.BlobDef
            {
                color = new Color(0.22f, 0.55f, 1.00f),
                basePos = new Vector2(-0.32f, 0.25f),
                baseSize = 1700f,
                phase = 0f,
                orbitRadius = 130f,
                orbitSpeed = 0.12f,
                pulseSpeed = 0.22f,
                alphaBase = 0.42f,
                alphaAmp = 0.10f,
                colorDrift = 0.06f
            },
            new MetroMapMenu.LivingBackground.BlobDef
            {
                color = new Color(0.60f, 0.28f, 0.90f),
                basePos = new Vector2(0.40f, -0.30f),
                baseSize = 1500f,
                phase = 2.1f,
                orbitRadius = 160f,
                orbitSpeed = 0.09f,
                pulseSpeed = 0.18f,
                alphaBase = 0.35f,
                alphaAmp = 0.09f,
                colorDrift = 0.08f
            },
            new MetroMapMenu.LivingBackground.BlobDef
            {
                color = new Color(0.20f, 0.75f, 0.75f),
                basePos = new Vector2(0.28f, 0.35f),
                baseSize = 1300f,
                phase = 4.3f,
                orbitRadius = 150f,
                orbitSpeed = 0.11f,
                pulseSpeed = 0.26f,
                alphaBase = 0.30f,
                alphaAmp = 0.08f,
                colorDrift = 0.10f
            }
        };
        living.Initialize(_spBlob, blobs, baseGradient);

        GameObject gridGO = new GameObject("Grid", typeof(RectTransform), typeof(RawImage));
        gridGO.transform.SetParent(parent, false);
        RectTransform gridRT = (RectTransform)gridGO.transform;
        StretchRT(gridRT);
        RawImage gridRaw = gridGO.GetComponent<RawImage>();
        gridRaw.texture = _texGrid;
        gridRaw.color = new Color(0.35f, 0.50f, 0.80f, 0.055f);
        gridRaw.raycastTarget = false;
        gridRaw.uvRect = new Rect(0f, 0f, 1920f / 120f, 1080f / 120f);

        Image vignette = CreateImage("Vignette", parent, _spVignette, Color.white, false);
        StretchRT(vignette.rectTransform);
    }

    private TerminalLineButton CreateLineButton(Transform parent, string lineId, string displayName,
        Color lineColor, int stationCount, Vector2 anchoredPos)
    {
        GameObject rootGO = NewUI("LineButton_" + lineId, parent);
        RectTransform rootRT = (RectTransform)rootGO.transform;
        rootRT.anchorMin = rootRT.anchorMax = new Vector2(0f, 1f);
        rootRT.pivot = new Vector2(0f, 1f);
        rootRT.anchoredPosition = anchoredPos;
        rootRT.sizeDelta = new Vector2(430f, 126f);

        Image glow = CreateImage("Glow", rootRT, _spGlow,
            new Color(lineColor.r, lineColor.g, lineColor.b, 0f), false);
        RectTransform glowRT = glow.rectTransform;
        glowRT.anchorMin = glowRT.anchorMax = new Vector2(0.5f, 0.5f);
        glowRT.pivot = new Vector2(0.5f, 0.5f);
        glowRT.anchoredPosition = Vector2.zero;
        glowRT.sizeDelta = new Vector2(540f, 190f);

        GameObject bodyGO = new GameObject("Body", typeof(RectTransform), typeof(Image), typeof(Button));
        bodyGO.transform.SetParent(rootRT, false);
        RectTransform bodyRT = (RectTransform)bodyGO.transform;
        StretchRT(bodyRT);

        Image bodyImage = bodyGO.GetComponent<Image>();
        bodyImage.sprite = _spButton;
        bodyImage.type = Image.Type.Sliced;
        bodyImage.color = new Color(0.08f, 0.10f, 0.16f, 0.90f);
        bodyImage.raycastTarget = true;

        Image border = CreateImage("Border", bodyRT, _spButtonBorder,
            new Color(lineColor.r, lineColor.g, lineColor.b, 0.30f), false);
        StretchRT(border.rectTransform);

        Image pill = CreateImage("AccentPill", bodyRT, _spButton,
            new Color(lineColor.r, lineColor.g, lineColor.b, 0.95f), false);
        RectTransform pillRT = pill.rectTransform;
        pillRT.anchorMin = pillRT.anchorMax = new Vector2(0f, 0.5f);
        pillRT.pivot = new Vector2(0f, 0.5f);
        pillRT.anchoredPosition = new Vector2(14f, 0f);
        pillRT.sizeDelta = new Vector2(6f, 64f);

        Text nameText = CreateText("Name", bodyRT, displayName, 26, FontStyle.Bold,
            new Color(0.94f, 0.96f, 1f, 1f), TextAnchor.MiddleLeft);
        RectTransform nameRT = nameText.rectTransform;
        nameRT.anchorMin = new Vector2(0f, 0.42f);
        nameRT.anchorMax = new Vector2(1f, 0.91f);
        nameRT.offsetMin = new Vector2(38f, 0f);
        nameRT.offsetMax = new Vector2(-20f, 0f);
        nameText.resizeTextForBestFit = true;
        nameText.resizeTextMinSize = 18;
        nameText.resizeTextMaxSize = 26;

        Text subText = CreateText("Sub", bodyRT, string.Empty, 17, FontStyle.Normal,
            new Color(0.55f, 0.62f, 0.80f, 0.88f), TextAnchor.MiddleLeft);
        RectTransform subRT = subText.rectTransform;
        subRT.anchorMin = new Vector2(0f, 0.10f);
        subRT.anchorMax = new Vector2(1f, 0.42f);
        subRT.offsetMin = new Vector2(38f, 0f);
        subRT.offsetMax = new Vector2(-20f, 0f);

        TerminalLineButtonFx fx = bodyGO.AddComponent<TerminalLineButtonFx>();
        fx.scaleRoot = rootRT;
        fx.background = bodyImage;
        fx.border = border;
        fx.glow = glow;
        fx.label = nameText;
        fx.subLabel = subText;
        fx.lineAccent = lineColor;
        fx.hoverScale = 1.03f;
        fx.onHoverEnter = () => OnLineButtonHover(lineId, true);
        fx.onHoverExit = () => OnLineButtonHover(lineId, false);

        Button button = bodyGO.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.targetGraphic = bodyImage;
        button.onClick.AddListener(() => SelectLineFromModal(lineId));

        var wrapper = new TerminalLineButton
        {
            root = rootRT,
            body = bodyGO,
            fx = fx,
            nameText = nameText,
            subText = subText,
            lineId = lineId,
            lineColor = lineColor,
            stationCount = stationCount
        };
        wrapper.SetCurrent(string.Equals(lineId, CurrentLineId, StringComparison.OrdinalIgnoreCase));
        return wrapper;
    }

    private void RefreshPromptLineVisual(string lineId)
    {
        Color lineColor = GetLineColor(lineId);
        string displayName = GetLineDisplayName(lineId);

        if (_promptBorderImage != null)
            _promptBorderImage.color = new Color(lineColor.r, lineColor.g, lineColor.b, 0.52f);
        if (_promptGlowImage != null)
            _promptGlowImage.color = new Color(lineColor.r, lineColor.g, lineColor.b, 0.12f);
        if (_promptKickerText != null)
            _promptKickerText.text = "КОНЕЦ ВЕТКИ · " + (string.IsNullOrEmpty(displayName) ? lineId : displayName).ToUpperInvariant();
    }

    private void RefreshLineButtons()
    {
        if (_lineIds.Count == 0) RefreshLineList();

        foreach (string lineId in _lineIds)
        {
            if (_lineButtons.TryGetValue(lineId, out TerminalLineButton button) && button != null)
            {
                button.SetText(GetLineDisplayName(lineId), GetLineStationCount(lineId));
                button.SetCurrent(string.Equals(lineId, CurrentLineId, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private void OnLineButtonHover(string lineId, bool entering)
    {
        if (entering)
        {
            _sidebarHoveredLineId = lineId;
        }
        else if (string.Equals(_sidebarHoveredLineId, lineId, StringComparison.OrdinalIgnoreCase))
        {
            _sidebarHoveredLineId = null;
        }
    }

    private void OnModalHoverChanged()
    {
        if (_modalSubtitleText != null)
        {
            if (!string.IsNullOrEmpty(_hoveredModalLineId))
            {
                Color color = GetLineColor(_hoveredModalLineId);
                string displayName = GetLineDisplayName(_hoveredModalLineId);
                _modalSubtitleText.text = $"→ Перейти на «{displayName}»";
                _modalSubtitleText.color = new Color(color.r, color.g, color.b, 0.95f);
            }
            else
            {
                _modalSubtitleText.text = "Выберите линию на схеме или в списке справа · Esc — вернуться";
                _modalSubtitleText.color = new Color(0.55f, 0.62f, 0.80f, 0.92f);
            }
        }

        if (!string.IsNullOrEmpty(_hoveredModalLineId))
        {
            for (int i = 0; i < _mapLines.Count; i++)
            {
                MapLineVisual lv = _mapLines[i];
                if (lv != null && lv.root != null &&
                    string.Equals(lv.data.id, _hoveredModalLineId, StringComparison.OrdinalIgnoreCase))
                {
                    lv.root.SetAsLastSibling();
                    break;
                }
            }
        }
    }

    // ---------------- Terminal animations ----------------

    private void UpdatePromptVisual(float unscaledDt)
    {
        if (_promptCanvasGroup == null || _promptAnim >= 1f) return;

        _promptAnim = Mathf.Min(1f, _promptAnim + unscaledDt / 0.16f);
        float e = 1f - Mathf.Pow(1f - _promptAnim, 3f);
        _promptCanvasGroup.alpha = e;
        if (_promptPanelRT != null)
            _promptPanelRT.localScale = Vector3.one * Mathf.Lerp(0.965f, 1f, e);
    }

    private void UpdateModalVisual(float unscaledDt)
    {
        if (_modalCanvasGroup != null && _modalAnim < 1f)
        {
            _modalAnim = Mathf.Min(1f, _modalAnim + unscaledDt / 0.20f);
            float e = 1f - Mathf.Pow(1f - _modalAnim, 3f);
            _modalCanvasGroup.alpha = e;
            if (_modalPanelRT != null)
                _modalPanelRT.localScale = Vector3.one * Mathf.Lerp(0.965f, 1f, e);
        }

        UpdateModalMapAnimation(unscaledDt);
    }

    private void UpdateModalMapAnimation(float unscaledDt)
    {
        if (_mapLines.Count == 0) return;

        float pulse = (Mathf.Sin(Time.unscaledTime * 3.5f) * 0.5f + 0.5f) * 0.12f;
        float lerpK = Mathf.Clamp01(unscaledDt * 10f);

        for (int i = 0; i < _mapLines.Count; i++)
        {
            MapLineVisual lv = _mapLines[i];
            if (lv == null) continue;

            bool isHover = !string.IsNullOrEmpty(_hoveredModalLineId) &&
                string.Equals(lv.data.id, _hoveredModalLineId, StringComparison.OrdinalIgnoreCase);
            float targetAlpha = isHover ? 1f : (!string.IsNullOrEmpty(_hoveredModalLineId) ? 0.30f : 1f);
            float targetGlow = isHover ? (1f + pulse) : 0f;

            lv.currentAlpha = Mathf.Lerp(lv.currentAlpha, targetAlpha, lerpK);
            lv.currentGlow = Mathf.Lerp(lv.currentGlow, targetGlow, lerpK);

            for (int j = 0; j < lv.lineGraphics.Count; j++)
            {
                Graphic g = lv.lineGraphics[j];
                if (g == null) continue;
                Color c = lv.color;
                c.a = lv.currentAlpha;
                g.color = c;
            }

            for (int j = 0; j < lv.glowGraphics.Count; j++)
            {
                MapGlowGraphic gg = lv.glowGraphics[j];
                if (gg == null || gg.graphic == null) continue;
                Color c = lv.color;
                float baseAlpha = gg.outer ? 0.28f : 0.65f;
                float idleAlpha = gg.outer ? 0.06f : 0.10f;
                c.a = (lv.currentGlow * baseAlpha) + idleAlpha * lv.currentAlpha;
                gg.graphic.color = c;
            }
        }
    }

    // ---------------- Map metadata ----------------

    private void EnsureMapDataLoaded()
    {
        if (_mapData != null || _mapDataLoadAttempted) return;
        _mapDataLoadAttempted = true;

        TextAsset ta = Resources.Load<TextAsset>("metro_map");
        if (ta == null)
        {
            Debug.LogWarning("[MetroLineSwitcher] Resources/metro_map.json не найден — модальное окно использует базовые цвета линий.", this);
            return;
        }

        try
        {
            _mapData = JsonUtility.FromJson<MetroMapData>(ta.text);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[MetroLineSwitcher] Не удалось прочитать metro_map.json: {e.Message}", this);
            _mapData = null;
        }
    }

    private LineData FindMapLine(string lineId)
    {
        EnsureMapDataLoaded();
        if (_mapData == null || _mapData.lines == null || string.IsNullOrEmpty(lineId)) return null;
        for (int i = 0; i < _mapData.lines.Length; i++)
        {
            LineData line = _mapData.lines[i];
            if (line != null && string.Equals(line.id, lineId, StringComparison.OrdinalIgnoreCase))
                return line;
        }
        return null;
    }

    private string GetLineDisplayName(string lineId)
    {
        LineData line = FindMapLine(lineId);
        if (line != null && !string.IsNullOrWhiteSpace(line.name)) return line.name;

        switch ((lineId ?? string.Empty).ToLowerInvariant())
        {
            case "red": return "Красная линия";
            case "green": return "Зелёная линия";
            case "purple": return "Фиолетовая линия";
            case "black": return "Чёрная линия";
            default: return string.IsNullOrEmpty(lineId) ? "Линия" : lineId;
        }
    }

    private string GetLineColorKey(string lineId)
    {
        LineData line = FindMapLine(lineId);
        if (line != null && !string.IsNullOrWhiteSpace(line.colorKey)) return line.colorKey;
        return lineId ?? string.Empty;
    }

    private int GetLineStationCount(string lineId)
    {
        LineData line = FindMapLine(lineId);
        return (line != null && line.stations != null) ? line.stations.Length : 0;
    }

    private Color GetLineColor(string lineId)
    {
        EnsureMapDataLoaded();
        LineData line = FindMapLine(lineId);
        string colorKey = (line != null && !string.IsNullOrWhiteSpace(line.colorKey))
            ? line.colorKey
            : lineId;

        if (_mapData != null && _mapData.lineColors != null && !string.IsNullOrEmpty(colorKey))
        {
            for (int i = 0; i < _mapData.lineColors.Length; i++)
            {
                ColorEntry entry = _mapData.lineColors[i];
                if (entry != null &&
                    string.Equals(entry.key, colorKey, StringComparison.OrdinalIgnoreCase) &&
                    ColorUtility.TryParseHtmlString(entry.hex, out Color parsed))
                {
                    return parsed;
                }
            }
        }

        switch ((colorKey ?? string.Empty).ToLowerInvariant())
        {
            case "red": return new Color32(0xff, 0x33, 0x33, 0xff);
            case "green": return new Color32(0x33, 0xcc, 0x33, 0xff);
            case "purple": return new Color32(0xb3, 0x33, 0xcc, 0xff);
            case "black": return new Color32(0x33, 0x33, 0x33, 0xff);
            default: return new Color(0.42f, 0.72f, 1f, 1f);
        }
    }

    // ---------------- Compact map (MetroMapMenu-style) ----------------

    private void BuildModalMap()
    {
        if (_mapBuilt) return;
        _mapBuilt = true;
        _mapLines.Clear();
        _mapStations.Clear();

        if (_mapData == null || _mapData.lines == null ||
            _linesRoot == null || _stationsRoot == null) return;

        var sorted = new List<LineData>();
        for (int i = 0; i < _mapData.lines.Length; i++)
        {
            LineData line = _mapData.lines[i];
            if (line != null && line.stations != null && line.stations.Length > 0)
                sorted.Add(line);
        }
        sorted.Sort((a, b) => a.heightLayer.CompareTo(b.heightLayer));

        var colorDict = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        if (_mapData.lineColors != null)
        {
            for (int i = 0; i < _mapData.lineColors.Length; i++)
            {
                ColorEntry lc = _mapData.lineColors[i];
                if (lc != null && !string.IsNullOrEmpty(lc.key) &&
                    ColorUtility.TryParseHtmlString(lc.hex, out Color c))
                {
                    colorDict[lc.key] = c;
                }
            }
        }

        for (int i = 0; i < sorted.Count; i++)
        {
            LineData line = sorted[i];
            Color color = colorDict.TryGetValue(line.colorKey ?? string.Empty, out Color c)
                ? c
                : GetLineColor(line.id);

            GameObject lineRootGO = NewUI("MapLine_" + line.id, _linesRoot);
            RectTransform lineRoot = (RectTransform)lineRootGO.transform;
            StretchRT(lineRoot);

            var lv = new MapLineVisual
            {
                data = line,
                color = color,
                root = lineRoot,
                currentAlpha = 1f,
                currentGlow = 0f
            };

            for (int s = 0; s < line.stations.Length - 1; s++)
            {
                StationData a = line.stations[s];
                StationData b = line.stations[s + 1];
                if (a == null || b == null || a.pos == null || b.pos == null ||
                    a.pos.Length < 2 || b.pos.Length < 2) continue;

                Vector2 pa = new Vector2(a.pos[0], a.pos[1]);
                Vector2 pb = new Vector2(b.pos[0], b.pos[1]);
                CreateMapSegment(lv, pa, pb);
                lv.segments.Add(new MapSegmentVis { a = pa, b = pb });
            }

            _mapLines.Add(lv);
        }

        BuildMapStations(colorDict);
        _mapLayoutValid = false;
    }

    private void BuildMapStations(Dictionary<string, Color> colorDict)
    {
        var groups = new Dictionary<string, List<MapStationRef>>();
        for (int i = 0; i < _mapData.lines.Length; i++)
        {
            LineData line = _mapData.lines[i];
            if (line == null || line.stations == null) continue;

            Color lineColor = colorDict.TryGetValue(line.colorKey ?? string.Empty, out Color c)
                ? c
                : GetLineColor(line.id);

            for (int s = 0; s < line.stations.Length; s++)
            {
                StationData st = line.stations[s];
                if (st == null || st.pos == null || st.pos.Length < 2) continue;

                string key = st.id;
                if (!string.IsNullOrEmpty(st.transferTo))
                {
                    string[] pair = { st.id ?? string.Empty, st.transferTo };
                    Array.Sort(pair);
                    key = pair[0] + "|" + pair[1];
                }

                if (!groups.TryGetValue(key, out List<MapStationRef> list))
                {
                    list = new List<MapStationRef>();
                    groups[key] = list;
                }

                list.Add(new MapStationRef { station = st, color = lineColor });
            }
        }

        foreach (KeyValuePair<string, List<MapStationRef>> kv in groups)
        {
            List<MapStationRef> list = kv.Value;
            if (list == null || list.Count == 0) continue;

            StationData st0 = list[0].station;
            Vector2 pos = new Vector2(st0.pos[0], st0.pos[1]);
            if (list.Count >= 2)
                CreateMapTransferStation(pos, list[0].color, list[1].color);
            else
                CreateMapStation(pos, list[0].color);
        }
    }

    private void CreateMapSegment(MapLineVisual lv, Vector2 a, Vector2 b)
    {
        Vector2 mid = (a + b) * 0.5f;
        Vector2 dir = b - a;
        float length = dir.magnitude;
        if (length < 0.01f) return;

        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        const float lineWidth = 8f;
        const float glowInnerMult = 2.0f;
        const float glowOuterMult = 3.8f;

        CreateMapLinePart(lv, mid, angle, length, lineWidth * glowOuterMult,
            new Color(lv.color.r, lv.color.g, lv.color.b, 1f), true, true);
        CreateMapLinePart(lv, mid, angle, length, lineWidth * glowInnerMult,
            new Color(lv.color.r, lv.color.g, lv.color.b, 1f), true, false);
        CreateMapLinePart(lv, mid, angle, length, lineWidth, lv.color, false, false);
    }

    private void CreateMapLinePart(MapLineVisual lv, Vector2 mid, float angle, float length,
        float width, Color color, bool isGlow, bool outer)
    {
        GameObject bodyGO = NewUI("seg", lv.root);
        RectTransform rt = (RectTransform)bodyGO.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(length, width);
        rt.localRotation = Quaternion.Euler(0f, 0f, angle);

        Image img = bodyGO.AddComponent<Image>();
        img.sprite = _spWhite;
        img.color = color;
        img.raycastTarget = false;

        if (isGlow)
            lv.glowGraphics.Add(new MapGlowGraphic { graphic = img, outer = outer });
        else
            lv.lineGraphics.Add(img);

        Vector2 dirVec = DirFromAngle(angle);
        CreateMapLineCap(lv, mid - dirVec * (length * 0.5f), width, color, isGlow, outer);
        CreateMapLineCap(lv, mid + dirVec * (length * 0.5f), width, color, isGlow, outer);
    }

    private static Vector2 DirFromAngle(float angleDeg)
    {
        float r = angleDeg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
    }

    private void CreateMapLineCap(MapLineVisual lv, Vector2 localPos, float diameter,
        Color color, bool isGlow, bool outer)
    {
        GameObject go = NewUI("cap", lv.root);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(diameter, diameter);
        rt.anchoredPosition = localPos;

        Image img = go.AddComponent<Image>();
        img.sprite = _spCircle;
        img.color = color;
        img.raycastTarget = false;

        if (isGlow)
            lv.glowGraphics.Add(new MapGlowGraphic { graphic = img, outer = outer });
        else
            lv.lineGraphics.Add(img);
    }

    private void CreateMapStation(Vector2 mapPos, Color color)
    {
        const float stationSize = 15f;
        GameObject go = NewUI("station", _stationsRoot);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(stationSize, stationSize);

        Image ring = go.AddComponent<Image>();
        ring.sprite = _spRing;
        ring.color = color;
        ring.raycastTarget = false;

        GameObject innerGO = NewUI("inner", rt);
        RectTransform innerRT = (RectTransform)innerGO.transform;
        StretchRT(innerRT);
        Image inner = innerGO.AddComponent<Image>();
        inner.sprite = _spCircle;
        inner.color = Color.white;
        inner.raycastTarget = false;

        _mapStations.Add(new MapStationVis { rect = rt, mapPos = mapPos });
    }

    private void CreateMapTransferStation(Vector2 mapPos, Color colorA, Color colorB)
    {
        const float transferSize = 23f;
        GameObject go = NewUI("transfer", _stationsRoot);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(transferSize, transferSize);

        Image halo = go.AddComponent<Image>();
        halo.sprite = _spCircle;
        halo.color = new Color(1f, 1f, 1f, 0.92f);
        halo.raycastTarget = false;

        float pad = transferSize * 0.16f;

        GameObject leftGO = NewUI("left", rt);
        RectTransform leftRT = (RectTransform)leftGO.transform;
        StretchRT(leftRT);
        leftRT.offsetMin = new Vector2(pad, pad);
        leftRT.offsetMax = new Vector2(-pad, -pad);
        Image leftImg = leftGO.AddComponent<Image>();
        leftImg.sprite = _spCircle;
        leftImg.color = colorA;
        leftImg.raycastTarget = false;

        GameObject rightGO = NewUI("right", rt);
        RectTransform rightRT = (RectTransform)rightGO.transform;
        StretchRT(rightRT);
        rightRT.offsetMin = new Vector2(pad, pad);
        rightRT.offsetMax = new Vector2(-pad, -pad);
        Image rightImg = rightGO.AddComponent<Image>();
        rightImg.sprite = _spCircle;
        rightImg.color = colorB;
        rightImg.raycastTarget = false;
        rightImg.type = Image.Type.Filled;
        rightImg.fillMethod = Image.FillMethod.Radial360;
        rightImg.fillOrigin = (int)Image.Origin360.Top;
        rightImg.fillClockwise = true;
        rightImg.fillAmount = 0.5f;

        GameObject divGO = NewUI("div", rt);
        RectTransform divRT = (RectTransform)divGO.transform;
        divRT.anchorMin = new Vector2(0.5f, 0f);
        divRT.anchorMax = new Vector2(0.5f, 1f);
        divRT.pivot = new Vector2(0.5f, 0.5f);
        divRT.sizeDelta = new Vector2(transferSize * 0.13f, -pad * 2f);
        divRT.anchoredPosition = Vector2.zero;
        Image divImg = divGO.AddComponent<Image>();
        divImg.sprite = _spCircle;
        divImg.color = Color.white;
        divImg.raycastTarget = false;

        _mapStations.Add(new MapStationVis { rect = rt, mapPos = mapPos });
    }

    private void LayoutModalMap()
    {
        if (_mapData == null || _mapData.lines == null || _mapRoot == null)
        {
            _mapLayoutValid = false;
            return;
        }

        Vector2 size = _mapRoot.rect.size;
        if (size.x < 10f || size.y < 10f) size = new Vector2(1072f, 686f);

        bool any = false;
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        for (int i = 0; i < _mapData.lines.Length; i++)
        {
            LineData line = _mapData.lines[i];
            if (line == null || line.stations == null) continue;
            for (int s = 0; s < line.stations.Length; s++)
            {
                StationData st = line.stations[s];
                if (st == null || st.pos == null || st.pos.Length < 2) continue;
                any = true;
                minX = Mathf.Min(minX, st.pos[0]);
                maxX = Mathf.Max(maxX, st.pos[0]);
                minY = Mathf.Min(minY, st.pos[1]);
                maxY = Mathf.Max(maxY, st.pos[1]);
            }
        }

        if (!any)
        {
            _mapLayoutValid = false;
            return;
        }

        _mapCenter = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
        float w = Mathf.Max(1f, maxX - minX);
        float h = Mathf.Max(1f, maxY - minY);
        float padding = 52f;
        float sx = (size.x - padding * 2f) / w;
        float sy = (size.y - padding * 2f) / h;
        _mapScale = Mathf.Max(0.0001f, Mathf.Min(sx, sy));

        for (int i = 0; i < _mapLines.Count; i++)
        {
            MapLineVisual lv = _mapLines[i];
            if (lv == null || lv.root == null) continue;

            Transform root = lv.root;
            for (int j = 0; j < lv.segments.Count; j++)
            {
                MapSegmentVis seg = lv.segments[j];
                Vector2 a = MapToLocal(seg.a);
                Vector2 b = MapToLocal(seg.b);
                Vector2 mid = (a + b) * 0.5f;
                Vector2 dir = b - a;
                float length = dir.magnitude;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

                int baseIdx = j * 9;
                if (baseIdx + 8 >= root.childCount) continue;

                SetMapSegmentBody(root.GetChild(baseIdx + 0), mid, length, angle);
                SetMapSegmentBody(root.GetChild(baseIdx + 3), mid, length, angle);
                SetMapSegmentBody(root.GetChild(baseIdx + 6), mid, length, angle);

                SetMapCapPosition(root.GetChild(baseIdx + 1), a);
                SetMapCapPosition(root.GetChild(baseIdx + 2), b);
                SetMapCapPosition(root.GetChild(baseIdx + 4), a);
                SetMapCapPosition(root.GetChild(baseIdx + 5), b);
                SetMapCapPosition(root.GetChild(baseIdx + 7), a);
                SetMapCapPosition(root.GetChild(baseIdx + 8), b);
            }
        }

        for (int i = 0; i < _mapStations.Count; i++)
        {
            MapStationVis station = _mapStations[i];
            if (station != null && station.rect != null)
                station.rect.anchoredPosition = MapToLocal(station.mapPos);
        }

        _mapLayoutValid = true;
    }

    private static void SetMapSegmentBody(Transform t, Vector2 mid, float length, float angle)
    {
        if (t is RectTransform rt)
        {
            rt.anchoredPosition = mid;
            rt.sizeDelta = new Vector2(length, rt.sizeDelta.y);
            rt.localRotation = Quaternion.Euler(0f, 0f, angle);
        }
    }

    private static void SetMapCapPosition(Transform t, Vector2 pos)
    {
        if (t is RectTransform rt) rt.anchoredPosition = pos;
    }

    private Vector2 MapToLocal(Vector2 mapPos)
    {
        return new Vector2((mapPos.x - _mapCenter.x) * _mapScale,
                           (mapPos.y - _mapCenter.y) * _mapScale);
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 0.0001f) return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        return Vector2.Distance(p, a + t * ab);
    }

    private static float DistanceToMapLine(MapLineVisual lv, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i < lv.segments.Count; i++)
        {
            MapSegmentVis seg = lv.segments[i];
            float d = DistanceToSegment(p, seg.a, seg.b);
            if (d < best) best = d;
        }
        return best;
    }

    // ---------------- UI helpers / cleanup ----------------

    private static GameObject NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void StretchRT(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static Image CreateImage(string name, Transform parent, Sprite sprite, Color color, bool raycastTarget)
    {
        GameObject go = NewUI(name, parent);
        Image img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = raycastTarget;
        return img;
    }

    private static Text CreateText(string name, Transform parent, string content, int fontSize,
        FontStyle style, Color color, TextAnchor alignment)
    {
        GameObject go = NewUI(name, parent);
        Text txt = go.AddComponent<Text>();
        txt.font = ResolveTerminalFont();
        txt.text = content;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.color = color;
        txt.alignment = alignment;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;
        return txt;
    }

    private static Font ResolveTerminalFont()
    {
#if UNITY_2022_2_OR_NEWER
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
        return Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
    }

    private Sprite CreateSolidSprite()
    {
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color[16];
        for (int i = 0; i < 16; i++) px[i] = Color.white;
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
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
                float dx = x + 0.5f - c;
                float dy = y + 0.5f - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(radius - d + 0.5f);
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private Sprite CreateRingSprite(int size, float width)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        float c = size * 0.5f;
        float outer = c - 1f;
        float inner = outer - width;
        var px = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - c;
                float dy = y + 0.5f - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float aOut = Mathf.Clamp01(outer - d + 0.5f);
                float aIn = Mathf.Clamp01(d - inner + 0.5f);
                px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Min(aOut, aIn));
            }
        }

        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private Sprite CreateRoundedRectSprite(int texSize, float radiusPx, float borderThicknessPx)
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
                a *= a;
                px[y * size + x] = new Color(0f, 0f, 0f, a * 0.7f);
            }
        }

        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private void CleanupTerminalUI()
    {
        if (_snapshotRawImage != null)
        {
            _snapshotRawImage.texture = null;
            _snapshotRawImage = null;
        }

        if (_snapshotRT != null)
        {
            _snapshotRT.Release();
            Destroy(_snapshotRT);
            _snapshotRT = null;
        }

        if (_terminalCanvasGO != null)
        {
            if (Application.isPlaying) Destroy(_terminalCanvasGO);
            else DestroyImmediate(_terminalCanvasGO);
            _terminalCanvasGO = null;
            _terminalCanvas = null;
        }

        DestroySpriteAndTexture(_spButton); _spButton = null;
        DestroySpriteAndTexture(_spButtonBorder); _spButtonBorder = null;
        DestroySpriteAndTexture(_spPanel); _spPanel = null;
        DestroySpriteAndTexture(_spPanelBorder); _spPanelBorder = null;
        DestroySpriteAndTexture(_spCircle); _spCircle = null;
        DestroySpriteAndTexture(_spRing); _spRing = null;
        DestroySpriteAndTexture(_spWhite); _spWhite = null;
        DestroySpriteAndTexture(_spGlow); _spGlow = null;
        DestroySpriteAndTexture(_spRadialBg); _spRadialBg = null;
        DestroySpriteAndTexture(_spVignette); _spVignette = null;
        DestroySpriteAndTexture(_spBlob); _spBlob = null;

        if (_texGrid != null)
        {
            Destroy(_texGrid);
            _texGrid = null;
        }

        _mapLines.Clear();
        _mapStations.Clear();
        _lineButtons.Clear();
        _mapBuilt = false;
        _mapLayoutValid = false;
    }

    private static void DestroySpriteAndTexture(Sprite sprite)
    {
        if (sprite == null) return;
        Texture texture = sprite.texture;
        Destroy(sprite);
        if (texture != null) Destroy(texture);
    }

    // ---------------- Internal helpers ----------------

    private static string GetAssignedLineId()
    {
        try
        {
            var t = Type.GetType("MetroSession") ?? Type.GetType("MetroSession, Assembly-CSharp");
            if (t != null)
            {
                t.GetMethod("EnsureLoaded",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    ?.Invoke(null, null);

                var id = t.GetProperty("SelectedLineId",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    ?.GetValue(null) as string;

                if (!string.IsNullOrEmpty(id)) return id;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[MetroLineSwitcher] Не удалось прочитать MetroSession.SelectedLineId: {e.Message}");
        }

        return PlayerPrefs.GetString(SessionLinePrefsKey, string.Empty);
    }

    private void ApplyVisibility(string activeLineId)
    {
        if (mapBuilder == null) return;
        var root = mapBuilder.transform;
        string activeName = LinePrefix + activeLineId;
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i).gameObject;
            if (!c.name.StartsWith(LinePrefix, StringComparison.Ordinal)) continue;
            bool active = c.name == activeName;
            if (c.activeSelf != active) c.SetActive(active);
        }
    }

    private Transform GetTrainRoot()
    {
        if (trainRoot != null) return trainRoot;
        var existing = transform.Find(TrainRootName);
        if (existing != null) { trainRoot = existing; return trainRoot; }
        var go = new GameObject(TrainRootName);
        go.transform.SetParent(transform, false);
        trainRoot = go.transform;
        return trainRoot;
    }

    /// <summary>Маркеры линии в порядке связного списка nextForward для выбранного направления.</summary>
    private List<TrainTrackMarker> CollectMarkers(GameObject lineRoot, TrainDirection direction)
    {
        var result = new List<TrainTrackMarker>();
        if (lineRoot == null) return result;

        string preferred = direction == TrainDirection.Reverse ? RevMarkersRoot : FwdMarkersRoot;
        string fallback  = direction == TrainDirection.Reverse ? FwdMarkersRoot : RevMarkersRoot;

        Transform markersRoot = lineRoot.transform.Find(preferred);
        if (markersRoot == null)
        {
            markersRoot = lineRoot.transform.Find(fallback);
            if (markersRoot != null)
                Debug.LogWarning($"[MetroLineSwitcher] '{preferred}' не найдено на '{lineRoot.name}' — использую '{fallback}'. " +
                                 $"Возможно, в MetroMapBuilder выключен generateReverseMarkers.", this);
        }
        if (markersRoot == null) return result;

        var all = markersRoot.GetComponentsInChildren<TrainTrackMarker>();
        if (all.Length == 0) return result;

        // Голова связного списка — та, у которой нет nextBackward
        TrainTrackMarker head = null;
        foreach (var m in all)
            if (m.nextBackward == null) { head = m; break; }

        if (head != null)
        {
            var cur = head;
            int guard = 0;
            while (cur != null && guard++ < 10000)
            {
                result.Add(cur);
                cur = cur.nextForward;
            }
            return result;
        }

        // Fallback — по имени
        var list = new List<TrainTrackMarker>(all);
        list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return list;
    }

    private static void DestroySafe(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
        else UnityEngine.Object.DestroyImmediate(obj);
    }

    // ---------------- Context menu ----------------

    [ContextMenu("Switch To Next Line")]       private void CtxNext()    => SwitchToNextLine();
    [ContextMenu("Switch To Previous Line")]   private void CtxPrev()    => SwitchToPreviousLine();
    [ContextMenu("Rebuild Map & Respawn")]     private void CtxRebuild() => RebuildMapAndRespawn();
    [ContextMenu("Clear All Trains")]          private void CtxClear()   => ClearAllTrains();
    [ContextMenu("Toggle Direction & Respawn")] private void CtxDir()    => ToggleDirection(true);

    // ---------------- Terminal UI helper types ----------------

    private sealed class RadioSuspendState
    {
        public RadioController controller;
        public bool wasEnabled;
        public AudioSource source;
        public float savedVolume = 1f;
        public bool wasPlaying;
        public float fadeT;
        public bool pausedByUs;
    }

    private sealed class MapLineVisual
    {
        public LineData data;
        public Color color;
        public RectTransform root;
        public float currentAlpha = 1f;
        public float currentGlow;
        public readonly List<MapSegmentVis> segments = new List<MapSegmentVis>();
        public readonly List<Graphic> lineGraphics = new List<Graphic>();
        public readonly List<MapGlowGraphic> glowGraphics = new List<MapGlowGraphic>();
    }

    private sealed class MapSegmentVis
    {
        public Vector2 a;
        public Vector2 b;
    }

    private sealed class MapGlowGraphic
    {
        public Graphic graphic;
        public bool outer;
    }

    private sealed class MapStationRef
    {
        public StationData station;
        public Color color;
    }

    private sealed class MapStationVis
    {
        public RectTransform rect;
        public Vector2 mapPos;
    }

    private sealed class TerminalLineButton
    {
        public RectTransform root;
        public GameObject body;
        public TerminalLineButtonFx fx;
        public Text nameText;
        public Text subText;
        public string lineId;
        public Color lineColor;
        public int stationCount;
        public bool isCurrent;

        public void SetCurrent(bool current)
        {
            isCurrent = current;
            if (fx != null) fx.SetCurrent(current);
            UpdateSubText();
        }

        public void SetText(string displayName, int count)
        {
            stationCount = count;
            if (nameText != null) nameText.text = displayName;
            UpdateSubText();
        }

        private void UpdateSubText()
        {
            if (subText == null) return;
            string suffix = stationCount > 0 ? $"{stationCount} станций" : "линия метро";
            subText.text = isCurrent ? "ТЕКУЩАЯ · " + suffix : suffix;
            subText.color = isCurrent
                ? new Color(lineColor.r, lineColor.g, lineColor.b, 0.95f)
                : new Color(0.55f, 0.62f, 0.80f, 0.88f);
        }
    }

    private sealed class TerminalLineButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public RectTransform scaleRoot;
        public Image background;
        public Image border;
        public Image glow;
        public Text label;
        public Text subLabel;
        public Color lineAccent = Color.white;
        public float hoverScale = 1.03f;
        public Action onHoverEnter;
        public Action onHoverExit;

        private bool _hovered;
        private bool _current;
        private float _hoverT;
        private float _targetScale = 1f;

        private static readonly Color NormalBg = new Color(0.08f, 0.10f, 0.16f, 0.90f);

        public void SetCurrent(bool current)
        {
            _current = current;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            onHoverEnter?.Invoke();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            onHoverExit?.Invoke();
        }

        private void OnDisable()
        {
            _hovered = false;
            _hoverT = 0f;
            if (scaleRoot != null)
                scaleRoot.localScale = Vector3.one;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float target = _hovered ? 1f : 0f;
            _hoverT = Mathf.MoveTowards(_hoverT, target, dt * 8f);

            float smooth = _hoverT * _hoverT * (3f - 2f * _hoverT);
            _targetScale = Mathf.Lerp(1f, hoverScale, smooth);

            if (scaleRoot != null)
                scaleRoot.localScale = Vector3.one * _targetScale;

            if (background != null)
            {
                Color bg = Color.Lerp(NormalBg, new Color(
                    Mathf.Lerp(NormalBg.r, lineAccent.r, 0.28f),
                    Mathf.Lerp(NormalBg.g, lineAccent.g, 0.28f),
                    Mathf.Lerp(NormalBg.b, lineAccent.b, 0.28f),
                    0.96f), smooth);
                if (_current && !_hovered)
                    bg = Color.Lerp(bg, new Color(
                        Mathf.Lerp(bg.r, lineAccent.r, 0.14f),
                        Mathf.Lerp(bg.g, lineAccent.g, 0.14f),
                        Mathf.Lerp(bg.b, lineAccent.b, 0.14f),
                        bg.a), 0.8f);
                background.color = bg;
            }

            if (border != null)
            {
                float baseAlpha = _current ? 0.62f : 0.30f;
                float alpha = Mathf.Lerp(baseAlpha, 0.92f, smooth);
                border.color = new Color(lineAccent.r, lineAccent.g, lineAccent.b, alpha);
            }

            if (glow != null)
            {
                float baseAlpha = _current ? 0.16f : 0f;
                float alpha = Mathf.Lerp(baseAlpha, 0.38f, smooth);
                glow.color = new Color(lineAccent.r, lineAccent.g, lineAccent.b, alpha);
            }

            if (label != null)
                label.color = new Color(0.94f, 0.96f, 1f, 1f);
        }
    }
}

#if UNITY_EDITOR
[CustomEditor(typeof(MetroLineSwitcher))]
public class MetroLineSwitcherEditor : Editor
{
    private string _selectedLine;

    public override void OnInspectorGUI()
    {
        var sw = (MetroLineSwitcher)target;

        EditorGUILayout.HelpBox(
            "Оставляет включённой только одну линию (Line_*) и спавнит поезд на заданном маркере.\n" +
            "В каждой записи 'Line Train Prefabs' задаются головной поезд, соответствующий ему префаб вагона и количество вагонов.\n" +
            "Direction: Forward — по 'Markers', Reverse — по 'MarkersReverse'.",
            MessageType.Info);

        DrawDefaultInspector();

        EditorGUILayout.Space(10);

        var lines = sw.GetLineIdsSnapshot();
        if (lines.Count == 0)
        {
            EditorGUILayout.HelpBox("Линии не найдены. Постройте карту (MetroMapBuilder).", MessageType.Warning);
        }
        else
        {
            EditorGUILayout.LabelField("Переключение линий", EditorStyles.boldLabel);

            if (string.IsNullOrEmpty(_selectedLine) || !lines.Contains(_selectedLine))
                _selectedLine = (!string.IsNullOrEmpty(sw.CurrentLineId) && lines.Contains(sw.CurrentLineId))
                    ? sw.CurrentLineId
                    : lines[0];

            int idx = Mathf.Clamp(lines.IndexOf(_selectedLine), 0, lines.Count - 1);
            idx = EditorGUILayout.Popup("Линия", idx, lines.ToArray());
            _selectedLine = lines[idx];

            var mappedPrefab = sw.GetTrainPrefabForLine(_selectedLine);
            EditorGUILayout.LabelField("Префаб для линии", mappedPrefab != null ? mappedPrefab.name : "Не задан");

            GUI.backgroundColor = new Color(0.6f, 0.85f, 1f);
            if (GUILayout.Button($"▶ Включить линию '{_selectedLine}'", GUILayout.Height(28)))
            {
                sw.SwitchToLine(_selectedLine);
                MarkDirty(sw);
            }
            GUI.backgroundColor = Color.white;

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("◀ Предыдущая")) { sw.SwitchToPreviousLine(); MarkDirty(sw); }
            if (GUILayout.Button("Следующая ▶")) { sw.SwitchToNextLine();     MarkDirty(sw); }
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.Space(8);

        EditorGUILayout.LabelField("Направление поезда", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        GUI.backgroundColor = sw.Direction == MetroLineSwitcher.TrainDirection.Forward
            ? new Color(0.6f, 1f, 0.6f) : Color.white;
        if (GUILayout.Button("→ Forward (Markers)"))
        {
            sw.SetDirection(MetroLineSwitcher.TrainDirection.Forward, true);
            MarkDirty(sw);
        }
        GUI.backgroundColor = sw.Direction == MetroLineSwitcher.TrainDirection.Reverse
            ? new Color(0.6f, 0.85f, 1f) : Color.white;
        if (GUILayout.Button("← Reverse (MarkersReverse)"))
        {
            sw.SetDirection(MetroLineSwitcher.TrainDirection.Reverse, true);
            MarkDirty(sw);
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(8);

        GUI.backgroundColor = new Color(1f, 0.9f, 0.55f);
        if (GUILayout.Button("↻ Перестроить карту и переключиться", GUILayout.Height(30)))
        {
            sw.RebuildMapAndRespawn();
            MarkDirty(sw);
        }

        GUI.backgroundColor = new Color(0.65f, 1f, 0.65f);
        if (GUILayout.Button($"🚂 Спавнить поезд на текущей линии ({sw.Direction})"))
        {
            sw.SpawnTrainOnLine(sw.CurrentLineId);
            MarkDirty(sw);
        }

        GUI.backgroundColor = new Color(1f, 0.7f, 0.7f);
        if (GUILayout.Button("✖ Удалить все поезда"))
        {
            sw.ClearAllTrains();
            MarkDirty(sw);
        }
        GUI.backgroundColor = Color.white;

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("State", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("CurrentLineId",      sw.CurrentLineId ?? "—");
        EditorGUILayout.LabelField("Direction",          sw.Direction.ToString());
        EditorGUILayout.LabelField("CurrentTrain",       sw.CurrentTrain != null ? sw.CurrentTrain.name : "—");
        EditorGUILayout.LabelField("CurrentTrainMarker", sw.CurrentTrainMarker != null ? sw.CurrentTrainMarker.name : "—");
    }

    private void MarkDirty(MetroLineSwitcher sw)
    {
        if (Application.isPlaying) return;
        EditorUtility.SetDirty(sw);
        if (sw.gameObject.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(sw.gameObject.scene);
    }
}
#endif