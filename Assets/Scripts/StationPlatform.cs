using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class StationPlatform : MonoBehaviour
{
    [Header("Настройки станции")]
    public bool isTerminalStation;
    public Transform exitPoint;

    [Header("Пассажиры")]
    public GameObject passengerPrefab;
    public Transform[] spawnZones = new Transform[0];
    [Min(0.1f)]
    public float spacing = 1.45f;

    [Header("Тайминги")]
    public float doorOpenPause = 0.5f;
    public float exitClearDelay = 1.5f;
    public float boardingInterval = 0.15f;

    [Header("Посадка")]
    public float approachOutwardDistance = 1.1f;
    public float doorClearDistance = 2.2f;

    private readonly List<Passenger> waitingPassengers = new List<Passenger>();
    private Coroutine cycleRoutine;
    private bool autoSetupDone;
    private bool waitingSpawned;

    private void Start()
    {
        EnsureAutoSetup();
        EnsureWaitingPassengersSpawned();
    }

    /// <summary>Автоматически создаёт зоны ожидания/точку выхода, если они не заданы в инспекторе.</summary>
    public void EnsureAutoSetup()
    {
        if (autoSetupDone) return;
        autoSetupDone = true;

        ResolvePassengerPrefab();

        if (spawnZones == null)
            spawnZones = new Transform[0];

        if (spawnZones.Length == 0)
        {
            // В префабах станций есть точки SPAWN — используем их как зоны появления пассажиров.
            Transform[] sceneSpawnPoints = FindSceneSpawnPoints();
            if (sceneSpawnPoints.Length > 0)
                spawnZones = sceneSpawnPoints;
            else
                BuildAutoSpawnZones();
        }

        if (exitPoint == null)
            BuildAutoExitPoint();
    }

    private void ResolvePassengerPrefab()
    {
        if (passengerPrefab != null) return;

        passengerPrefab = Resources.Load<GameObject>("Passenger");
#if UNITY_EDITOR
        if (passengerPrefab == null)
            passengerPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Passenger.prefab");
#endif
    }

    private Transform[] FindSceneSpawnPoints()
    {
        Transform[] transforms = GetComponentsInChildren<Transform>(true);
        List<Transform> result = new List<Transform>();

        for (int i = 0; i < transforms.Length; i++)
        {
            Transform t = transforms[i];
            if (t == null || t == transform) continue;
            if (!t.name.StartsWith("SPAWN", System.StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(t);
        }

        return result.ToArray();
    }

    /// <summary>Гарантирует, что станция настроена и пассажиры уже появились на платформе.</summary>
    public void EnsurePassengersReady()
    {
        EnsureAutoSetup();
        EnsureWaitingPassengersSpawned();
    }

    public void OnTrainArrived()
    {
        EnsurePassengersReady();

        if (cycleRoutine != null) return;
        cycleRoutine = StartCoroutine(StationCycleRoutine());
    }

    private void EnsureWaitingPassengersSpawned()
    {
        if (waitingSpawned) return;
        waitingSpawned = true;
        SpawnWaitingPassengers();
    }

    private void SpawnWaitingPassengers()
    {
        if (spawnZones == null) return;

        for (int z = 0; z < spawnZones.Length; z++)
        {
            Transform zone = spawnZones[z];
            if (zone == null) continue;

            for (int row = -1; row <= 1; row++)
            {
                for (int col = -1; col <= 1; col++)
                {
                    Vector3 position = zone.position
                        + zone.right * (col * spacing)
                        + zone.forward * (row * spacing)
                        + zone.up * 0.55f;

                    GameObject spawned = CreatePassenger(position, zone.rotation, zone);
                    Passenger passenger = spawned != null ? spawned.GetComponent<Passenger>() : null;
                    if (passenger == null && spawned != null)
                        passenger = spawned.AddComponent<Passenger>();
                    if (passenger != null)
                        waitingPassengers.Add(passenger);
                }
            }
        }
    }

    private GameObject CreatePassenger(Vector3 position, Quaternion rotation, Transform parent)
    {
        if (passengerPrefab != null)
        {
            GameObject instance = Instantiate(passengerPrefab, position, rotation, parent);
            instance.name = "Passenger (Auto)";
            return instance;
        }

        GameObject spawned = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        spawned.name = "Passenger (Auto)";

        Collider collider = spawned.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        spawned.transform.SetParent(parent, true);
        spawned.transform.position = position;
        spawned.transform.rotation = rotation;
        spawned.transform.localScale = new Vector3(0.35f, 0.55f, 0.35f);

        spawned.AddComponent<Passenger>();
        return spawned;
    }

    private void BuildAutoSpawnZones()
    {
        // Корень станции расположен на оси путей; зоны ставим по обе стороны от него,
        // не используя общие габариты рендереров (у станций они огромные и смещают зоны).
        Transform stationTransform = transform;
        Vector3 right = stationTransform.right;
        Vector3 center = stationTransform.position;
        const float lateralOffset = 5f;
        List<Transform> zones = new List<Transform>(2);

        zones.Add(CreateAutoZone($"{name}_AutoZone_Right", center + right * lateralOffset, stationTransform.rotation));
        zones.Add(CreateAutoZone($"{name}_AutoZone_Left", center - right * lateralOffset, stationTransform.rotation));
        spawnZones = zones.ToArray();
    }

    private void BuildAutoExitPoint()
    {
        Transform stationTransform = transform;
        Vector3 center = stationTransform.position
                       + stationTransform.right * 5f
                       + stationTransform.forward * 4f;

        GameObject exitObject = new GameObject($"{name}_AutoExitPoint");
        exitObject.transform.SetParent(transform, true);
        exitObject.transform.position = center;
        exitObject.transform.rotation = stationTransform.rotation;
        exitPoint = exitObject.transform;
    }

    private Transform CreateAutoZone(string zoneName, Vector3 worldPosition, Quaternion rotation)
    {
        GameObject zoneObject = new GameObject(zoneName);
        zoneObject.transform.SetParent(transform, true);
        zoneObject.transform.position = worldPosition;
        zoneObject.transform.rotation = rotation;
        return zoneObject.transform;
    }

    private IEnumerator StationCycleRoutine()
    {
        // Пауза под анимацию открытия дверей.
        yield return new WaitForSeconds(doorOpenPause);

        float exitRatio = isTerminalStation ? 1f : 0.5f;
        Vector3 platformExitPosition = exitPoint != null ? exitPoint.position : transform.position;

        TrainCarriage[] carriages = FindObjectsByType<TrainCarriage>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < carriages.Length; i++)
        {
            if (carriages[i] != null)
                carriages[i].DisembarkPassengers(exitRatio, platformExitPosition);
        }

        // Ждём, чтобы выходящие освободили проходы и слоты.
        yield return new WaitForSeconds(exitClearDelay);

        // Сначала толпой отправляем пассажиров к точкам сбора у дверей,
        // затем запускаем вход по одному на каждую дверь.
        Dictionary<TrainDoor, Queue<Passenger>> queues = BuildBoardingQueues();
        if (queues.Count > 0)
            yield return CoordinateDoorEntry(queues);

        cycleRoutine = null;
    }

    private struct BoardingAssignment
    {
        public Passenger passenger;
        public TrainDoor door;
        public float distance;
    }

    private Dictionary<TrainDoor, Queue<Passenger>> BuildBoardingQueues()
    {
        Dictionary<TrainDoor, Queue<Passenger>> queues = new Dictionary<TrainDoor, Queue<Passenger>>();
        TrainDoor[] doors = GetTrainDoors();
        if (doors == null || doors.Length == 0)
            return queues;

        List<TrainDoor> openDoors = new List<TrainDoor>();
        Dictionary<TrainCarriage, int> remainingByCarriage = new Dictionary<TrainCarriage, int>();
        for (int i = 0; i < doors.Length; i++)
        {
            TrainDoor door = doors[i];
            if (door == null || !door.CanBoard || door.parentCarriage == null) continue;
            openDoors.Add(door);
            if (!remainingByCarriage.ContainsKey(door.parentCarriage))
                remainingByCarriage[door.parentCarriage] = door.parentCarriage.FreeSlotCount;
        }

        if (openDoors.Count == 0) return queues;

        List<Passenger> candidates = new List<Passenger>();
        for (int i = 0; i < waitingPassengers.Count; i++)
        {
            Passenger passenger = waitingPassengers[i];
            if (passenger != null && passenger.IsWaiting)
                candidates.Add(passenger);
        }

        candidates.Sort((a, b) =>
        {
            float da = NearestDoorDistance(a.transform.position, openDoors);
            float db = NearestDoorDistance(b.transform.position, openDoors);
            return da.CompareTo(db);
        });

        Dictionary<TrainDoor, int> assignedToDoor = new Dictionary<TrainDoor, int>();
        Dictionary<TrainDoor, List<Passenger>> assignedByDoor = new Dictionary<TrainDoor, List<Passenger>>();

        for (int i = 0; i < candidates.Count; i++)
        {
            Passenger passenger = candidates[i];
            TrainDoor bestDoor = null;
            float bestScore = float.MaxValue;

            for (int d = 0; d < openDoors.Count; d++)
            {
                TrainDoor door = openDoors[d];
                TrainCarriage carriage = door.parentCarriage;
                if (carriage == null) continue;
                if (!remainingByCarriage.TryGetValue(carriage, out int remaining) || remaining <= 0) continue;
                if (!IsPassengerOnDoorSide(door, passenger.transform.position)) continue;

                int load = assignedToDoor.TryGetValue(door, out int count) ? count : 0;
                float distance = Vector3.Distance(passenger.transform.position, door.GetDoorPosition());
                float score = distance + load * 3f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDoor = door;
                }
            }

            if (bestDoor == null) continue;

            TrainCarriage targetCarriage = bestDoor.parentCarriage;
            remainingByCarriage[targetCarriage] = remainingByCarriage[targetCarriage] - 1;
            assignedToDoor[bestDoor] = (assignedToDoor.TryGetValue(bestDoor, out int currentLoad) ? currentLoad : 0) + 1;

            if (!assignedByDoor.TryGetValue(bestDoor, out List<Passenger> list))
            {
                list = new List<Passenger>();
                assignedByDoor[bestDoor] = list;
            }
            list.Add(passenger);
        }

        foreach (KeyValuePair<TrainDoor, List<Passenger>> pair in assignedByDoor)
        {
            TrainDoor door = pair.Key;
            List<Passenger> list = pair.Value;
            list.Sort((a, b) =>
                Vector3.SqrMagnitude(a.transform.position - door.GetDoorPosition())
                    .CompareTo(Vector3.SqrMagnitude(b.transform.position - door.GetDoorPosition())));

            Queue<Passenger> queue = new Queue<Passenger>();
            for (int i = 0; i < list.Count; i++)
            {
                Passenger passenger = list[i];
                Vector3 approach = GetCrowdApproachPosition(door, i);
                passenger.StartBoarding(door, approach);
                queue.Enqueue(passenger);
            }
            queues[door] = queue;
        }

        return queues;
    }

    private Vector3 GetCrowdApproachPosition(TrainDoor door, int index)
    {
        Vector3 enterPosition = door.GetEnterPosition();
        Vector3 outward = door.OutwardDirection;
        Vector3 forward = door.parentCarriage != null
            ? door.parentCarriage.transform.forward
            : Vector3.forward;
        forward = Vector3.ProjectOnPlane(forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        float step = Mathf.Max(1.1f, spacing);
        int side = (index % 2 == 0) ? 1 : -1;
        int row = (index + 1) / 2;
        float alongOffset = row * step * side;
        float outwardOffset = approachOutwardDistance + (index / 6) * step;

        return enterPosition + outward * outwardOffset + forward * alongOffset;
    }

    private static float NearestDoorDistance(Vector3 position, List<TrainDoor> doors)
    {
        float best = float.MaxValue;
        for (int i = 0; i < doors.Count; i++)
        {
            TrainDoor door = doors[i];
            if (door == null) continue;
            if (!IsPassengerOnDoorSide(door, position)) continue;
            float distance = Vector3.SqrMagnitude(position - door.GetDoorPosition());
            if (distance < best) best = distance;
        }
        return best;
    }

    private IEnumerator CoordinateDoorEntry(Dictionary<TrainDoor, Queue<Passenger>> queues)
    {
        Dictionary<TrainDoor, Passenger> activeByDoor = new Dictionary<TrainDoor, Passenger>();

        while (true)
        {
            bool stillWorking = false;

            foreach (KeyValuePair<TrainDoor, Queue<Passenger>> pair in queues)
            {
                TrainDoor door = pair.Key;
                Queue<Passenger> queue = pair.Value;

                if (activeByDoor.TryGetValue(door, out Passenger active))
                {
                    bool cleared = active == null ||
                                   active.CurrentState == Passenger.State.Waiting ||
                                   active.CurrentState == Passenger.State.InsideTrain ||
                                   (active.CurrentState == Passenger.State.MovingToSlot &&
                                    Vector3.SqrMagnitude(active.transform.position - door.GetDoorPosition()) >=
                                    doorClearDistance * doorClearDistance);

                    if (cleared)
                    {
                        activeByDoor.Remove(door);
                        active = null;
                    }
                    else
                    {
                        if (active.CurrentState == Passenger.State.MovingToDoor || queue.Count > 0)
                            stillWorking = true;
                        continue;
                    }
                }

                if (queue.Count == 0) continue;

                if (door == null || !door.isOpen || !door.CanBoard)
                {
                    while (queue.Count > 0)
                    {
                        Passenger passenger = queue.Dequeue();
                        if (passenger != null)
                            passenger.CancelBoarding();
                    }
                    continue;
                }

                Passenger next = null;
                while (queue.Count > 0)
                {
                    Passenger candidate = queue.Dequeue();
                    if (candidate != null && candidate.CurrentState == Passenger.State.MovingToDoor)
                    {
                        next = candidate;
                        break;
                    }
                }

                if (next != null)
                {
                    next.AllowEntry();
                    activeByDoor[door] = next;
                    stillWorking = true;
                }
                else if (queue.Count > 0)
                {
                    stillWorking = true;
                }
            }

            if (!stillWorking) break;
            yield return null;
        }
    }

    private static TrainDoor[] GetTrainDoors()
    {
        if (TrainDoorsController.Instance != null)
            return TrainDoorsController.Instance.GetAllTrainDoors();

        return FindObjectsByType<TrainDoor>(FindObjectsSortMode.None);
    }

    private static bool IsPassengerOnDoorSide(TrainDoor door, Vector3 passengerPosition)
    {
        if (door == null || door.parentCarriage == null) return false;

        // Пассажир должен находиться с той же стороны вагона, что и дверь,
        // иначе он пошёл бы к двери через поезд.
        Vector3 carriageRight = door.parentCarriage.transform.right;
        Vector3 fromDoor = passengerPosition - door.transform.position;
        float lateral = Vector3.Dot(fromDoor, carriageRight);
        float threshold = 0.05f;

        return door.isLeftSide ? lateral < -threshold : lateral > threshold;
    }
}
