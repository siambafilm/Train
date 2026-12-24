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
    public float spacing = 1.1f;

    [Header("Тайминги")]
    public float doorOpenPause = 0.5f;
    public float exitClearDelay = 1.5f;
    public float boardingInterval = 0.15f;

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
                        + zone.up * 0.35f;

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

        TrainDoor[] doors = GetTrainDoors();
        for (int i = 0; i < waitingPassengers.Count; i++)
        {
            Passenger passenger = waitingPassengers[i];
            if (passenger == null || !passenger.IsWaiting) continue;

            TrainDoor nearestDoor = FindNearestBoardableDoor(doors, passenger.transform.position);
            if (nearestDoor == null) break;

            passenger.StartBoarding(nearestDoor);
            yield return new WaitForSeconds(boardingInterval);
        }

        cycleRoutine = null;
    }

    private static TrainDoor[] GetTrainDoors()
    {
        if (TrainDoorsController.Instance != null)
            return TrainDoorsController.Instance.GetAllTrainDoors();

        return FindObjectsByType<TrainDoor>(FindObjectsSortMode.None);
    }

    private static TrainDoor FindNearestBoardableDoor(TrainDoor[] doors, Vector3 passengerPosition)
    {
        if (doors == null) return null;

        TrainDoor bestDoor = null;
        float minDistance = float.MaxValue;

        for (int i = 0; i < doors.Length; i++)
        {
            TrainDoor door = doors[i];
            if (door == null || !door.CanBoard) continue;

            Vector3 doorPosition = door.enterPoint != null
                ? door.enterPoint.position
                : door.transform.position;

            float distance = Vector3.Distance(passengerPosition, doorPosition);
            if (distance < minDistance)
            {
                minDistance = distance;
                bestDoor = door;
            }
        }

        return bestDoor;
    }
}
