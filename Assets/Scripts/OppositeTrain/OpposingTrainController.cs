using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[DisallowMultipleComponent]
public class OpposingTrainController : MonoBehaviour
{
    public enum TrainState
    {
        Idle,
        Approaching,
        StoppedAtStation,
        DoorsOpening,
        BoardingAndAlighting,
        DoorsClosing,
        Departing,
        Finished
    }

    [Header("Состав и движение")]
    [Tooltip("Вагоны поезда от головы к хвосту. Если пусто — соберутся автоматически из детей.")]
    [SerializeField] private List<TrainCar> cars = new List<TrainCar>();

    [Tooltip("Крейсерская скорость движения (км/ч).")]
    [Min(1f)]
    [SerializeField] private float cruiseSpeedKmh = 45f;

    [Tooltip("Плавность разгона и торможения (м/с²).")]
    [Min(0.1f)]
    [SerializeField] private float accelerationMps2 = 2.5f;

    [Tooltip("Плавность поворота вагонов по направлению пути.")]
    [Min(0.1f)]
    [SerializeField] private float rotationLerpSpeed = 8f;

    [Tooltip("Фиксировать координату Y вагонов (берётся из стартовой позиции головы).")]
    [SerializeField] private bool lockY = true;

    [Header("Тайминги на станции")]
    [Tooltip("Время стоянки с открытыми дверями перед закрытием (сек). 2.5 минуты = 150 сек.")]
    [Min(0f)]
    [SerializeField] private float dwellDurationSeconds = 150f;

    [Tooltip("Длительность анимации открытия/закрытия дверей (сек), если не используется мгновенный переключатель.")]
    [Min(0.05f)]
    [SerializeField] private float doorTransitionDuration = 1.5f;

    [Header("Двери (опционально)")]
    [Tooltip("Если заданы — при открытии/закрытии будут переключаться эти объекты/аниматоры.")]
    [SerializeField] private OpposingTrainDoorBridge[] doorBridges;

    [Header("Люди (заглушка для вашей реализации)")]
    [Tooltip("Вызывается в момент открытия дверей на станции — сюда можно подключить спавн/выход пассажиров.")]
    public UnityEvent onPassengersStart;

    [Tooltip("Вызывается перед закрытием дверей.")]
    public UnityEvent onPassengersStop;

    [Header("Завершение маршрута")]
    [Tooltip("Уничтожить поезд, когда он дойдёт до конца цепочки маркеров или проедет заданную дистанцию после отправления.")]
    [SerializeField] private bool destroyAtEndOfTrack = true;

    [Tooltip("Задержка перед уничтожением после достижения конца пути (сек).")]
    [Min(0f)]
    [SerializeField] private float destroyDelaySeconds = 2f;

    [Header("Debug")]
    [SerializeField] private bool logVerbose = false;

    public TrainState CurrentState { get; private set; } = TrainState.Idle;
    public float CurrentSpeedMps { get; private set; }
    public bool AreDoorsOpen { get; private set; }

    public event Action<OpposingTrainController> OnArrivedAtStation;
    public event Action<OpposingTrainController> OnDepartedStation;
    public event Action<OpposingTrainController> OnCompleted;

    private readonly List<TrainTrackMarker> routeMarkers = new List<TrainTrackMarker>();
    private readonly List<Vector3> trailPoints = new List<Vector3>();
    private readonly List<float> trailDistances = new List<float>();

    private float[] carOffsets;
    private float trainLength;
    private float trainY;

    private int currentSegmentIndex;
    private float segmentLength;
    private float segmentProgress;

    private bool hasStopTarget;
    private float stopTargetPathDistance;
    private float arrivalDelayOffsetSeconds;
    private float plannedArrivalTime;
    private bool hasPlannedArrival;

    private Coroutine stationRoutine;
    private bool initialized;

    // === SOUND ===
    private TrainSoundController soundController;

    private void Awake()
    {
        if (cars.Count == 0)
            cars.AddRange(GetComponentsInChildren<TrainCar>());

        if (doorBridges == null || doorBridges.Length == 0)
            doorBridges = GetComponentsInChildren<OpposingTrainDoorBridge>(true);
    }

    private void Start()
    {
        // === SOUND ===
        if (cars.Count > 0 && cars[0] != null)
            soundController = TrainSoundController.EnsureOn(cars[0].gameObject);

        if (!initialized && routeMarkers.Count >= 2)
            InitializeMovement();
    }

