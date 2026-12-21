using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[AddComponentMenu("Metro/Opposite Train Director")]
[DisallowMultipleComponent]
public class OppositeTrainDirector : MonoBehaviour
{
    [System.Serializable]
    public struct LineOppositeTrainPrefab
    {
        [Tooltip("ID линии из JSON (например: Red, Blue, Line1).")]
        public string lineId;

        [Tooltip("Отдельный префаб обратного поезда для этой линии.")]
        public GameObject trainPrefab;
    }

    [Header("References")]
    [Tooltip("Ссылка на MetroLineSwitcher. Используется для получения текущей линии и пользовательского поезда.")]
    [SerializeField] private MetroLineSwitcher lineSwitcher;

    [Header("Opposite Train Prefabs")]
    [Tooltip("Отдельные префабы обратных поездов по ID линий. Не связаны с префабами MetroLineSwitcher.")]
    [SerializeField] private List<LineOppositeTrainPrefab> lineOppositeTrainPrefabs = new List<LineOppositeTrainPrefab>();

    [Tooltip("Запасной префаб обратного поезда, если для линии не задан отдельный префаб выше.")]
    [SerializeField] private GameObject oppositeTrainPrefab;

    [Tooltip("Имя TextAsset в Resources с данными карты.")]
    [SerializeField] private string mapResourceName = "metro_map";

    [Header("Detection")]
    [Tooltip("Радиус обнаружения приближения игрока к станции (м).")]
    [Min(10f)] public float triggerDistance = 150f;

    [Tooltip("Интервал проверки позиции игрока относительно станций (сек).")]
    [Min(0.05f)] public float checkInterval = 0.15f;

    [Tooltip("Минимальная скорость игрока в сторону станции для срабатывания (м/с).")]
    [Min(0.1f)] public float minPlayerSpeed = 2f;

    [Tooltip("Максимальная оценка ETA игрока (сек). Если больше — триггер откладывается.")]
    [Min(10f)] public float maxEta = 90f;

    [Tooltip("Рекомендуемый радиус поиска обратного маркера у станции (м). При превышении берётся ближайший.")]
    [Min(1f)] public float reverseMarkerSearchRadius = 25f;

    [Header("Approach")]
    [Tooltip("Скорость движения обратного поезда к станции (м/с).")]
    [Min(1f)] public float approachSpeed = 15f;

    [Tooltip("Минимальная дистанция спавна от станции (м).")]
    [Min(5f)] public float minSpawnDistance = 30f;

    [Tooltip("Максимальная дистанция спавна от станции (м).")]
    [Min(10f)] public float maxSpawnDistance = 400f;

    [Header("Arrival")]
    [Tooltip("Насколько поезд проезжает дальше середины станции (в % от половины длины станции вдоль пути). " +
             "0% = ровно середина (текущее поведение), 50% = четверть пути от середины к концу, 100% = край станции.")]
    [Range(0f, 100f)]
    public float arrivalOvershootPercent = 0f;

    [Header("Timing")]
    [Tooltip("Диапазон случайного смещения прибытия обратного поезда относительно игрока (сек).")]
    public Vector2 arrivalOffsetRange = new Vector2(-15f, 15f);

    [Header("Dwell")]
    [Tooltip("Время, на которое открываются двери (сек). 150 = 2.5 минуты.")]
    [Min(1f)] public float doorOpenDuration = 150f;

    [Tooltip("Длительность анимации открытия/закрытия дверей (сек).")]
    [Min(0f)] public float doorAnimationDuration = 0.5f;

    [Header("Departure")]
    [Tooltip("Ускорение при отъезде от станции (м/с²).")]
    [Min(0.1f)] public float departureAcceleration = 1.5f;

    [Tooltip("Максимальная скорость при отъезде (м/с).")]
    [Min(1f)] public float departureMaxSpeed = 20f;

    [Tooltip("Дистанция, после которой поезд уничтожается (м).")]
    [Min(10f)] public float despawnDistance = 250f;

