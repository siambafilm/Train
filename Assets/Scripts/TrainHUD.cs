using TMPro;
using UnityEngine;

/// <summary>
/// Весь экранный UI: точка-прицел по центру + служебное меню.
/// Управление:
///   - Клавиша H (настраивается) — скрыть/показать меню
///   - Публичные методы — см. ниже
///
/// Примеры вызова из других скриптов:
///   TrainHUD.Instance.SetMenuVisible(false);   // выключить меню
///   TrainHUD.Instance.SetDotVisible(false);    // выключить точку
///   TrainHUD.Instance.ToggleAll();             // переключить всё разом
///   TrainHUD.Instance.ToggleMenu();            // переключить только меню
///   if (TrainHUD.Instance != null) TrainHUD.Instance.ToggleDot(); // безопасно
///
/// Данные (кроме выбора стрелки) также автоматически выводятся на объект InfoText
/// (TextMeshPro) активного поезда, созданного через MetroLineSwitcher.
/// </summary>
public class TrainHUD : MonoBehaviour
{
    [Header("Прицел (точка в центре экрана)")]
    [SerializeField] private bool showDot = true;
    [SerializeField] private Color dotColor = Color.white;
    [SerializeField] private float dotSize = 4f;

    [Header("Служебное меню")]
    [SerializeField] private bool showMenu = false;

    [Header("InfoText (TextMeshPro) — цвета")]
    [SerializeField] private Color infoSpeedColor = Color.green;
    [SerializeField] private Color infoModeColor = Color.green;
    [SerializeField] private Color infoReverserColor = Color.white;
    [SerializeField] private Color infoDoorsClosedColor = Color.green;
    [SerializeField] private Color infoDoorsOpenColor = Color.red;

    [Header("Горячие клавиши")]
    [SerializeField] private bool useKeyboardShortcut = true;
    [SerializeField] private KeyCode toggleMenuKey = KeyCode.H;
    public static TrainHUD Instance { get; private set; }

    private const string InfoTextObjectName = "InfoText";
    private TMP_Text _infoText;
    private string _lastInfoText;
    private MetroLineSwitcher _lineSwitcher;
    private float _nextInfoTextLookupTime;

    public bool IsDotVisible  => showDot;
    public bool IsMenuVisible => showMenu;

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Debug.LogWarning("[TrainHUD] На сцене несколько TrainHUD — оставь один!");

