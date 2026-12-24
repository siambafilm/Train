using System.Collections.Generic;
using UnityEngine;

public class TrainCarriage : MonoBehaviour
{
    [Header("Места для пассажиров")]
    public List<Transform> allSlots = new List<Transform>();

    [Header("Двери вагона")]
    public TrainDoor[] doors = new TrainDoor[0];

    private readonly Dictionary<Transform, Passenger> occupiedSlots = new Dictionary<Transform, Passenger>();

    public int FreeSlotCount
    {
        get
        {
            int free = 0;
            for (int i = 0; i < allSlots.Count; i++)
            {
                Transform slot = allSlots[i];
                if (slot != null && !occupiedSlots.ContainsKey(slot))
                    free++;
            }
            return free;
        }
    }

    public bool HasFreeSpace => FreeSlotCount > 0;

    private struct DoorOpening
    {
        public bool isLeftSide;
        public Vector3 center;
        public List<Transform> leaves;
    }

    public void EnsureAutoSetup()
    {
        if (allSlots == null)
            allSlots = new List<Transform>();
        allSlots.RemoveAll(slot => slot == null);

        EnsureSlots();
        EnsureDoors();

        if (doors == null)
            doors = new TrainDoor[0];
    }

    [ContextMenu("Auto Configure Carriage")]
    private void AutoConfigureContext()
    {
        EnsureAutoSetup();
        Debug.Log($"[TrainCarriage] {name}: auto-configured, slots={allSlots.Count}, doors={doors.Length}.", this);
    }

    public Transform ClaimFreeSlot(Passenger passenger)
    {
        return ClaimNearestFreeSlot(passenger, transform.position);
    }