    [Header("Events (место под пассажиров и анимации)")]
    public UnityEvent<GameObject> onDoorsOpening = new UnityEvent<GameObject>();
    public UnityEvent<GameObject> onDoorsOpened = new UnityEvent<GameObject>();
    public UnityEvent<GameObject> onDoorsClosing = new UnityEvent<GameObject>();
    public UnityEvent<GameObject> onDoorsClosed = new UnityEvent<GameObject>();
    public UnityEvent<GameObject> onDeparting = new UnityEvent<GameObject>();
    public UnityEvent<GameObject> onCompleted = new UnityEvent<GameObject>();

    [Header("Debug")]
    [SerializeField] private bool logVerbose = true;

    private MetroMapData _data;
    private readonly Dictionary<string, LineData> _lineById = new Dictionary<string, LineData>();
    private readonly HashSet<string> _triggeredThisPass = new HashSet<string>();
    private readonly HashSet<GameObject> _activeTrains = new HashSet<GameObject>();

    private Vector3 _lastPlayerPos;
    private Vector3 _playerVelocity;
    private bool _hasLastPlayerPos;
    private float _nextCheckTime;
    private Transform _trainRoot;
    private bool _warnedNoPrefab;

    public IReadOnlyCollection<GameObject> ActiveTrains => _activeTrains;

    private void Awake()
    {
        if (lineSwitcher == null) lineSwitcher = GetComponent<MetroLineSwitcher>();
        if (lineSwitcher == null) lineSwitcher = FindAnyObjectByType<MetroLineSwitcher>();
    }

    private void Start()
    {
        if (lineSwitcher == null) lineSwitcher = FindAnyObjectByType<MetroLineSwitcher>();
        if (lineSwitcher == null) { LogError("MetroLineSwitcher не найден. Компонент отключён."); enabled = false; return; }

        var ta = Resources.Load<TextAsset>(mapResourceName);
        if (ta == null) { LogError($"Resources/{mapResourceName}.json не найден."); enabled = false; return; }

        _data = JsonUtility.FromJson<MetroMapData>(ta.text);
        if (_data == null || _data.lines == null || _data.lines.Length == 0)
        {
            LogError("JSON пустой или не содержит линий."); enabled = false; return;
        }

        foreach (var l in _data.lines)
            if (l != null && !string.IsNullOrEmpty(l.id))
                _lineById[l.id] = l;

        if (oppositeTrainPrefab == null && (lineOppositeTrainPrefabs == null || lineOppositeTrainPrefabs.Count == 0) && logVerbose)
            LogVerbose("Не заданы отдельные префабы обратных поездов.");
    }

    private GameObject ResolveTrainPrefab(string lineId)
    {
        if (!string.IsNullOrWhiteSpace(lineId) && lineOppositeTrainPrefabs != null)
        {
            string trimmedId = lineId.Trim();
            for (int i = 0; i < lineOppositeTrainPrefabs.Count; i++)
            {
                var entry = lineOppositeTrainPrefabs[i];
                if (entry.trainPrefab == null || string.IsNullOrWhiteSpace(entry.lineId))
                    continue;

                if (string.Equals(entry.lineId.Trim(), trimmedId, System.StringComparison.OrdinalIgnoreCase))
                    return entry.trainPrefab;
            }
        }

        return oppositeTrainPrefab;
    }