        ResolveInfoText();
        UpdateInfoText();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }


    // НОВОЕ: позволяет временно отключить реакцию на клавишу (например, во время паузы)
    private bool _hotkeyActive = true;
    public bool HotkeyEnabled => _hotkeyActive;
    public void SetHotkeyActive(bool active) => _hotkeyActive = active;

    void Update()
    {
        if (Instance == null) Instance = this;

        if (useKeyboardShortcut && _hotkeyActive && Input.GetKeyDown(toggleMenuKey))
            ToggleMenu();

        UpdateInfoText();
    }

    // ---------- Публичное API ----------

    public void SetDotVisible(bool visible)  => showDot  = visible;
    public void SetMenuVisible(bool visible) => showMenu = visible;

    public void ToggleDot()  => showDot  = !showDot;
    public void ToggleMenu() => showMenu = !showMenu;

    /// <summary>Переключить всё разом (и точку, и меню).</summary>
    public void ToggleAll() { showDot = !showDot; showMenu = !showMenu; }

    /// <summary>Полностью скрыть весь UI.</summary>
    public void HideAll() { showDot = false; showMenu = false; }

    /// <summary>Показать весь UI.</summary>
    public void ShowAll() { showDot = true; showMenu = true; }

    // ---------- Отрисовка ----------

    private void OnGUI()
    {
        if (showDot)  DrawDot();
        if (showMenu) DrawMenu();
    }

    private void DrawDot()
    {
        float xMin = (Screen.width  / 2f) - (dotSize / 2f);
        float yMin = (Screen.height / 2f) - (dotSize / 2f);

        GUI.color = dotColor;
        GUI.DrawTexture(new Rect(xMin, yMin, dotSize, dotSize), Texture2D.whiteTexture);
    }

    private void DrawMenu()
    {
        // Полупрозрачная подложка (чуть выше, чтобы уместить подсказку снизу)
        GUI.color = new Color(0, 0, 0, 0.6f);
        GUI.DrawTexture(new Rect(20, 20, 300, 230), Texture2D.whiteTexture);

        // Базовый шрифт
        GUI.skin.label.fontSize = 16;
        GUI.skin.label.fontStyle = FontStyle.Bold;

        // Скорость
        GUI.color = Color.green;
        GUI.Label(new Rect(35, 30, 280, 30),
            $"СКОРОСТЬ: {TrainLever.Speed:F1} км/ч");

        // Режим тяги
        GUI.Label(new Rect(35, 60, 280, 30),
            $"РЕЖИМ: {TrainLever.LeverMode}");

        // Реверсор
        GUI.color = Color.white;
        GUI.Label(new Rect(35, 90, 280, 30),
            $"РЕВЕРСОР: {TrainReverser.ReverserMode}");

        // Двери
        GUI.color = TrainButton.LeftDoorsOpen ? Color.red : Color.green;
        GUI.Label(new Rect(35, 120, 280, 30),
            $"ЛЕВЫЕ ДВЕРИ: {(TrainButton.LeftDoorsOpen ? "ОТКРЫТЫ" : "ЗАКРЫТЫ")}");

        GUI.color = TrainButton.RightDoorsOpen ? Color.red : Color.green;
        GUI.Label(new Rect(35, 150, 280, 30),
            $"ПРАВЫЕ ДВЕРИ: {(TrainButton.RightDoorsOpen ? "ОТКРЫТЫ" : "ЗАКРЫТЫ")}");

        // Стрелка
        GUI.color = Color.cyan;
        GUI.Label(new Rect(35, 180, 280, 30),
            $"ВЫБОР СТРЕЛКИ: {(SwitchButton.WantsToTurnRight ? ">>> НАПРАВО" : "<<< НАЛЕВО")}");

        // Подсказка про H
        GUI.color = new Color(1f, 1f, 1f, 0.5f);
        GUI.skin.label.fontSize = 12;
        GUI.skin.label.fontStyle = FontStyle.Normal;
        GUI.Label(new Rect(35, 212, 280, 20),
            $"[{toggleMenuKey}] — скрыть/показать меню");
    }

    // ---------- InfoText (TextMeshPro) на активном поезде ----------

    private void UpdateInfoText()
    {
        if (_infoText == null)
        {
            if (Time.unscaledTime < _nextInfoTextLookupTime) return;
            _nextInfoTextLookupTime = Time.unscaledTime + 0.5f;

            ResolveInfoText();
            if (_infoText == null) return;
        }

        bool leftOpen = TrainButton.LeftDoorsOpen;
        bool rightOpen = TrainButton.RightDoorsOpen;

        string text =
            Colorize($"Speed: {TrainLever.Speed:F1} km/h", infoSpeedColor) + "\n" +
            Colorize($"Throttle mode: {TranslateLeverMode(TrainLever.LeverMode)}", infoModeColor) + "\n" +
            Colorize($"Reversor mode: {TranslateReverserMode(TrainReverser.Direction)}", infoReverserColor) + "\n" +
            Colorize($"Left doors: {(leftOpen ? "OPEN" : "CLOSED")}",
                leftOpen ? infoDoorsOpenColor : infoDoorsClosedColor) + "\n" +
            Colorize($"Right doors: {(rightOpen ? "OPEN" : "CLOSED")}",
                rightOpen ? infoDoorsOpenColor : infoDoorsClosedColor);

        if (text == _lastInfoText) return;
        _lastInfoText = text;

        // Меняем только текст и цвета (через rich text). Font size не трогаем.
        _infoText.text = text;
    }

    private void ResolveInfoText()
    {
        TMP_Text found = FindInfoTextIn(transform);

        if (found == null)
        {
            if (_lineSwitcher == null)
                _lineSwitcher = FindFirstObjectByType<MetroLineSwitcher>();

            if (_lineSwitcher != null && _lineSwitcher.CurrentTrain != null)
                found = FindInfoTextIn(_lineSwitcher.CurrentTrain.transform);
        }

        if (found == null)
        {
            TMP_Text[] allTexts = FindObjectsByType<TMP_Text>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < allTexts.Length; i++)
            {
                if (allTexts[i] != null && allTexts[i].gameObject.name == InfoTextObjectName)
                {
                    found = allTexts[i];
                    break;
                }
            }
        }

        if (found != _infoText)
        {
            _infoText = found;
            _lastInfoText = null;
        }
    }

    private static TMP_Text FindInfoTextIn(Transform root)
    {
        if (root == null) return null;

        TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] != null && texts[i].gameObject.name == InfoTextObjectName)
                return texts[i];
        }
        return null;
    }

    private string Colorize(string value, Color color)
    {
        if (_infoText != null && !_infoText.richText)
            return value;

        return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{value}</color>";
    }

    private static string TranslateLeverMode(string mode)
    {
        switch (mode)
        {
            case "ВЫБЕГ":                  return "COAST";
            case "ХОД - 1":                return "POWER 1";
            case "ХОД - 2":                return "POWER 2";
            case "ХОД 0":                  return "POWER 0";
            case "ТОРМОЖЕНИЕ":             return "BRAKE";
            case "БЛОК. ТЯГИ (ДВЕРИ)":     return "TRACTION BLOCKED (DOORS)";
            case "БЛОК. ТЯГИ (РЕВЕРС)":    return "TRACTION BLOCKED (REVERSER)";
            default:                       return mode;
        }
    }

    private static string TranslateReverserMode(int direction)
    {
        if (direction > 0) return "FORWARD";
        if (direction < 0) return "REVERSE";
        return "NEUTRAL";
    }
}