    public void InitializeRoute(
        IList<TrainTrackMarker> orderedMarkersAlongTravel,
        int startMarkerIndex,
        TrainTrackMarker stationStopMarker,
        float arrivalOffsetSeconds)
    {
        routeMarkers.Clear();
        if (orderedMarkersAlongTravel != null)
        {
            for (int i = 0; i < orderedMarkersAlongTravel.Count; i++)
            {
                if (orderedMarkersAlongTravel[i] != null)
                    routeMarkers.Add(orderedMarkersAlongTravel[i]);
            }
        }

        if (routeMarkers.Count < 2)
        {
            Debug.LogError("[OpposingTrainController] Недостаточно маркеров для построения маршрута.", this);
            return;
        }

        startMarkerIndex = Mathf.Clamp(startMarkerIndex, 0, routeMarkers.Count - 2);
        arrivalDelayOffsetSeconds = arrivalOffsetSeconds;

        SetupCarsAndTrail(startMarkerIndex);
        ComputeStopTargetDistance(stationStopMarker);

        initialized = true;
        CurrentState = TrainState.Approaching;

        // === SOUND ===
        if (cars.Count > 0 && cars[0] != null)
            soundController = TrainSoundController.EnsureOn(cars[0].gameObject);

        if (logVerbose)
        {
            Debug.Log($"[OpposingTrainController] Инициализирован '{name}'. Старт с маркера #{startMarkerIndex} " +
                      $"({routeMarkers[startMarkerIndex].name}), сдвиг прибытия: {arrivalDelayOffsetSeconds:+0.0;-0.0;0.0} сек.", this);
        }
    }

    private void SetupCarsAndTrail(int startIdx)
    {
        if (cars.Count == 0)
            cars.AddRange(GetComponentsInChildren<TrainCar>());

        foreach (var c in cars)
            if (c != null) c.ParentTrain = null;

        carOffsets = new float[cars.Count];
        carOffsets[0] = 0f;
        for (int i = 1; i < cars.Count; i++)
        {
            carOffsets[i] = carOffsets[i - 1] +
                Vector3.Distance(cars[i - 1].transform.position, cars[i].transform.position);
        }
        trainLength = cars.Count > 0 ? carOffsets[cars.Count - 1] : 0f;
        trainY = cars.Count > 0 ? cars[0].transform.position.y : transform.position.y;

        currentSegmentIndex = startIdx;
        Vector3 pA = routeMarkers[currentSegmentIndex].transform.position;
        Vector3 pB = routeMarkers[currentSegmentIndex + 1].transform.position;
        segmentLength = Mathf.Max(0.001f, Vector3.Distance(pA, pB));
        segmentProgress = 0f;

        var backChain = new List<Vector3> { pA };
        float neededBack = trainLength + 5f;
        float accumulated = 0f;
        int idx = currentSegmentIndex;

        while (accumulated < neededBack && idx > 0)
        {
            Vector3 prev = routeMarkers[idx - 1].transform.position;
            Vector3 cur = routeMarkers[idx].transform.position;
            float d = Vector3.Distance(prev, cur);
            backChain.Insert(0, prev);
            accumulated += d;
            idx--;
        }

        if (accumulated < neededBack && backChain.Count >= 2)
        {
            Vector3 backDir = (backChain[0] - backChain[1]).normalized;
            if (backDir.sqrMagnitude < 0.0001f)
                backDir = -(pB - pA).normalized;
            backChain.Insert(0, backChain[0] + backDir * (neededBack - accumulated));
        }

        trailPoints.Clear();
        trailDistances.Clear();
        float dist = 0f;
        for (int i = 0; i < backChain.Count; i++)
        {
            if (i > 0)
                dist += Vector3.Distance(backChain[i - 1], backChain[i]);
            trailPoints.Add(backChain[i]);
            trailDistances.Add(dist);
        }

        UpdateCarsTransform();
    }

    private void ComputeStopTargetDistance(TrainTrackMarker stationStopMarker)
    {
        hasStopTarget = false;
        if (stationStopMarker == null || routeMarkers.Count < 2) return;

        int stopIdx = routeMarkers.IndexOf(stationStopMarker);
        if (stopIdx < 0)
        {
            float bestDist = float.MaxValue;
            for (int i = 0; i < routeMarkers.Count; i++)
            {
                float d = Vector3.Distance(routeMarkers[i].transform.position, stationStopMarker.transform.position);
                if (d < bestDist) { bestDist = d; stopIdx = i; }
            }
        }

        if (stopIdx <= currentSegmentIndex) return;

        float distToStop = 0f;
        for (int i = currentSegmentIndex; i < stopIdx; i++)
        {
            distToStop += Vector3.Distance(routeMarkers[i].transform.position, routeMarkers[i + 1].transform.position);
        }

        float currentHeadDist = GetCurrentHeadPathDistance();
        stopTargetPathDistance = currentHeadDist + distToStop;
        hasStopTarget = true;

        float cruiseMps = cruiseSpeedKmh / 3.6f;
        float estimatedTravelTime = cruiseMps > 0.01f ? distToStop / cruiseMps : 0f;
        plannedArrivalTime = Time.time + Mathf.Max(0.5f, estimatedTravelTime + arrivalDelayOffsetSeconds);
        hasPlannedArrival = true;
    }