    private void Update()
    {
        if (_data == null || lineSwitcher == null) return;

        var playerTrain = lineSwitcher.CurrentTrain;
        if (playerTrain == null) return;

        Vector3 curPos = playerTrain.transform.position;
        if (_hasLastPlayerPos && Time.deltaTime > 0.0001f)
            _playerVelocity = (curPos - _lastPlayerPos) / Time.deltaTime;
        else
            _playerVelocity = Vector3.zero;
        _lastPlayerPos = curPos;
        _hasLastPlayerPos = true;

        if (Time.time < _nextCheckTime) return;
        _nextCheckTime = Time.time + checkInterval;

        string activeId = lineSwitcher.CurrentLineId;
        if (string.IsNullOrEmpty(activeId)) return;
        if (!_lineById.TryGetValue(activeId, out var line)) return;
        if (line.stations == null) return;

        var lineRoot = lineSwitcher.GetLineRoot(activeId);
        if (lineRoot == null) return;

        foreach (var st in line.stations)
        {
            if (st == null || string.IsNullOrEmpty(st.id)) continue;

            Vector3 stationWorldPos = ResolveStationWorldPosition(lineRoot.transform, line.id, st);
            Vector3 stationXZ = new Vector3(stationWorldPos.x, 0f, stationWorldPos.z);

            float dx = curPos.x - stationXZ.x;
            float dz = curPos.z - stationXZ.z;
            float distXZ = Mathf.Sqrt(dx * dx + dz * dz);

            if (distXZ > triggerDistance * 1.5f)
            {
                _triggeredThisPass.Remove(st.id);
                continue;
            }

            if (distXZ > triggerDistance) continue;
            if (_triggeredThisPass.Contains(st.id)) continue;

            Vector3 toStation = new Vector3(stationXZ.x - curPos.x, 0f, stationXZ.z - curPos.z);
            if (toStation.sqrMagnitude < 0.0001f) continue;
            float speedToward = Vector3.Dot(_playerVelocity, toStation.normalized);
            if (speedToward < minPlayerSpeed) continue;

            float eta = distXZ / speedToward;
            if (eta > maxEta) continue;

            _triggeredThisPass.Add(st.id);
            TryStartSequence(line, lineRoot, st, stationXZ, eta);
        }
    }

    private Vector3 ResolveStationWorldPosition(Transform lineRoot, string lineId, StationData st)
    {
        Transform stObj = lineRoot.Find($"Station_{lineId}_{st.id}");
        if (stObj != null)
            return stObj.position;

        float scale = (_data.settings != null && _data.settings.schematicScale > 0.0001f)
            ? _data.settings.schematicScale : 0.05f;

        Vector3 localPos = (st.pos != null && st.pos.Length >= 2)
            ? new Vector3(st.pos[0] * scale, 0f, -st.pos[1] * scale)
            : Vector3.zero;

        return lineRoot.TransformPoint(localPos);
    }

    private static float EstimateStationHalfLengthAlongTrack(
        Transform lineRoot, string lineId, StationData st, Vector3 trackForward)
    {
        if (lineRoot == null || string.IsNullOrEmpty(lineId) || st == null || string.IsNullOrEmpty(st.id))
            return 0f;

        Transform stObj = lineRoot.Find($"Station_{lineId}_{st.id}");
        if (stObj == null) return 0f;

        var renderers = stObj.GetComponentsInChildren<Renderer>(true);
        if (renderers == null || renderers.Length == 0) return 0f;

        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            if (renderers[i] != null) b.Encapsulate(renderers[i].bounds);

        Vector3 fwd = new Vector3(trackForward.x, 0f, trackForward.z);
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 ext = b.extents;
        return Mathf.Abs(ext.x * fwd.x) + Mathf.Abs(ext.z * fwd.z);
    }

    private void OnDestroy()
    {
        StopAllCoroutines();
        foreach (var t in _activeTrains)
            if (t != null)
            {
                if (Application.isPlaying) Destroy(t);
                else DestroyImmediate(t);
            }
        _activeTrains.Clear();
    }

