using UnityEngine;

/// <summary>
/// Полностью клавиатурное управление кабиной (дублёр CabinController + дополнительные действия).
/// Вешается на объект камеры рядом с CabinController.
/// Удерживайте ~ (BackQuote), чтобы увидеть подсказку по клавишам.
/// </summary>
public class CabinKeyboardController : MonoBehaviour
{
    [Header("Камера (стрелки)")]
    [SerializeField] private float lookSpeed = 90f;
    [SerializeField] private float verticalLookLimit = 60f;

    [Header("Взаимодействие")]
    [SerializeField] private float interactDistance = 5f;

    [Header("Отладка")]
    [SerializeField] private bool verboseLogging = true;

    private float rotationX = 0f;
    private float rotationY = 0f;
    private CabinControlsHintUI _hintUI;

    void Start()
    {
        rotationX = transform.localEulerAngles.x;
        rotationY = transform.localEulerAngles.y;

        _hintUI = GetComponent<CabinControlsHintUI>();
        if (_hintUI == null)
            _hintUI = gameObject.AddComponent<CabinControlsHintUI>();
        _hintUI.SetVisible(false);

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Start: obj='{name}', activeInHierarchy={gameObject.activeInHierarchy}, enabled={enabled}");
    }

    void OnDisable()
    {
        if (_hintUI != null)
            _hintUI.SetVisible(false);

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] OnDisable: obj='{name}' — клавиатурное управление отключено.");
    }

    void Update()
    {
        bool paused = IsGamePaused(out string pauseReason);

        // Подсказка по клавишам: удерживайте ~ (BackQuote). Логика та же, что и раньше.
        if (_hintUI != null)
            _hintUI.SetVisible(!paused && Input.GetKey(KeyCode.BackQuote));

        if (paused)
        {
            if (verboseLogging && AnyControlKeyPressed())
                Debug.Log($"[CabinKeyboard] Ввод ПРОИГНОРИРОВАН: {pauseReason}");
            return;
        }

        // --- Камера стрелками ---
        float h = 0f;
        float v = 0f;
        if (Input.GetKey(KeyCode.LeftArrow))  h -= 1f;
        if (Input.GetKey(KeyCode.RightArrow)) h += 1f;
        if (Input.GetKey(KeyCode.UpArrow))    v += 1f;
        if (Input.GetKey(KeyCode.DownArrow))  v -= 1f;

        if (h != 0f || v != 0f)
        {
            rotationY += h * lookSpeed * Time.deltaTime;
            rotationX -= v * lookSpeed * Time.deltaTime;
            rotationX = Mathf.Clamp(rotationX, -verticalLookLimit, verticalLookLimit);
            transform.localRotation = Quaternion.Euler(rotationX, rotationY, 0f);
        }

        // --- Тяга: 1..4 = позиции рычага -1..2 ---
        if (Input.GetKeyDown(KeyCode.Alpha1)) SetThrottle(-1, "1");
        if (Input.GetKeyDown(KeyCode.Alpha2)) SetThrottle(0,  "2");
        if (Input.GetKeyDown(KeyCode.Alpha3)) SetThrottle(1,  "3");
        if (Input.GetKeyDown(KeyCode.Alpha4)) SetThrottle(2,  "4");

        // --- Рычаг шагами (аналог скролла): R вверх / F вниз ---
        if (Input.GetKeyDown(KeyCode.R))
            StepThrottle(1, "R");
        if (Input.GetKeyDown(KeyCode.F))
            StepThrottle(-1, "F");

        // --- Реверсор: A назад / S нейтраль / D вперёд ---
        if (Input.GetKeyDown(KeyCode.A)) SetReverser(-1, "A");
        if (Input.GetKeyDown(KeyCode.S)) SetReverser(0,  "S");
        if (Input.GetKeyDown(KeyCode.D)) SetReverser(1,  "D");

        // --- Двери ---
        if (Input.GetKeyDown(KeyCode.Q)) ToggleDoors(true, "Q");
        if (Input.GetKeyDown(KeyCode.E)) ToggleDoors(false, "E");

        // --- Стрелка ---
        if (Input.GetKeyDown(KeyCode.T)) ToggleSwitch("T");

        // --- Сцепка / расцепка ---
        if (Input.GetKeyDown(KeyCode.G)) UseCoupling("Couple", "G");
        if (Input.GetKeyDown(KeyCode.B)) UseCoupling("Decouple", "B");

        // --- Взаимодействие с IClickable по центру экрана (аналог ЛКМ) ---
        if (Input.GetKeyDown(KeyCode.Space)) ProcessInteract();
    }

    // -------------------------------------------------------------------
    //  Действия
    // -------------------------------------------------------------------
    private TrainLever FindLever()
    {
        return TrainLever.Instance != null ? TrainLever.Instance : FindFirstObjectByType<TrainLever>();
    }

    private void SetThrottle(int position, string key)
    {
        TrainLever lever = FindLever();
        if (lever == null)
        {
            Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: TrainLever не найден на сцене!");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Клавиша {key}: SetPosition({position})");
        lever.SetPosition(position);
    }

    private void StepThrottle(int direction, string key)
    {
        TrainLever lever = FindLever();
        if (lever == null)
        {
            Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: TrainLever не найден на сцене!");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Клавиша {key}: ChangePosition({direction})");
        lever.ChangePosition(direction);
    }

    private void SetReverser(int position, string key)
    {
        TrainReverser reverser = FindFirstObjectByType<TrainReverser>();
        if (reverser == null)
        {
            Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: TrainReverser не найден на сцене!");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Клавиша {key}: SetReverserPosition({position})");
        reverser.SetReverserPosition(position);
    }

    private void ToggleDoors(bool left, string key)
    {
        string wantedName = left ? "B_Left" : "B_Right";
        TrainButton[] buttons = FindObjectsByType<TrainButton>(FindObjectsSortMode.None);
        foreach (TrainButton button in buttons)
        {
            if (button != null && button.ButtonName == wantedName)
            {
                if (verboseLogging)
                    Debug.Log($"[CabinKeyboard] Клавиша {key}: нажатие '{button.name}' ({wantedName})");
                button.OnClick();
                return;
            }
        }

        // Резерв: кнопка не найдена — переключаем состояние дверей напрямую
        Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: TrainButton '{wantedName}' не найден — переключаю двери напрямую.");
        if (left) TrainButton.LeftDoorsOpen = !TrainButton.LeftDoorsOpen;
        else      TrainButton.RightDoorsOpen = !TrainButton.RightDoorsOpen;

        TrainDoorsController controller = TrainDoorsController.Instance != null
            ? TrainDoorsController.Instance
            : FindFirstObjectByType<TrainDoorsController>();
        if (controller != null) controller.SyncDoorStateFromButtons();
        Debug.Log($"[CabinKeyboard] Двери: лев.={TrainButton.LeftDoorsOpen}, прав.={TrainButton.RightDoorsOpen}");
    }

    private void ToggleSwitch(string key)
    {
        SwitchButton sw = FindFirstObjectByType<SwitchButton>();
        if (sw == null)
        {
            Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: SwitchButton не найден на сцене!");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Клавиша {key}: нажатие стрелки '{sw.name}'");
        sw.OnClick();
    }

    private void UseCoupling(string action, string key)
    {
        CouplingButton[] buttons = FindObjectsByType<CouplingButton>(FindObjectsSortMode.None);
        foreach (CouplingButton button in buttons)
        {
            if (button != null && button.CouplingAction == action)
            {
                if (verboseLogging)
                    Debug.Log($"[CabinKeyboard] Клавиша {key}: сцепка '{button.name}' ({action})");
                button.OnClick();
                return;
            }
        }

        Debug.LogWarning($"[CabinKeyboard] Клавиша {key}: CouplingButton с действием '{action}' не найден!");
    }

    private void ProcessInteract()
    {
        Camera cam = GetComponent<Camera>();
        if (cam == null)
        {
            Debug.LogWarning("[CabinKeyboard] Space: на объекте нет Camera!");
            return;
        }

        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        if (!Physics.Raycast(ray, out RaycastHit hit, interactDistance))
        {
            if (verboseLogging)
                Debug.Log($"[CabinKeyboard] Space: луч ни во что не попал за {interactDistance} м.");
            return;
        }

        IClickable clickable = hit.collider.GetComponentInParent<IClickable>();
        if (clickable == null)
        {
            if (verboseLogging)
                Debug.Log($"[CabinKeyboard] Space: '{hit.collider.name}' не имеет IClickable.");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinKeyboard] Space: OnClick() на '{hit.collider.name}'");
        clickable.OnClick();
    }

    // -------------------------------------------------------------------
    //  Вспомогательное
    // -------------------------------------------------------------------
    private static bool IsGamePaused(out string reason)
    {
        var pause = PauseMenu.PauseMenuController.Instance;
        if (pause != null && pause.IsPaused)
        {
            reason = $"PauseMenu.IsPaused=true (IsBusy={pause.IsBusy})";
            return true;
        }

        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen)
        {
            reason = "MetroNavigator.IsFullMapOpen=true";
            return true;
        }

        reason = "not paused";
        return false;
    }

    private static bool AnyControlKeyPressed()
    {
        return Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Alpha2) ||
               Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Alpha4) ||
               Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.F) ||
               Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.S) ||
               Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.Q) ||
               Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.T) ||
               Input.GetKeyDown(KeyCode.G) || Input.GetKeyDown(KeyCode.B) ||
               Input.GetKeyDown(KeyCode.Space);
    }
}
