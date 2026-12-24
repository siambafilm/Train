using System;
using System.Collections.Generic;
using UnityEngine;

public class TrainDoorsController : MonoBehaviour
{
    public static TrainDoorsController Instance { get; private set; }

    [Header("Все двери состава (заполняется автоматически)")]
    public TrainDoor[] allTrainDoors = new TrainDoor[0];

    [Header("Поиск станции")]
    public float stationSearchRadius = 35f;

    private GameObject currentTrain;
    private readonly List<MetroLineSwitcher> hookedSwitchers = new List<MetroLineSwitcher>();
    private MetroNavigator hookedNavigator;
    private StationPlatform lastAnnouncedStation;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;

        TrainDoorsController existing = FindFirstObjectByType<TrainDoorsController>();
        if (existing == null)
        {
            GameObject controllerObject = new GameObject("TrainDoorsController (Auto)");
            existing = controllerObject.AddComponent<TrainDoorsController>();
        }
        else
        {
            existing.RefreshAllTrainDoors();
        }
    }

    private void Awake()
    {
        Instance = this;
        EnsureSwitcherHooks();
    }

    private void OnEnable()
    {
        Instance = this;
        EnsureSwitcherHooks();
    }

    private void Start()
    {
        EnsureSwitcherHooks();
        EnsureNavigatorHook();
        RefreshAllTrainDoors();
    }

    private void OnDestroy()
    {
        for (int i = 0; i < hookedSwitchers.Count; i++)
        {
            MetroLineSwitcher switcher = hookedSwitchers[i];
            if (switcher == null) continue;
            switcher.OnTrainSpawned -= HandleTrainSpawned;
            switcher.OnMapRebuilt -= HandleMapRebuilt;
        }
        hookedSwitchers.Clear();

        if (hookedNavigator != null)
        {
            hookedNavigator.OnStationAnnounced -= HandleStationAnnounced;
            hookedNavigator = null;
        }

        if (Instance == this)
            Instance = null;
    }

    /// <summary>Вызывается MetroLineSwitcher сразу после спавна поезда и всех вагонов.</summary>
    public static void NotifyTrainSpawned(GameObject train)
    {
        TrainDoorsController controller = Instance;
        if (controller == null)
            controller = FindFirstObjectByType<TrainDoorsController>();

        if (controller == null)
        {
            GameObject controllerObject = new GameObject("TrainDoorsController (Auto)");
            controller = controllerObject.AddComponent<TrainDoorsController>();
            if (controller == null) return;
            Instance = controller;
        }

        controller.currentTrain = train;
        controller.ConfigureTrain(train);
    }

    public void OnOpenDoorsButtonPressed()
    {
        SetAllDoorsOpen(true);

        StationPlatform nearestStation = FindNearestStation();
        if (nearestStation != null)
            nearestStation.OnTrainArrived();
    }

    public void OnCloseDoorsButtonPressed()
    {
        SetAllDoorsOpen(false);
        CancelBoardingPassengers();
    }

    /// <summary>
    /// Синхронизирует логические двери с состоянием кнопок TrainButton (левая/правая сторона).
    /// </summary>
    public void SyncDoorStateFromButtons()
    {
        EnsureDoorList();

        bool anyOpen = false;
        for (int i = 0; i < allTrainDoors.Length; i++)
        {
            TrainDoor door = allTrainDoors[i];
            if (door == null) continue;

            bool shouldOpen = door.isLeftSide ? TrainButton.LeftDoorsOpen : TrainButton.RightDoorsOpen;
            door.SetOpen(shouldOpen);
            anyOpen |= shouldOpen;
        }

        if (anyOpen)
        {
            StationPlatform nearestStation = FindNearestStation();
            if (nearestStation != null)
                nearestStation.OnTrainArrived();
        }
        else
        {
            CancelBoardingPassengers();
        }
    }

    public TrainDoor[] GetAllTrainDoors()
    {
        EnsureDoorList();
        return allTrainDoors ?? Array.Empty<TrainDoor>();
    }

    public void ConfigureTrain(GameObject train)
    {
        if (train == null) return;
        currentTrain = train;

        TrainCar[] cars = train.GetComponentsInChildren<TrainCar>(true);
        for (int i = 0; i < cars.Length; i++)
        {
            TrainCar car = cars[i];
            if (car == null) continue;

            TrainCarriage carriage = car.GetComponent<TrainCarriage>();
            if (carriage == null)
                carriage = car.GetComponentInChildren<TrainCarriage>(true);
            if (carriage == null)
                carriage = car.gameObject.AddComponent<TrainCarriage>();

            carriage.EnsureAutoSetup();
        }

        TrainCarriage[] carriages = train.GetComponentsInChildren<TrainCarriage>(true);
        for (int i = 0; i < carriages.Length; i++)
        {
            if (carriages[i] != null)
                carriages[i].EnsureAutoSetup();
        }

        RefreshAllTrainDoors();
    }

    public void RefreshAllTrainDoors()
    {
        // Автоматически добавляем/настраиваем TrainCarriage на всех вагонах сцены.
        TrainCar[] cars = FindObjectsByType<TrainCar>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < cars.Length; i++)
        {
            TrainCar car = cars[i];
            if (car == null) continue;

            TrainCarriage carriage = car.GetComponent<TrainCarriage>();
            if (carriage == null)
                carriage = car.GetComponentInChildren<TrainCarriage>(true);
            if (carriage == null)
                carriage = car.gameObject.AddComponent<TrainCarriage>();

            carriage.EnsureAutoSetup();
        }

        TrainCarriage[] carriages = FindObjectsByType<TrainCarriage>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < carriages.Length; i++)
        {
            if (carriages[i] != null)
                carriages[i].EnsureAutoSetup();
        }

        RebuildDoorList();
    }

    private void EnsureDoorList()
    {
        if (allTrainDoors == null)
            allTrainDoors = Array.Empty<TrainDoor>();

        for (int i = 0; i < allTrainDoors.Length; i++)
        {
            if (allTrainDoors[i] == null)
            {
                RebuildDoorList();
                return;
            }
        }

        if (allTrainDoors.Length == 0)
            RebuildDoorList();
    }

    private void RebuildDoorList()
    {
        List<TrainDoor> result = new List<TrainDoor>();
        HashSet<TrainDoor> seen = new HashSet<TrainDoor>();

        TrainCarriage[] carriages = FindObjectsByType<TrainCarriage>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < carriages.Length; i++)
        {
            TrainCarriage carriage = carriages[i];
            if (carriage == null || carriage.doors == null) continue;

            for (int j = 0; j < carriage.doors.Length; j++)
            {
                TrainDoor door = carriage.doors[j];
                if (door == null || !seen.Add(door)) continue;
                result.Add(door);
            }
        }

        TrainDoor[] sceneDoors = FindObjectsByType<TrainDoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < sceneDoors.Length; i++)
        {
            TrainDoor door = sceneDoors[i];
            if (door == null || !seen.Add(door)) continue;
            result.Add(door);
        }

        allTrainDoors = result.ToArray();
    }

    private void SetAllDoorsOpen(bool open)
    {
        EnsureDoorList();
        for (int i = 0; i < allTrainDoors.Length; i++)
        {
            TrainDoor door = allTrainDoors[i];
            if (door != null)
                door.SetOpen(open);
        }
    }

    private void CancelBoardingPassengers()
    {
        Passenger[] passengers = FindObjectsByType<Passenger>(FindObjectsSortMode.None);
        for (int i = 0; i < passengers.Length; i++)
        {
            Passenger passenger = passengers[i];
            if (passenger == null) continue;
            if (passenger.CurrentState != Passenger.State.MovingToDoor) continue;

            passenger.CancelBoarding();
        }
    }

    private void EnsureSwitcherHooks()
    {
        MetroLineSwitcher[] switchers = FindObjectsByType<MetroLineSwitcher>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (int i = 0; i < switchers.Length; i++)
        {
            MetroLineSwitcher switcher = switchers[i];
            if (switcher == null || hookedSwitchers.Contains(switcher)) continue;

            switcher.OnTrainSpawned += HandleTrainSpawned;
            switcher.OnMapRebuilt += HandleMapRebuilt;
            hookedSwitchers.Add(switcher);
        }

        for (int i = hookedSwitchers.Count - 1; i >= 0; i--)
        {
            if (hookedSwitchers[i] != null) continue;
            hookedSwitchers.RemoveAt(i);
        }
    }

    private void HandleTrainSpawned(GameObject train, TrainTrackMarker marker)
    {
        currentTrain = train;
        ConfigureTrain(train);
    }

    private void HandleMapRebuilt()
    {
        RefreshAllTrainDoors();
    }

    private void EnsureNavigatorHook()
    {
        MetroNavigator navigator = MetroNavigator.Instance;
        if (navigator == null)
            navigator = FindFirstObjectByType<MetroNavigator>(FindObjectsInactive.Include);

        if (navigator == null || navigator == hookedNavigator)
            return;

        if (hookedNavigator != null)
            hookedNavigator.OnStationAnnounced -= HandleStationAnnounced;

        hookedNavigator = navigator;
        hookedNavigator.OnStationAnnounced += HandleStationAnnounced;
    }

    private void HandleStationAnnounced(StationData station)
    {
        if (station == null) return;

        StationPlatform platform = FindStationPlatformFor(station);
        if (platform == null) return;

        lastAnnouncedStation = platform;
        platform.EnsurePassengersReady();
    }

    private StationPlatform FindStationPlatformFor(StationData station)
    {
        if (station == null) return null;

        string lineId = null;
        for (int i = 0; i < hookedSwitchers.Count; i++)
        {
            if (hookedSwitchers[i] != null && !string.IsNullOrEmpty(hookedSwitchers[i].CurrentLineId))
            {
                lineId = hookedSwitchers[i].CurrentLineId;
                break;
            }
        }

        string exactName = !string.IsNullOrEmpty(lineId) && !string.IsNullOrEmpty(station.id)
            ? $"Station_{lineId}_{station.id}"
            : null;

        Transform[] transforms = FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        Transform best = null;

        for (int i = 0; i < transforms.Length; i++)
        {
            Transform t = transforms[i];
            if (t == null || !t.name.StartsWith("Station_", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(exactName) && string.Equals(t.name, exactName, StringComparison.OrdinalIgnoreCase))
            {
                best = t;
                break;
            }

            if (!string.IsNullOrEmpty(station.id) &&
                t.name.EndsWith("_" + station.id, StringComparison.OrdinalIgnoreCase))
            {
                if (best == null)
                    best = t;
            }
        }

        if (best == null) return null;

        StationPlatform platform = best.GetComponent<StationPlatform>();
        if (platform == null)
            platform = best.gameObject.AddComponent<StationPlatform>();
        platform.EnsurePassengersReady();
        return platform;
    }

    private StationPlatform FindNearestStation()
    {
        // Находим опорную точку поезда: его головной вагон (контроллер может быть создан в (0,0,0)).
        Vector3 referencePosition = GetTrainReferencePosition();

        StationPlatform[] stations = FindObjectsByType<StationPlatform>(FindObjectsSortMode.None);
        StationPlatform nearest = null;
        float minDistance = float.MaxValue;

        for (int i = 0; i < stations.Length; i++)
        {
            StationPlatform station = stations[i];
            if (station == null) continue;

            float distance = DistanceFromTrainTo(station.transform.position, referencePosition);
            if (distance <= stationSearchRadius && distance < minDistance)
            {
                minDistance = distance;
                nearest = station;
            }
        }

        if (nearest != null)
            return nearest;

        // Нет ни одной StationPlatform — ищем объект станции по имени и добавляем компонент сами.
        Transform[] allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        Transform nearestStationRoot = null;
        minDistance = float.MaxValue;

        for (int i = 0; i < allTransforms.Length; i++)
        {
            Transform t = allTransforms[i];
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            if (!t.name.StartsWith("Station_", StringComparison.OrdinalIgnoreCase)) continue;

            float distance = DistanceFromTrainTo(t.position, referencePosition);
            if (distance <= stationSearchRadius && distance < minDistance)
            {
                minDistance = distance;
                nearestStationRoot = t;
            }
        }

        if (nearestStationRoot == null)
            return lastAnnouncedStation;

        StationPlatform created = nearestStationRoot.GetComponent<StationPlatform>();
        if (created == null)
            created = nearestStationRoot.gameObject.AddComponent<StationPlatform>();
        created.EnsureAutoSetup();
        return created;
    }

    private Vector3 GetTrainReferencePosition()
    {
        if (currentTrain != null)
        {
            TrainCar[] cars = currentTrain.GetComponentsInChildren<TrainCar>(true);
            if (cars.Length > 0 && cars[0] != null)
                return cars[0].transform.position;
            return currentTrain.transform.position;
        }

        TrainCar anyCar = FindFirstObjectByType<TrainCar>();
        if (anyCar != null)
            return anyCar.transform.position;

        return transform.position;
    }

    private float DistanceFromTrainTo(Vector3 worldPosition, Vector3 fallbackReference)
    {
        if (currentTrain != null)
        {
            TrainCar[] cars = currentTrain.GetComponentsInChildren<TrainCar>(true);
            float best = float.MaxValue;
            for (int i = 0; i < cars.Length; i++)
            {
                if (cars[i] == null) continue;
                float d = Vector3.Distance(cars[i].transform.position, worldPosition);
                if (d < best) best = d;
            }
            if (best < float.MaxValue) return best;
        }

        return Vector3.Distance(fallbackReference, worldPosition);
    }

    [ContextMenu("Auto Configure Trains Now")]
    public void AutoConfigureNow()
    {
        EnsureSwitcherHooks();
        RefreshAllTrainDoors();
        Debug.Log($"[TrainDoorsController] Авто-настройка завершена. Дверей: {allTrainDoors.Length}.", this);
    }
}