    private void TryStartSequence(LineData line, GameObject lineRoot, StationData station, Vector3 stationXZ, float eta)
    {
        GameObject prefabToSpawn = ResolveTrainPrefab(line.id);
        if (prefabToSpawn == null)
        {
            if (!_warnedNoPrefab)
            {
                LogWarning($"Не найден отдельный префаб обратного поезда для линии '{line.id}' (проверьте Line Opposite Train Prefabs и Opposite Train Prefab).");
                _warnedNoPrefab = true;
            }
            return;
        }

        var revRoot = lineRoot.transform.Find("MarkersReverse");
        if (revRoot == null)
        {
            LogWarning($"'{line.id}': нет 'MarkersReverse' — включите generateReverseMarkers в MetroMapBuilder.");
            return;
        }

        var positions = CollectChainPositions(revRoot);
        if (positions == null || positions.Count < 2)
        {
            LogWarning($"'{line.id}': пустая цепочка обратных маркеров.");
            return;
        }
        var cumArc = ComputeCumulativeArc(positions);
        float totalTrackArc = cumArc[cumArc.Length - 1];

        float stationArc = FindNearestArc(positions, cumArc, stationXZ, out float nearestDist);
        if (nearestDist > reverseMarkerSearchRadius && logVerbose)
        {
            LogVerbose($"'{line.id}': ближайший обратный маркер к '{station.id}' на дистанции {nearestDist:F1} м.");
        }

        float arrivalArc = stationArc;
        if (arrivalOvershootPercent > 0.0001f)
        {
            SamplePositionAtArc(positions, cumArc, stationArc, out Vector3 trackFwd);
            float halfLen = EstimateStationHalfLengthAlongTrack(
                lineRoot.transform, line.id, station, trackFwd);
            float overshootMeters = halfLen * (arrivalOvershootPercent / 100f);
            arrivalArc = Mathf.Min(stationArc + overshootMeters, totalTrackArc - 0.5f);

            if (logVerbose)
                LogVerbose($"Станция '{station.name}': halfLen={halfLen:F1}м, " +
                           $"overshoot={overshootMeters:F1}м, arrivalArc={arrivalArc:F1} (center={stationArc:F1})");
        }

        float offMin = Mathf.Min(arrivalOffsetRange.x, arrivalOffsetRange.y);
        float offMax = Mathf.Max(arrivalOffsetRange.x, arrivalOffsetRange.y);
        float offset = Random.Range(offMin, offMax);
        float targetArrival = Mathf.Max(0f, eta + offset);

        float spawnDist = approachSpeed * targetArrival;
        if (spawnDist < minSpawnDistance) spawnDist = minSpawnDistance;
        if (spawnDist > maxSpawnDistance) spawnDist = maxSpawnDistance;
        if (spawnDist > arrivalArc) spawnDist = arrivalArc;

        if (spawnDist < 0.1f)
        {
            LogWarning($"'{line.id}': слишком мало места для спавна у станции '{station.id}' (arrivalArc={arrivalArc:F1} м).");
            return;
        }

        float spawnArc = arrivalArc - spawnDist;
        float actualApproachTime = spawnDist / approachSpeed;
        float waitTime = Mathf.Max(0f, targetArrival - actualApproachTime);

        if (logVerbose)
            LogVerbose($"Станция '{station.name}': ETA={eta:F1}с, offset={offset:+0.0;-0.0;0}с, " +
                       $"target={targetArrival:F1}с, spawnDist={spawnDist:F1}м, wait={waitTime:F1}с");

        Vector3 spawnPos = SamplePositionAtArc(positions, cumArc, spawnArc, out Vector3 spawnFwd);
        Quaternion spawnRot = spawnFwd.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(spawnFwd, Vector3.up)
            : Quaternion.identity;

        GameObject trainGo = Instantiate(prefabToSpawn, spawnPos, spawnRot, GetTrainRoot());
        trainGo.name = $"TrainReverse_{line.id}_{station.id}";
        _activeTrains.Add(trainGo);

        // === SOUND ===
        TrainSoundController.EnsureOn(trainGo);

        StartCoroutine(RunOppositeTrainLifecycle(
            trainGo, positions, cumArc, spawnArc, arrivalArc, waitTime, station));
    }