    /// <summary>Закрепляет за пассажиром ближайшее свободное место, чтобы он не шёл через весь вагон.</summary>
    public Transform ClaimNearestFreeSlot(Passenger passenger, Vector3 fromPosition)
    {
        if (passenger == null) return null;

        Transform bestSlot = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < allSlots.Count; i++)
        {
            Transform slot = allSlots[i];
            if (slot == null) continue;
            if (occupiedSlots.ContainsKey(slot)) continue;

            float distance = (slot.position - fromPosition).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestSlot = slot;
            }
        }

        if (bestSlot == null) return null;

        occupiedSlots[bestSlot] = passenger;
        return bestSlot;
    }

    public void ReleaseSlot(Transform slot)
    {
        if (slot == null) return;
        occupiedSlots.Remove(slot);
    }

    public void DisembarkPassengers(float exitRatio, Vector3 platformExitPoint)
    {
        if (occupiedSlots.Count == 0) return;
        if (exitRatio <= 0f) return;

        List<Passenger> passengers = new List<Passenger>(occupiedSlots.Values);
        passengers.RemoveAll(passenger => passenger == null);
        if (passengers.Count == 0) return;

        // Перемешиваем, чтобы выходили случайные пассажиры.
        for (int i = 0; i < passengers.Count; i++)
        {
            int randomIndex = Random.Range(i, passengers.Count);
            Passenger temp = passengers[i];
            passengers[i] = passengers[randomIndex];
            passengers[randomIndex] = temp;
        }

        int countToExit = Mathf.CeilToInt(passengers.Count * Mathf.Clamp01(exitRatio));
        for (int i = 0; i < countToExit && i < passengers.Count; i++)
        {
            Passenger passenger = passengers[i];
            if (passenger == null) continue;

            TrainDoor closestDoor = FindClosestDoor(passenger.transform.position);
            if (closestDoor == null) continue;

            passenger.StartExiting(closestDoor, platformExitPoint);
        }
    }

    private TrainDoor FindClosestDoor(Vector3 fromPosition)
    {
        TrainDoor closestDoor = null;
        float minDistance = float.MaxValue;

        for (int i = 0; i < doors.Length; i++)
        {
            TrainDoor door = doors[i];
            if (door == null) continue;

            Vector3 doorPosition = door.enterPoint != null
                ? door.enterPoint.position
                : door.transform.position;

            float distance = Vector3.Distance(fromPosition, doorPosition);
            if (distance < minDistance)
            {
                minDistance = distance;
                closestDoor = door;
            }
        }

        return closestDoor;
    }

    // -------------------------------------------------------------------
    //  Автоматическая настройка мест и дверей
    // -------------------------------------------------------------------

    private void EnsureSlots()
    {
        if (allSlots.Count > 0)
            return;

        // Если в иерархии уже есть готовые места (например, дочерний объект Slots) — используем их.
        Transform[] transforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform t = transforms[i];
            if (t == null || t == transform) continue;
            if (!t.name.StartsWith("Slots", System.StringComparison.OrdinalIgnoreCase)) continue;

            for (int childIndex = 0; childIndex < t.childCount; childIndex++)
            {
                Transform child = t.GetChild(childIndex);
                if (child != null && !allSlots.Contains(child))
                    allSlots.Add(child);
            }
            if (allSlots.Count > 0)
                return;
        }

        GenerateAutoSlots();
    }

    private void GenerateAutoSlots()
    {
        Vector3 right = transform.right;
        Vector3 forward = transform.forward;
        Vector3 up = transform.up;

        bool hasBounds = TryGetCarriageBounds(out Bounds bounds);
        float width = 4.8f;
        float length = 14f;
        Vector3 center = transform.position + up * 1.5f;

        if (hasBounds && bounds.size.sqrMagnitude > 0.01f)
        {
            ProjectBounds(bounds, right, out float minR, out float maxR);
            ProjectBounds(bounds, forward, out float minF, out float maxF);
            ProjectBounds(bounds, up, out float minU, out float maxU);

            width = Mathf.Abs(maxR - minR);
            length = Mathf.Abs(maxF - minF);
            center = right * ((minR + maxR) * 0.5f)
                   + forward * ((minF + maxF) * 0.5f)
                   + up * ((minU + maxU) * 0.5f);
        }

        width = Mathf.Max(width, 1.5f);
        length = Mathf.Max(length, 2f);

        int columns = width >= 12f ? 4 : (width >= 7f ? 3 : 2);
        float usableWidth = width * 0.62f;
        // Оставляем запас с торцов, чтобы места не выходили за вагон и не попадали в соседний.
        float usableLength = Mathf.Max(1.5f, length - 6f);
        int rows = Mathf.Clamp(Mathf.RoundToInt(usableLength / 2.1f), 2, 10);

        GameObject slotsRootObject = new GameObject("AutoSlots");
        slotsRootObject.transform.position = center;
        slotsRootObject.transform.rotation = transform.rotation;
        slotsRootObject.transform.SetParent(transform, true);

        int index = 0;
        for (int row = 0; row < rows; row++)
        {
            float rowT = rows <= 1 ? 0.5f : row / (float)(rows - 1);
            float forwardOffset = Mathf.Lerp(-usableLength * 0.5f, usableLength * 0.5f, rowT);

            for (int col = 0; col < columns; col++)
            {
                float colT = columns <= 1 ? 0.5f : col / (float)(columns - 1);
                float rightOffset = columns == 1
                    ? 0f
                    : Mathf.Lerp(-usableWidth * 0.5f, usableWidth * 0.5f, colT);

                Vector3 position = center + right * rightOffset + forward * forwardOffset;
                GameObject slotObject = new GameObject($"Slot_{index:D2}");
                slotObject.transform.position = position;
                slotObject.transform.rotation = transform.rotation;
                slotObject.transform.SetParent(slotsRootObject.transform, true);

                allSlots.Add(slotObject.transform);
                index++;
            }
        }
    }

    private void EnsureDoors()
    {
        List<Transform> leaves = DiscoverDoorLeaves();
        if (leaves.Count == 0)
        {
            // Если новые двери не найдены, оставляем уже настроенные вручную.
            if (doors == null)
                doors = new TrainDoor[0];
            return;
        }

        Vector3 right = transform.right;
        Vector3 forward = transform.forward;
        Vector3 referenceCenter = GetReferenceCenter();
        float carriageLength = EstimateCarriageLength();

        List<DoorOpening> openings = BuildDoorOpenings(leaves, referenceCenter, right, forward, carriageLength);
        if (openings.Count == 0)
            return;

        TrainDoor[] existingDoors = GetComponentsInChildren<TrainDoor>(true);
        bool[] usedExisting = new bool[existingDoors.Length];
        List<TrainDoor> configuredDoors = new List<TrainDoor>(openings.Count);

        for (int i = 0; i < openings.Count; i++)
        {
            DoorOpening opening = openings[i];
            TrainDoor door = FindBestExistingDoor(
                existingDoors, usedExisting, opening, referenceCenter, right, forward, carriageLength);
            int openingIndex = CountOpeningsOnSide(openings, i, opening.isLeftSide);

            if (door == null)
            {
                string doorName = $"TrainDoor_{(opening.isLeftSide ? "L" : "R")}_{openingIndex}";
                GameObject doorObject = new GameObject(doorName);
                doorObject.transform.position = opening.center;
                doorObject.transform.rotation = transform.rotation;
                doorObject.transform.SetParent(transform, true);
                door = doorObject.AddComponent<TrainDoor>();
            }

            door.EnsureConfigured(this, opening.isLeftSide, opening.center);
            configuredDoors.Add(door);
        }

        // Сохраняем дополнительные ручные двери, если они не совпали с найденными группами.
        for (int i = 0; i < existingDoors.Length; i++)
        {
            TrainDoor existing = existingDoors[i];
            if (existing == null || usedExisting[i] || configuredDoors.Contains(existing))
                continue;

            if (existing.parentCarriage == null)
                existing.parentCarriage = this;
            Vector3 offset = existing.transform.position - referenceCenter;
            existing.isLeftSide = Vector3.Dot(offset, right) < 0f;
            if (existing.enterPoint == null)
                existing.enterPoint = existing.CreateEnterPoint(existing.transform.position).transform;
            configuredDoors.Add(existing);
        }

        doors = configuredDoors.ToArray();
    }

    private static int CountOpeningsOnSide(List<DoorOpening> openings, int currentIndex, bool leftSide)
    {
        int count = 0;
        for (int i = 0; i < currentIndex; i++)
        {
            if (openings[i].isLeftSide == leftSide)
                count++;
        }
        return count;
    }

    private List<Transform> DiscoverDoorLeaves()
    {
        List<Transform> result = new List<Transform>();

        DoorAnimator animator = GetComponent<DoorAnimator>();
        if (animator == null)
            animator = GetComponentInChildren<DoorAnimator>(true);
        if (animator != null)
        {
            Transform[] animatedLeaves = animator.GetAllLeaves();
            for (int i = 0; i < animatedLeaves.Length; i++)
                AddUniqueLeaf(result, animatedLeaves[i]);
        }

        // Основное правило — имя начинается с "door" (door3, doorXXXXX, door1.001 и т.п.).
        List<Transform> namedLeaves = new List<Transform>();
        Transform[] allTransforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < allTransforms.Length; i++)
        {
            Transform t = allTransforms[i];
            if (t == null || t == transform) continue;
            if (!t.name.StartsWith("door", System.StringComparison.OrdinalIgnoreCase)) continue;
            AddUniqueLeaf(namedLeaves, t);
        }

        // Убираем родительские объекты, если у них есть дочерние совпадения — дверью считаем створку/лист.
        for (int i = 0; i < namedLeaves.Count; i++)
        {
            Transform candidate = namedLeaves[i];
            bool hasNamedChild = false;
            for (int j = 0; j < namedLeaves.Count; j++)
            {
                if (i == j) continue;
                if (namedLeaves[j].IsChildOf(candidate))
                {
                    hasNamedChild = true;
                    break;
                }
            }
            if (!hasNamedChild)
                AddUniqueLeaf(result, candidate);
        }

        // Если имён с префиксом door и створок DoorAnimator нет,
        // поддерживаем имена вида LDoor/RDoor (содержат "door").
        if (result.Count == 0)
        {
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null || t == transform) continue;
                if (t.name.IndexOf("door", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (t.name.StartsWith("CarDoors", System.StringComparison.OrdinalIgnoreCase)) continue;
                AddUniqueLeaf(result, t);
            }
        }

        return result;
    }

    private static void AddUniqueLeaf(List<Transform> list, Transform leaf)
    {
        if (leaf == null) return;
        if (!list.Contains(leaf))
            list.Add(leaf);
    }

    private List<DoorOpening> BuildDoorOpenings(
        List<Transform> leaves,
        Vector3 referenceCenter,
        Vector3 right,
        Vector3 forward,
        float carriageLength)
    {
        List<Transform> leftLeaves = new List<Transform>();
        List<Transform> rightLeaves = new List<Transform>();

        for (int i = 0; i < leaves.Count; i++)
        {
            Transform leaf = leaves[i];
            if (leaf == null) continue;
            Vector3 offset = leaf.position - referenceCenter;
            if (Vector3.Dot(offset, right) < 0f)
                leftLeaves.Add(leaf);
            else
                rightLeaves.Add(leaf);
        }

        List<DoorOpening> openings = new List<DoorOpening>();
        CollectSideOpenings(leftLeaves, true, forward, carriageLength, openings);
        CollectSideOpenings(rightLeaves, false, forward, carriageLength, openings);
        return openings;
    }

    private void CollectSideOpenings(
        List<Transform> sideLeaves,
        bool isLeftSide,
        Vector3 forward,
        float carriageLength,
        List<DoorOpening> result)
    {
        if (sideLeaves.Count == 0) return;

        sideLeaves.Sort((a, b) =>
            Vector3.Dot(a.position, forward).CompareTo(Vector3.Dot(b.position, forward)));

        float maxGap = 0f;
        for (int i = 1; i < sideLeaves.Count; i++)
        {
            float gap = Vector3.Dot(sideLeaves[i].position - sideLeaves[i - 1].position, forward);
            if (gap > maxGap) maxGap = gap;
        }

        float mergeThreshold = Mathf.Max(maxGap * 0.55f, carriageLength * 0.18f);
        if (mergeThreshold < 0.25f) mergeThreshold = 0.25f;

        List<Transform> currentGroup = new List<Transform>(2);
        for (int i = 0; i < sideLeaves.Count; i++)
        {
            Transform leaf = sideLeaves[i];
            if (currentGroup.Count == 0)
            {
                currentGroup.Add(leaf);
                continue;
            }

            float gap = Vector3.Dot(leaf.position - currentGroup[currentGroup.Count - 1].position, forward);
            if (currentGroup.Count < 2 && gap > 0f && gap <= mergeThreshold)
            {
                currentGroup.Add(leaf);
            }
            else
            {
                AddOpening(currentGroup, isLeftSide, result);
                currentGroup = new List<Transform>(2) { leaf };
            }
        }

        if (currentGroup.Count > 0)
            AddOpening(currentGroup, isLeftSide, result);
    }

    private static void AddOpening(List<Transform> groupLeaves, bool isLeftSide, List<DoorOpening> result)
    {
        if (groupLeaves == null || groupLeaves.Count == 0) return;

        Vector3 sum = Vector3.zero;
        int count = 0;
        for (int i = 0; i < groupLeaves.Count; i++)
        {
            Transform leaf = groupLeaves[i];
            if (leaf == null) continue;
            sum += leaf.position;
            count++;
        }

        if (count == 0) return;

        result.Add(new DoorOpening
        {
            isLeftSide = isLeftSide,
            center = sum / count,
            leaves = new List<Transform>(groupLeaves)
        });
    }

    private static TrainDoor FindBestExistingDoor(
        TrainDoor[] existingDoors,
        bool[] used,
        DoorOpening opening,
        Vector3 carriagePosition,
        Vector3 right,
        Vector3 forward,
        float carriageLength)
    {
        TrainDoor best = null;
        float bestDistance = float.MaxValue;
        float threshold = Mathf.Max(carriageLength * 0.25f, 2f);

        for (int i = 0; i < existingDoors.Length; i++)
        {
            TrainDoor door = existingDoors[i];
            if (door == null || used[i]) continue;

            Vector3 offset = door.transform.position - opening.center;
            float along = Mathf.Abs(Vector3.Dot(offset, forward));
            float lateral = Mathf.Abs(Vector3.Dot(offset, right));

            bool onOpeningLeaf = false;
            for (int leafIndex = 0; leafIndex < opening.leaves.Count; leafIndex++)
            {
                Transform leaf = opening.leaves[leafIndex];
                if (leaf == null) continue;
                if (door.transform == leaf || door.transform.IsChildOf(leaf))
                {
                    onOpeningLeaf = true;
                    break;
                }
            }

            if (!onOpeningLeaf)
            {
                bool doorIsLeft = Vector3.Dot(door.transform.position - carriagePosition, right) < 0f;
                if (doorIsLeft != opening.isLeftSide) continue;
                if (along > threshold || lateral > threshold * 2f) continue;
            }

            if (along < bestDistance)
            {
                bestDistance = along;
                best = door;
            }
        }

        if (best != null)
        {
            for (int i = 0; i < existingDoors.Length; i++)
            {
                if (existingDoors[i] == best)
                {
                    used[i] = true;
                    break;
                }
            }
        }

        return best;
    }

    private Vector3 GetReferenceCenter()
    {
        if (TryGetCarriageBounds(out Bounds bounds) && bounds.size.sqrMagnitude > 0.01f)
            return bounds.center;

        return transform.position;
    }

    private float EstimateCarriageLength()
    {
        if (TryGetCarriageBounds(out Bounds bounds) && bounds.size.sqrMagnitude > 0.01f)
        {
            ProjectBounds(bounds, transform.forward, out float minF, out float maxF);
            float length = Mathf.Abs(maxF - minF);
            if (length > 0.5f) return length;
        }
        return 12f;
    }

    private bool TryGetCarriageBounds(out Bounds bounds)
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;
        bounds = new Bounds(transform.position, Vector3.zero);

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null) continue;
            // Отключённые рендереры (например, огромный служебный куб корня префаба)
            // не должны раздувать габариты вагона и смещать места/двери.
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            if (renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer) continue;

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return hasBounds;
    }

    private static void ProjectBounds(Bounds bounds, Vector3 axis, out float min, out float max)
    {
        Vector3 c = bounds.center;
        Vector3 e = bounds.extents;
        Vector3 a = axis.normalized;

        min = float.MaxValue;
        max = float.MinValue;

        for (int x = -1; x <= 1; x += 2)
        {
            for (int y = -1; y <= 1; y += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = c + new Vector3(e.x * x, e.y * y, e.z * z);
                    float value = Vector3.Dot(corner, a);
                    if (value < min) min = value;
                    if (value > max) max = value;
                }
            }
        }
    }

    private void OnDrawGizmos()
    {
        if (allSlots == null) return;

        for (int i = 0; i < allSlots.Count; i++)
        {
            Transform slot = allSlots[i];
            if (slot == null) continue;

            bool isOccupied = occupiedSlots != null && occupiedSlots.ContainsKey(slot);
            Gizmos.color = isOccupied ? Color.red : Color.green;
            Gizmos.DrawWireCube(slot.position, Vector3.one * 0.4f);
        }
    }
}