    private void InitializeMovement()
    {
        if (cars.Count == 0)
            cars.AddRange(GetComponentsInChildren<TrainCar>());
        trainY = cars.Count > 0 ? cars[0].transform.position.y : transform.position.y;
        initialized = true;
    }

    private void Update()
    {
        if (!initialized || CurrentState == TrainState.Finished) return;

        float targetSpeedMps = ComputeDesiredSpeedMps();
        float maxDelta = accelerationMps2 * Time.deltaTime;
        CurrentSpeedMps = Mathf.MoveTowards(CurrentSpeedMps, targetSpeedMps, maxDelta);

        // === SOUND ===
        if (soundController != null) soundController.SetSpeed(CurrentSpeedMps * 3.6f);

        float ds = CurrentSpeedMps * Time.deltaTime;
        if (ds > 0.00001f)
            AdvanceAlongRoute(ds);

        UpdateCarsTransform();

        if (CurrentState == TrainState.Approaching && hasStopTarget)
        {
            float headDist = GetCurrentHeadPathDistance();
            float remaining = stopTargetPathDistance - headDist;

            if (remaining <= 0.15f && CurrentSpeedMps <= 0.25f)
            {
                CurrentSpeedMps = 0f;
                hasStopTarget = false;
                BeginStationStopSequence();
            }
        }
    }

    private float ComputeDesiredSpeedMps()
    {
        float cruiseMps = cruiseSpeedKmh / 3.6f;

        if (CurrentState == TrainState.Approaching)
        {
            if (!hasStopTarget) return cruiseMps;

            float headDist = GetCurrentHeadPathDistance();
            float remaining = Mathf.Max(0f, stopTargetPathDistance - headDist);

            if (hasPlannedArrival)
            {
                float timeLeft = plannedArrivalTime - Time.time;
                if (timeLeft > 0.25f && remaining > 0.5f)
                {
                    float requiredSpeed = remaining / timeLeft;
                    cruiseMps = Mathf.Clamp(requiredSpeed, cruiseMps * 0.25f, cruiseMps * 1.65f);
                }
                else if (timeLeft <= 0.25f)
                {
                    cruiseMps = Mathf.Max(cruiseMps, remaining / 0.25f);
                }
            }

            float brakingDistance = (CurrentSpeedMps * CurrentSpeedMps) / (2f * Mathf.Max(0.1f, accelerationMps2));
            if (remaining <= brakingDistance + 0.5f)
            {
                float safeSpeed = Mathf.Sqrt(Mathf.Max(0f, 2f * accelerationMps2 * Mathf.Max(0f, remaining - 0.1f)));
                return Mathf.Min(cruiseMps, safeSpeed);
            }

            return cruiseMps;
        }

        if (CurrentState == TrainState.Departing)
        {
            return cruiseMps;
        }

        return 0f;
    }

    private void AdvanceAlongRoute(float amount)
    {
        int guard = 0;
        while (amount > 0f && guard++ < 200)
        {
            if (currentSegmentIndex >= routeMarkers.Count - 1)
            {
                CurrentSpeedMps = 0f;
                CompleteRoute();
                return;
            }

            float distToNext = (1f - segmentProgress) * segmentLength;
            if (amount < distToNext)
            {
                segmentProgress += amount / segmentLength;
                amount = 0f;
            }
            else
            {
                amount -= distToNext;
                Vector3 nextPos = routeMarkers[currentSegmentIndex + 1].transform.position;
                trailPoints.Add(nextPos);
                trailDistances.Add(trailDistances[trailDistances.Count - 1] + segmentLength);

                currentSegmentIndex++;
                if (currentSegmentIndex >= routeMarkers.Count - 1)
                {
                    segmentProgress = 1f;
                    CurrentSpeedMps = 0f;
                    CompleteRoute();
                    return;
                }

                Vector3 pA = routeMarkers[currentSegmentIndex].transform.position;
                Vector3 pB = routeMarkers[currentSegmentIndex + 1].transform.position;
                segmentLength = Mathf.Max(0.001f, Vector3.Distance(pA, pB));
                segmentProgress = 0f;
            }
        }
    }

    private void BeginStationStopSequence()
    {
        if (stationRoutine != null)
            StopCoroutine(stationRoutine);

        stationRoutine = StartCoroutine(StationStopRoutine());
    }