    private IEnumerator RunOppositeTrainLifecycle(
        GameObject trainGo,
        List<Vector3> positions,
        float[] cumArc,
        float spawnArc,
        float arrivalArc,
        float waitBeforeApproach,
        StationData station)
    {
        float currentArc = spawnArc;
        float speed = 0f;
        float totalTrackArc = cumArc[cumArc.Length - 1];

        DisableConflictingComponents(trainGo);

        // === SOUND ===
        var trainSound = TrainSoundController.EnsureOn(trainGo);

        if (waitBeforeApproach > 0.01f)
        {
            // === SOUND === (стоит на месте — тихий холостой звук)
            if (trainSound != null) trainSound.SetSpeed(0f);

            float t = 0f;
            while (t < waitBeforeApproach && trainGo != null)
            {
                t += Time.deltaTime;
                yield return null;
            }
        }

        if (trainGo == null) yield break;

        while (trainGo != null && currentArc < arrivalArc - 0.05f)
        {
            float remaining = Mathf.Max(0f, arrivalArc - currentArc);
            float brakingDist = (speed * speed) / (2f * Mathf.Max(0.1f, departureAcceleration));

            float desiredSpeed = approachSpeed;
            if (remaining <= brakingDist + 0.5f)
            {
                float safeSpeed = Mathf.Sqrt(Mathf.Max(0f, 2f * departureAcceleration * Mathf.Max(0f, remaining - 0.05f)));
                desiredSpeed = Mathf.Min(desiredSpeed, safeSpeed);
            }

            speed = Mathf.MoveTowards(speed, desiredSpeed, departureAcceleration * Time.deltaTime);
            float step = Mathf.Min(remaining, speed * Time.deltaTime);
            currentArc += step;

            MoveTrainToArc(trainGo, positions, cumArc, currentArc);

            // === SOUND ===
            if (trainSound != null) trainSound.SetSpeed(speed * 3.6f);

            if (remaining <= 0.1f && speed <= 0.15f)
                break;

            yield return null;
        }

        if (trainGo == null) yield break;

        currentArc = arrivalArc;
        speed = 0f;
        MoveTrainToArc(trainGo, positions, cumArc, currentArc);

        // === SOUND === (прибыл, стоит)
        if (trainSound != null) trainSound.SetSpeed(0f);

        if (logVerbose)
            LogVerbose($"Поезд '{trainGo.name}' прибыл на станцию '{station.name}'.");

        onDoorsOpening?.Invoke(trainGo);
        SetTrainDoorsOpen(trainGo, true);
        if (doorAnimationDuration > 0f)
            yield return new WaitForSeconds(doorAnimationDuration);

        if (trainGo == null) yield break;

        onDoorsOpened?.Invoke(trainGo);

        float dwellRemaining = Mathf.Max(0f, doorOpenDuration - doorAnimationDuration);
        float elapsed = 0f;
        while (elapsed < dwellRemaining && trainGo != null)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (trainGo == null) yield break;

        onDoorsClosing?.Invoke(trainGo);
        SetTrainDoorsOpen(trainGo, false);
        if (doorAnimationDuration > 0f)
            yield return new WaitForSeconds(doorAnimationDuration);

        if (trainGo == null) yield break;
        onDoorsClosed?.Invoke(trainGo);

        onDeparting?.Invoke(trainGo);
        float departStartArc = currentArc;

        while (trainGo != null && currentArc < totalTrackArc)
        {
            speed = Mathf.MoveTowards(speed, departureMaxSpeed, departureAcceleration * Time.deltaTime);
            currentArc += speed * Time.deltaTime;

            MoveTrainToArc(trainGo, positions, cumArc, Mathf.Min(currentArc, totalTrackArc));

            // === SOUND ===
            if (trainSound != null) trainSound.SetSpeed(speed * 3.6f);

            if (currentArc - departStartArc >= despawnDistance)
                break;

            yield return null;
        }

        if (trainGo == null) yield break;

        onCompleted?.Invoke(trainGo);
        _activeTrains.Remove(trainGo);

        if (Application.isPlaying) Destroy(trainGo);
        else DestroyImmediate(trainGo);
    }

    private List<Vector3> CollectChainPositions(Transform revRoot)
    {
        var result = new List<Vector3>();
        if (revRoot == null) return result;

        var markers = revRoot.GetComponentsInChildren<TrainTrackMarker>();
        if (markers != null && markers.Length > 0)
        {
            TrainTrackMarker head = null;
            foreach (var m in markers)
            {
                if (m != null && m.nextBackward == null)
                {
                    head = m;
                    break;
                }
            }

            if (head != null)
            {
                var visited = new HashSet<TrainTrackMarker>();
                var cur = head;
                int guard = 0;
                while (cur != null && !visited.Contains(cur) && guard++ < 10000)
                {
                    visited.Add(cur);
                    result.Add(cur.transform.position);
                    cur = cur.nextForward;
                }
                if (result.Count >= 2) return result;
            }

            var sorted = new List<TrainTrackMarker>(markers);
            sorted.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            result.Clear();
            foreach (var m in sorted)
                if (m != null) result.Add(m.transform.position);
            if (result.Count >= 2) return result;
        }

        result.Clear();
        for (int i = 0; i < revRoot.childCount; i++)
        {
            var c = revRoot.GetChild(i);
            if (c != null) result.Add(c.position);
        }
        return result;
    }

