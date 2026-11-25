using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class StationOpposingTrainSpawner : MonoBehaviour
{
    [Header("Префаб встречного поезда")]
    [Tooltip("Отдельный префаб поезда с компонентом OpposingTrainController.")]
    [SerializeField] private OpposingTrainController opposingTrainPrefab;

    [Tooltip("Родительский объект для заспавненных встречных поездов.")]
    [SerializeField] private Transform spawnParent;

    [Header("Определение подъезда игрока к станции")]
    [Tooltip("Опорная точка станции. Если не задана — используется transform этого объекта.")]
    [SerializeField] private Transform stationReferencePoint;

    [Tooltip("Дистанция (в метрах) до станции, при достижении которой поезд игрока запускает сценарий.")]
    [Min(1f)]
    [SerializeField] private float triggerDistanceToStation = 80f;

    [Tooltip("Кулдаун повторного срабатывания на этой станции (сек).")]
    [Min(1f)]
    [SerializeField] private float retriggerCooldownSeconds = 180f;

    [Header("Противоположный путь и спавн")]
    [Tooltip("На сколько маркеров назад от точки остановки на противоположном пути ставить поезд при спавне.")]
    [Min(1)]
    [SerializeField] private int spawnMarkersBackCount = 6;

    [Tooltip("Если на линии есть контейнер 'MarkersReverse', искать противоположный путь в нём.")]
    [SerializeField] private bool preferMarkersReverseChain = true;

    [Header("Случайный разброс прибытия")]
    [Tooltip("Амплитуда случайного сдвига прибытия относительно игрока (сек). ±15 сек = раньше или позже игрока.")]
    [Min(0f)]
    [SerializeField] private float arrivalRandomAmplitudeSeconds = 15f;

    [Header("Debug")]
    [SerializeField] private bool logVerbose = true;

    private float lastTriggerTime = -9999f;
    private OpposingTrainController activeTrain;
    private MetroLineSwitcher cachedSwitcher;

    private Transform StationPoint => stationReferencePoint != null ? stationReferencePoint : transform;

    private void Update()
    {
        if (opposingTrainPrefab == null) return;
        if (Time.time - lastTriggerTime < retriggerCooldownSeconds) return;
        if (activeTrain != null && activeTrain.CurrentState != OpposingTrainController.TrainState.Finished)
            return;

        TrainMovement playerTrain = FindPlayerTrain();
        if (playerTrain == null) return;

        float dist = Vector3.Distance(playerTrain.transform.position, StationPoint.position);
        if (dist <= triggerDistanceToStation)
        {
            TriggerOpposingTrain(playerTrain);
        }
    }

    [ContextMenu("Trigger Opposing Train Now")]
    public void TriggerManual()
    {
        TriggerOpposingTrain(FindPlayerTrain());
    }

    public void TriggerOpposingTrain(TrainMovement playerTrain)
    {
        if (opposingTrainPrefab == null)
        {
            Debug.LogWarning("[StationOpposingTrainSpawner] Не задан opposingTrainPrefab.", this);
            return;
        }

        List<TrainTrackMarker> oppositeRoute = BuildOppositeRouteNearStation();
        if (oppositeRoute.Count < 2)
        {
            Debug.LogWarning("[StationOpposingTrainSpawner] Не удалось найти цепочку маркеров противоположного направления.", this);
            return;
        }

        int stationStopIdx = FindClosestMarkerIndex(oppositeRoute, StationPoint.position);
        int startIdx = Mathf.Clamp(stationStopIdx - spawnMarkersBackCount, 0, stationStopIdx - 1);

        if (stationStopIdx <= 0)
        {
            Debug.LogWarning("[StationOpposingTrainSpawner] Недостаточно маркеров до станции на противоположном пути.", this);
            return;
        }

        TrainTrackMarker startMarker = oppositeRoute[startIdx];
        TrainTrackMarker stopMarker = oppositeRoute[stationStopIdx];

        Vector3 dir = (oppositeRoute[startIdx + 1].transform.position - startMarker.transform.position).normalized;
        Quaternion rot = dir.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(dir, Vector3.up)
            : startMarker.transform.rotation;

        OpposingTrainController spawned = Instantiate(opposingTrainPrefab, startMarker.transform.position, rot, spawnParent);
        spawned.name = $"{opposingTrainPrefab.name}_Opposite_{StationPoint.name}";

        float randomOffset = UnityEngine.Random.Range(-arrivalRandomAmplitudeSeconds, arrivalRandomAmplitudeSeconds);
        float playerEta = EstimatePlayerEtaToStation(playerTrain);
        float totalArrivalOffset = playerEta + randomOffset;

        spawned.InitializeRoute(oppositeRoute, startIdx, stopMarker, totalArrivalOffset);

        activeTrain = spawned;
        lastTriggerTime = Time.time;

        if (logVerbose)
        {
            Debug.Log($"[StationOpposingTrainSpawner] Станция '{StationPoint.name}': заспавнен встречный поезд. " +
                      $"Сдвиг относительно расчётного времени: {randomOffset:+0.0;-0.0;0.0} сек (ETA игрока ~{playerEta:F1} сек).", this);
        }
    }

    private TrainMovement FindPlayerTrain()
    {
        if (cachedSwitcher == null)
            cachedSwitcher = FindAnyObjectByType<MetroLineSwitcher>();

        if (cachedSwitcher != null && cachedSwitcher.CurrentTrain != null)
        {
            var tm = cachedSwitcher.CurrentTrain.GetComponentInChildren<TrainMovement>();
            if (tm != null) return tm;
        }

        return FindAnyObjectByType<TrainMovement>();
    }

    private float EstimatePlayerEtaToStation(TrainMovement playerTrain)
    {
        if (playerTrain == null) return 0f;
        float dist = Vector3.Distance(playerTrain.transform.position, StationPoint.position);
        float speedMps = Mathf.Abs(TrainLever.Speed) / 3.6f;
        if (speedMps < 1.5f) return 0f;
        return Mathf.Clamp(dist / speedMps, 0f, 60f);
    }

    private List<TrainTrackMarker> BuildOppositeRouteNearStation()
    {
        var result = new List<TrainTrackMarker>();

        if (preferMarkersReverseChain)
        {
            Transform lineRoot = FindParentLineRoot(StationPoint);
            if (lineRoot != null)
            {
                Transform revRoot = lineRoot.Find("MarkersReverse");
                if (revRoot != null)
                {
                    var revMarkers = revRoot.GetComponentsInChildren<TrainTrackMarker>();
                    if (revMarkers.Length >= 2)
                    {
                        TrainTrackMarker head = null;
                        foreach (var m in revMarkers)
                        {
                            if (m.nextBackward == null) { head = m; break; }
                        }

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
                    }
                }
            }
        }

        TrainTrackMarker nearest = null;
        float bestDist = float.MaxValue;
        foreach (var m in TrainTrackMarker.All)
        {
            if (m == null) continue;
            float d = Vector3.Distance(m.transform.position, StationPoint.position);
            if (d < bestDist)
            {
                bestDist = d;
                nearest = m;
            }
        }

        if (nearest == null) return result;

        var reverseChain = new List<TrainTrackMarker>();
        var visited = new HashSet<TrainTrackMarker>();
        TrainTrackMarker cursor = nearest;
        int guardBack = 0;
        while (cursor != null && !visited.Contains(cursor) && guardBack++ < 1000)
        {
            visited.Add(cursor);
            reverseChain.Add(cursor);
            cursor = cursor.nextBackward;
        }

        reverseChain.Reverse();
        return reverseChain;
    }

    private static Transform FindParentLineRoot(Transform t)
    {
        Transform cur = t;
        while (cur != null)
        {
            if (cur.name.StartsWith("Line_")) return cur;
            cur = cur.parent;
        }
        return null;
    }

    private static int FindClosestMarkerIndex(List<TrainTrackMarker> markers, Vector3 point)
    {
        int bestIdx = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i < markers.Count; i++)
        {
            float d = Vector3.Distance(markers[i].transform.position, point);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
            }
        }
        return bestIdx;
    }
}