    private IEnumerator StationStopRoutine()
    {
        CurrentState = TrainState.StoppedAtStation;
        OnArrivedAtStation?.Invoke(this);

        // === SOUND ===
        if (soundController != null) soundController.SetSpeed(0f);

        if (logVerbose)
            Debug.Log($"[OpposingTrainController] '{name}' прибыл на станцию. Открываю двери.", this);

        CurrentState = TrainState.DoorsOpening;
        SetDoorsState(true);
        if (doorTransitionDuration > 0f)
            yield return new WaitForSeconds(doorTransitionDuration);

        CurrentState = TrainState.BoardingAndAlighting;
        StartPassengersLogic();

        float waitAfterDoors = Mathf.Max(0f, dwellDurationSeconds - doorTransitionDuration);
        if (waitAfterDoors > 0f)
            yield return new WaitForSeconds(waitAfterDoors);

        StopPassengersLogic();

        CurrentState = TrainState.DoorsClosing;
        SetDoorsState(false);
        if (doorTransitionDuration > 0f)
            yield return new WaitForSeconds(doorTransitionDuration);

        CurrentState = TrainState.Departing;
        OnDepartedStation?.Invoke(this);

        if (logVerbose)
            Debug.Log($"[OpposingTrainController] '{name}' закрыл двери и плавно набирает скорость.", this);

        stationRoutine = null;
    }

    protected virtual void StartPassengersLogic()
    {
        onPassengersStart?.Invoke();
    }

    protected virtual void StopPassengersLogic()
    {
        onPassengersStop?.Invoke();
    }

    private void SetDoorsState(bool open)
    {
        AreDoorsOpen = open;
        if (doorBridges == null) return;

        for (int i = 0; i < doorBridges.Length; i++)
        {
            if (doorBridges[i] != null)
                doorBridges[i].SetDoorsOpen(open);
        }
    }

    private void CompleteRoute()
    {
        if (CurrentState == TrainState.Finished) return;
        CurrentState = TrainState.Finished;
        OnCompleted?.Invoke(this);

        if (destroyAtEndOfTrack)
            Destroy(gameObject, destroyDelaySeconds);
    }

    private float GetCurrentHeadPathDistance()
    {
        if (trailDistances.Count == 0) return 0f;
        return trailDistances[trailDistances.Count - 1] + segmentProgress * segmentLength;
    }

    private void UpdateCarsTransform()
    {
        if (cars.Count == 0 || trailDistances.Count == 0) return;

        float headPathDist = GetCurrentHeadPathDistance();

        for (int i = 0; i < cars.Count; i++)
        {
            if (cars[i] == null) continue;
            float targetDist = headPathDist - carOffsets[i];
            SamplePathAtDistance(targetDist, out Vector3 pos, out Vector3 fwd);

            if (lockY) pos.y = trainY;

            cars[i].transform.position = pos;
            if (fwd.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(fwd, Vector3.up);
                cars[i].transform.rotation = Quaternion.Slerp(
                    cars[i].transform.rotation, targetRot, Time.deltaTime * rotationLerpSpeed);
            }
        }
    }

    private void SamplePathAtDistance(float d, out Vector3 pos, out Vector3 fwd)
    {
        float lastTrailDist = trailDistances[trailDistances.Count - 1];

        if (d >= lastTrailDist && currentSegmentIndex < routeMarkers.Count - 1)
        {
            Vector3 a = routeMarkers[currentSegmentIndex].transform.position;
            Vector3 b = routeMarkers[currentSegmentIndex + 1].transform.position;
            float t = segmentLength > 0.0001f ? Mathf.Clamp01((d - lastTrailDist) / segmentLength) : 0f;
            pos = Vector3.Lerp(a, b, t);
            fwd = (b - a).sqrMagnitude > 0.0001f ? (b - a).normalized : Vector3.forward;
            return;
        }

        if (d <= 0f)
        {
            if (trailPoints.Count >= 2)
            {
                Vector3 backDir = (trailPoints[0] - trailPoints[1]).normalized;
                pos = trailPoints[0] + backDir * (-d);
                fwd = -backDir;
            }
            else
            {
                pos = trailPoints[0];
                fwd = cars[0] != null ? cars[0].transform.forward : Vector3.forward;
            }
            return;
        }

        int segIdx = 0;
        for (int k = 0; k < trailDistances.Count - 1; k++)
        {
            if (d >= trailDistances[k] && d <= trailDistances[k + 1])
            {
                segIdx = k;
                break;
            }
        }

        float segLen = trailDistances[segIdx + 1] - trailDistances[segIdx];
        float segT = segLen > 0.0001f ? (d - trailDistances[segIdx]) / segLen : 0f;
        Vector3 p0 = trailPoints[segIdx];
        Vector3 p1 = trailPoints[segIdx + 1];
        pos = Vector3.Lerp(p0, p1, segT);
        Vector3 v = p1 - p0;
        fwd = v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }
}