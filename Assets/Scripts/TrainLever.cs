using UnityEngine;

public class TrainLever : MonoBehaviour
{
    [Header("Параметры позиции рычага")]
    public int currentPosition = 0;
    public float angleStep = 20f;

    [Header("Параметры скорости (локальные)")]
    public float currentSpeed = 0f;
    public float maxSpeed = 80f;

    [Header("Точка и ось вращения")]
    [SerializeField] private Transform pivotPoint;
    [SerializeField] private Vector3 rotationAxis = Vector3.right; // локальная ось X

    [Header("Отладка")]
    [Tooltip("Подробные логи рычага/тяги только при смене состояния.")]
    [SerializeField] private bool verboseLogging = true;

    private Vector3 initialLocalPosition;
    private Quaternion initialLocalRotation;
    private int lastLoggedPosition = int.MinValue;
    private string lastLoggedMode;
    private bool lastLoggedMoving;

    // Статические поля — доступны из других скриптов
    public static float Speed = 0f;
    public static string LeverMode = "ВЫБЕГ";

    // Статическая ссылка на единственный экземпляр рычага
    public static TrainLever Instance { get; private set; }

    void Awake()
    {
        // Регистрируем себя как единственный Instance
        if (Instance == null)
        {
            Instance = this;
            if (verboseLogging)
                Debug.Log($"[TrainLever] Awake: Instance = '{name}' (instanceID={GetInstanceID()})");
        }
        else
        {
            Debug.LogWarning($"[TrainLever] Обнаружено несколько TrainLever на сцене! " +
                             $"Instance='{Instance.name}', этот='{name}' — скролл может менять НЕ тот рычаг, " +
                             $"который задаёт Speed!");
        }
    }

    void Start()
    {
        initialLocalPosition = transform.localPosition;
        initialLocalRotation = transform.localRotation;

        if (verboseLogging)
            Debug.Log($"[TrainLever] Start: '{name}', currentPosition={currentPosition}, " +
                      $"currentSpeed={currentSpeed:F2}, maxSpeed={maxSpeed}, pivot={(pivotPoint != null ? pivotPoint.name : "NULL")}");
    }

    // Находим общее количество прицепленных вагонов в цепочке
    int GetTotalCarsCount()
    {
        int count = 1;
        var movement = FindFirstObjectByType<TrainMovement>();
        if (movement == null) return count;
        TrainCar current = movement.GetComponent<TrainCar>();
        while (current != null && current.attachedRearCar != null)
        {
            count++;
            current = current.attachedRearCar;
        }
        return count;
    }

    /// <summary>
    /// Принудительно обнуляет скорость и возвращает рычаг в нейтраль.
    /// Используется при упоре в тупик. Вызывается статически из TrainMovement.
    /// </summary>
    public static void ForceStop()
    {
        if (Instance == null)
        {
            Debug.LogWarning("[TrainLever] ForceStop: Instance не найден!");
            Speed = 0f;
            LeverMode = "ХОД 0";
            return;
        }

        Debug.Log($"[TrainLever] ForceStop: было currentPosition={Instance.currentPosition}, " +
                  $"currentSpeed={Instance.currentSpeed:F2}, Speed={Speed:F2}");

        // Сбрасываем нестатические поля через Instance
        Instance.currentPosition = 0;
        Instance.currentSpeed = 0f;
        Instance.UpdateLeverVisual(); // чтобы рычаг визуально вернулся в нейтраль

        // Сбрасываем статические поля
        Speed = 0f;
        LeverMode = "ХОД 0";

        Debug.Log("[TrainLever] Принудительная остановка — рычаг в нуле.");
    }

