using UnityEngine;

public class CabinController : MonoBehaviour
{
    private Camera cam;

    [Header("Настройки обзора")]
    [SerializeField] private float mouseSensitivity = 2f;
    [SerializeField] private float verticalLookLimit = 60f;

    [Header("Отладка")]
    [Tooltip("Максимально подробные логи скролла/рычага/реверсора.")]
    [SerializeField] private bool verboseLogging = true;

    private float rotationX = 0f;
    private float rotationY = 0f;

    void Start()
    {
        cam = GetComponent<Camera>();

        if (verboseLogging)
            Debug.Log($"[CabinController] Start: obj='{name}', cam={(cam != null ? cam.name : "NULL")}, " +
                      $"activeInHierarchy={gameObject.activeInHierarchy}, enabled={enabled}");

        if (cam == null)
            Debug.LogError("[CabinController] На объекте нет Camera! Raycast для клика/скролла невозможен.");

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        rotationX = transform.localEulerAngles.x;
        rotationY = transform.localEulerAngles.y;
    }

    void OnDisable()
    {
        if (verboseLogging)
            Debug.Log($"[CabinController] OnDisable: obj='{name}' — камера выключена, ввод (скролл) НЕ обрабатывается!");
    }

    void OnEnable()
    {
        if (verboseLogging && Time.frameCount > 1)
            Debug.Log($"[CabinController] OnEnable: obj='{name}' — ввод снова обрабатывается.");
    }

    void Update()
    {
        // Всегда читаем скролл до любых early-return, чтобы он не терялся молча.
        float scroll = Input.GetAxis("Mouse ScrollWheel");

        // Пока пауза открыта — не крутим камеру, не кликаем, не скроллим.
        if (IsGamePaused(out string pauseReason))
        {
            if (verboseLogging && scroll != 0f)
                Debug.Log($"[CabinController] Скролл {scroll:+0.###;-0.###} ПРОИГНОРИРОВАН: {pauseReason} " +
                          $"(timeScale={Time.timeScale:F2}, frame={Time.frameCount})");
            return;
        }

        // 1. Вращение камеры
        float sensitivity = mouseSensitivity * PauseMenu.PauseMenuUIBuilder.InputSensitivity;
        rotationY += Input.GetAxis("Mouse X") * sensitivity;
        rotationX -= Input.GetAxis("Mouse Y") * sensitivity;
        rotationX = Mathf.Clamp(rotationX, -verticalLookLimit, verticalLookLimit);
        transform.localRotation = Quaternion.Euler(rotationX, rotationY, 0f);

        // 2. Клик по IClickable
        if (Input.GetMouseButtonDown(0))
            ProcessClick();

        // 3. Скролл по рычагу / реверсору
        ProcessLeverScroll(scroll);
    }

    private static bool IsGamePaused(out string reason)
    {
        var pause = PauseMenu.PauseMenuController.Instance;
        if (pause != null && pause.IsPaused)
        {
            reason = $"PauseMenu.IsPaused=true (IsBusy={pause.IsBusy})";
            return true;
        }

        // НОВОЕ: при открытой большой карте навигатора — не управляем камерой
        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen)
        {
            reason = "MetroNavigator.IsFullMapOpen=true";
            return true;
        }

        reason = "not paused";
        return false;
    }

    private void ProcessClick()
    {
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        RaycastHit hit;

        Debug.DrawRay(ray.origin, ray.direction * 2.0f, Color.red, 1f);

        if (Physics.Raycast(ray, out hit, 5.0f))
        {
            Debug.Log($"Наведение на объект: {hit.collider.gameObject.name}");

            IClickable clickable = hit.collider.GetComponent<IClickable>();
            if (clickable != null)
                clickable.OnClick();
            else
                Debug.LogWarning($"На объекте {hit.collider.gameObject.name} нет IClickable!");
        }
        else
        {
            Debug.Log("Клик мимо цели (Raycast не попал).");
        }
    }

    private void ProcessLeverScroll(float scroll)
    {
        if (scroll == 0f) return;

        if (verboseLogging)
            Debug.Log($"[CabinController] СКРОЛЛ {scroll:+0.###;-0.###} (frame={Time.frameCount}, " +
                      $"cursorLock={Cursor.lockState}, cursorVisible={Cursor.visible})");

        if (cam == null)
        {
            Debug.LogError("[CabinController] Скролл есть, но cam == null — raycast невозможен!");
            return;
        }

        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        RaycastHit hit;

        if (!Physics.Raycast(ray, out hit, 5.0f))
        {
            if (verboseLogging)
                Debug.Log("[CabinController] Скролл: луч из центра экрана НИ ВО ЧТО не попал за 5 м " +
                          $"(origin={ray.origin}, dir={ray.direction}). Проверь прицел/дистанцию/коллайдеры.");
            return;
        }

        if (verboseLogging)
            Debug.Log($"[CabinController] Скролл попал в '{GetPath(hit.collider.transform)}' " +
                      $"(collider={hit.collider.GetType().Name}, dist={hit.distance:F2} м, " +
                      $"layer={LayerMask.LayerToName(hit.collider.gameObject.layer)})");

        // Ищем компонент и на самом коллайдере, и в родителях (коллайдер часто на дочернем объекте)
        TrainLever lever = hit.collider.GetComponentInParent<TrainLever>();
        if (lever != null)
        {
            int dir = scroll > 0f ? 1 : -1;
            if (verboseLogging)
                Debug.Log($"[CabinController] -> TrainLever найден на '{lever.name}' " +
                          $"(isInstance={lever == TrainLever.Instance}), вызываю ChangePosition({dir})");
            lever.ChangePosition(dir);
            return;
        }

        TrainReverser reverser = hit.collider.GetComponentInParent<TrainReverser>();
        if (reverser != null)
        {
            int dir = scroll > 0f ? 1 : -1;
            if (verboseLogging)
                Debug.Log($"[CabinController] -> TrainReverser найден на '{reverser.name}', " +
                          $"вызываю ChangeReverserPosition({dir})");
            reverser.ChangeReverserPosition(dir);
            return;
        }

        Debug.LogWarning($"[CabinController] Скролл попал в '{GetPath(hit.collider.transform)}', " +
                         "но ни на нём, ни у родителей нет TrainLever/TrainReverser!");
    }

    private static string GetPath(Transform t)
    {
        if (t == null) return "<null>";
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}