    private static float[] ComputeCumulativeArc(List<Vector3> positions)
    {
        var cum = new float[positions.Count];
        for (int i = 1; i < positions.Count; i++)
            cum[i] = cum[i - 1] + Vector3.Distance(positions[i - 1], positions[i]);
        return cum;
    }

    private static float FindNearestArc(
        List<Vector3> positions, float[] cumArc, Vector3 targetXZ, out float nearestDist)
    {
        nearestDist = float.MaxValue;
        float bestArc = 0f;

        for (int i = 0; i < positions.Count - 1; i++)
        {
            Vector3 a = new Vector3(positions[i].x, 0f, positions[i].z);
            Vector3 b = new Vector3(positions[i + 1].x, 0f, positions[i + 1].z);
            Vector3 ab = b - a;
            float abLenSq = ab.sqrMagnitude;

            float t = abLenSq > 0.00001f
                ? Mathf.Clamp01(Vector3.Dot(targetXZ - a, ab) / abLenSq)
                : 0f;

            Vector3 closest = a + ab * t;
            float dist = Vector3.Distance(targetXZ, closest);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                bestArc = cumArc[i] + (cumArc[i + 1] - cumArc[i]) * t;
            }
        }

        return bestArc;
    }

    private static Vector3 SamplePositionAtArc(List<Vector3> positions, float[] cumArc, float arc, out Vector3 forward)
    {
        int last = positions.Count - 1;
        if (arc <= 0f)
        {
            forward = (positions[1] - positions[0]).normalized;
            return positions[0];
        }
        if (arc >= cumArc[last])
        {
            forward = (positions[last] - positions[last - 1]).normalized;
            return positions[last];
        }

        int lo = 0, hi = last;
        while (lo < hi - 1)
        {
            int mid = (lo + hi) >> 1;
            if (cumArc[mid] <= arc) lo = mid;
            else hi = mid;
        }

        float segLen = cumArc[hi] - cumArc[lo];
        float t = segLen > 0.0001f ? (arc - cumArc[lo]) / segLen : 0f;
        Vector3 dir = positions[hi] - positions[lo];
        forward = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
        return Vector3.Lerp(positions[lo], positions[hi], t);
    }

    private static void MoveTrainToArc(GameObject trainGo, List<Vector3> positions, float[] cumArc, float arc)
    {
        if (trainGo == null) return;
        Vector3 pos = SamplePositionAtArc(positions, cumArc, arc, out Vector3 fwd);
        trainGo.transform.position = pos;
        if (fwd.sqrMagnitude > 0.0001f)
            trainGo.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
    }

    private static void SetTrainDoorsOpen(GameObject trainGo, bool open)
    {
        if (trainGo == null) return;
        var bridges = trainGo.GetComponentsInChildren<OpposingTrainDoorBridge>(true);
        for (int i = 0; i < bridges.Length; i++)
        {
            if (bridges[i] != null)
                bridges[i].SetDoorsOpen(open);
        }
    }

    private static void DisableConflictingComponents(GameObject trainGo)
    {
        if (trainGo == null) return;
        var movements = trainGo.GetComponentsInChildren<TrainMovement>(true);
        for (int i = 0; i < movements.Length; i++)
            if (movements[i] != null) movements[i].enabled = false;

        var opposingCtrl = trainGo.GetComponentInChildren<OpposingTrainController>(true);
        if (opposingCtrl != null) opposingCtrl.enabled = false;
    }

    private Transform GetTrainRoot()
    {
        if (_trainRoot != null) return _trainRoot;
        var go = new GameObject("OppositeTrains");
        go.transform.SetParent(transform, false);
        _trainRoot = go.transform;
        return _trainRoot;
    }

    private void LogVerbose(string msg)
    {
        if (logVerbose) Debug.Log($"[OppositeTrainDirector] {msg}", this);
    }

    private void LogWarning(string msg)
    {
        Debug.LogWarning($"[OppositeTrainDirector] {msg}", this);
    }

    private void LogError(string msg)
    {
        Debug.LogError($"[OppositeTrainDirector] {msg}", this);
    }
}