    void Update()
    {
        bool anyDoorOpen = TrainButton.LeftDoorsOpen || TrainButton.RightDoorsOpen;

        // --- ИНЖЕНЕРНАЯ БЕЗОПАСНОСТЬ: ДВЕРИ ---
        if (anyDoorOpen && currentPosition > 0)
        {
            currentPosition = 0;
            UpdateLeverVisual();
            Debug.LogWarning($"[TrainLever] БЛОКИРОВКА ТЯГИ: Двери открыты! " +
                             $"currentPosition сброшен в 0 (left={TrainButton.LeftDoorsOpen}, right={TrainButton.RightDoorsOpen}).");
        }

        // --- ИНЖЕНЕРНАЯ БЕЗОПАСНОСТЬ: РЕВЕРСОР ---
        if (TrainReverser.Direction == 0 && currentPosition > 0)
        {
            currentPosition = 0;
            UpdateLeverVisual();
            Debug.LogWarning($"[TrainLever] БЛОКИРОВКА ТЯГИ: Реверсор в НЕЙТРАЛИ! currentPosition сброшен в 0.");
        }

        // Настройка текста для табло
        if (anyDoorOpen && currentPosition == 0)
        {
            LeverMode = "БЛОК. ТЯГИ (ДВЕРИ)";
        }
        else if (TrainReverser.Direction == 0 && currentPosition > 0)
        {
            LeverMode = "БЛОК. ТЯГИ (РЕВЕРС)";
        }
        else
        {
            switch (currentPosition)
            {
                case 2: LeverMode = "ХОД - 2"; break;
                case 1: LeverMode = "ХОД - 1"; break;
                case 0: LeverMode = "ВЫБЕГ"; break;
                case -1: LeverMode = "ТОРМОЖЕНИЕ"; break;
            }
        }

        // Симуляция изменения скорости
        switch (currentPosition)
        {
            case 2:  currentSpeed += 2.5f * Time.deltaTime; break;
            case 1:  currentSpeed += 1.2f * Time.deltaTime; break;
            case 0:  currentSpeed -= 0.1f * Time.deltaTime; break;
            case -1: currentSpeed -= 4.0f * Time.deltaTime; break;
        }

        currentSpeed = Mathf.Clamp(currentSpeed, 0f, maxSpeed);
        if (currentSpeed < 0.01f) currentSpeed = 0f;
        Speed = currentSpeed;

        bool isMoving = currentSpeed > 0.01f;
        if (verboseLogging && (currentPosition != lastLoggedPosition || LeverMode != lastLoggedMode || isMoving != lastLoggedMoving))
        {
            lastLoggedPosition = currentPosition;
            lastLoggedMode = LeverMode;
            if (isMoving != lastLoggedMoving)
                Debug.Log(isMoving
                    ? $"[TrainLever] Движение НАЧАЛОСЬ: pos={currentPosition}, mode='{LeverMode}', speed={currentSpeed:F2}"
                    : $"[TrainLever] Поезд ОСТАНОВЛЕН: pos={currentPosition}, mode='{LeverMode}', speed={currentSpeed:F2}");
            lastLoggedMoving = isMoving;
            Debug.Log($"[TrainLever] Состояние изменилось: pos={currentPosition}, mode='{LeverMode}', " +
                      $"speed={currentSpeed:F2}, Speed(static)={Speed:F2}");
        }
    }

    public void ChangePosition(int direction)
    {
        if (verboseLogging)
            Debug.Log($"[TrainLever] ChangePosition({direction}) вызван на '{name}' " +
                      $"(isInstance={this == Instance}, was={currentPosition}, speed={currentSpeed:F2}, " +
                      $"doorsL={TrainButton.LeftDoorsOpen}, doorsR={TrainButton.RightDoorsOpen}, reverser={TrainReverser.Direction})");

        ApplyPosition(currentPosition + direction, "ChangePosition");
    }

    /// <summary>Установить рычаг напрямую в позицию -1..2 (например, клавишами 1-4).</summary>
    public void SetPosition(int position)
    {
        if (verboseLogging)
            Debug.Log($"[TrainLever] SetPosition({position}) вызван на '{name}' " +
                      $"(isInstance={this == Instance}, was={currentPosition}, speed={currentSpeed:F2})");

        ApplyPosition(position, "SetPosition");
    }

    private void ApplyPosition(int position, string source)
    {
        int newPosition = Mathf.Clamp(position, -1, 2);
        if (newPosition == currentPosition)
        {
            if (verboseLogging)
                Debug.Log($"[TrainLever] {source}: БЕЗ ИЗМЕНЕНИЙ — позиция уже {currentPosition} " +
                          $"(запрошено {position}).");
            return;
        }

        int oldPosition = currentPosition;
        currentPosition = newPosition;
        UpdateLeverVisual();

        if (verboseLogging)
            Debug.Log($"[TrainLever] {source}: {oldPosition} -> {currentPosition} (mode='{LeverMode}').");

        if (currentPosition > 0 && (TrainButton.LeftDoorsOpen || TrainButton.RightDoorsOpen))
            Debug.LogWarning("[TrainLever] Внимание: рычаг поднят при открытых дверях — в следующем Update тяга будет сброшена!");
        if (currentPosition > 0 && TrainReverser.Direction == 0)
            Debug.LogWarning("[TrainLever] Внимание: рычаг поднят при реверсоре в нейтрали — в следующем Update тяга будет сброшена!");
    }

    private void UpdateLeverVisual()
    {
        float targetAngle = currentPosition * angleStep;

        // Возвращаем рычаг в исходное локальное состояние перед расчётом нового угла
        transform.localPosition = initialLocalPosition;
        transform.localRotation = initialLocalRotation;

        if (pivotPoint != null)
        {
            // Переводим локальную ось пивота в мировые координаты для RotateAround
            Vector3 worldAxis = pivotPoint.TransformDirection(rotationAxis.normalized);
            transform.RotateAround(pivotPoint.position, worldAxis, targetAngle);
        }
        else
        {
            // Запасной вариант, если точка опоры не назначена
            transform.localRotation = initialLocalRotation *
                Quaternion.AngleAxis(targetAngle, rotationAxis.normalized);
        }
    }
}