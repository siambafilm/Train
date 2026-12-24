using System;
using UnityEngine;

public class DoorAnimator : MonoBehaviour
{
    [Serializable]
    public class DoorLeaf
    {
        [Tooltip("Створка двери (Transform)")]
        public Transform leaf;

        [Tooltip("Смещение створки в фазе 1 — общий сдвиг в бок. " +
                 "У всех створок стороны обычно одинаковый (двигаются вместе).")]
        public Vector3 phase1Offset;

        [Tooltip("Смещение створки в фазе 2 — дополнительный разъезд в стороны. " +
                 "У левой и правой створок обычно противоположные направления.")]
        public Vector3 phase2Offset;
    }

    [Serializable]
    public class DoorSide
    {
        [Tooltip("Все створки этой стороны (обычно 2 для двустворчатой двери)")]
        public DoorLeaf[] leaves = new DoorLeaf[0];

        [Tooltip("Доля прогресса, отводимая на фазу 1. Например 0.5 — половина времени на сдвиг в бок, половина на разъезд.")]
        [Range(0.05f, 0.95f)]
        public float phase1Split = 0.5f;
    }

    [Header("Левая сторона")]
    [SerializeField] private DoorSide leftSide = new DoorSide();

    [Header("Правая сторона")]
    [SerializeField] private DoorSide rightSide = new DoorSide();

    [Header("Настройки анимации")]
    [Tooltip("Скорость анимации в 'прогрессе за секунду'. 1 = полностью открыть за 1 секунду.")]
    [SerializeField] private float animationSpeed = 3f;

    // Текущий прогресс 0..1 по каждой стороне
    private float leftProgress;
    private float rightProgress;

    // Закэшированные закрытые позиции створок
    private Vector3[] leftClosedPositions;
    private Vector3[] rightClosedPositions;

    /// <summary>Створки левой стороны (для авто-настройки дверей вагона).</summary>
    public Transform[] GetLeftLeaves()
    {
        return ExtractLeaves(leftSide);
    }

    /// <summary>Створки правой стороны (для авто-настройки дверей вагона).</summary>
    public Transform[] GetRightLeaves()
    {
        return ExtractLeaves(rightSide);
    }

    /// <summary>Все створки обеих сторон.</summary>
    public Transform[] GetAllLeaves()
    {
        Transform[] left = GetLeftLeaves();
        Transform[] right = GetRightLeaves();
        if (left.Length == 0) return right;
        if (right.Length == 0) return left;

        Transform[] result = new Transform[left.Length + right.Length];
        left.CopyTo(result, 0);
        right.CopyTo(result, left.Length);
        return result;
    }

    private static Transform[] ExtractLeaves(DoorSide side)
    {
        if (side == null || side.leaves == null || side.leaves.Length == 0)
            return Array.Empty<Transform>();

        int count = 0;
        for (int i = 0; i < side.leaves.Length; i++)
        {
            if (side.leaves[i] != null && side.leaves[i].leaf != null)
                count++;
        }
        if (count == 0) return Array.Empty<Transform>();

        var result = new Transform[count];
        int index = 0;
        for (int i = 0; i < side.leaves.Length; i++)
        {
            DoorLeaf leaf = side.leaves[i];
            if (leaf == null || leaf.leaf == null) continue;
            result[index++] = leaf.leaf;
        }
        return result;
    }

    void Start()
    {
        leftClosedPositions  = CacheClosedPositions(leftSide,  "Левая сторона");
        rightClosedPositions = CacheClosedPositions(rightSide, "Правая сторона");
    }

    void Update()
    {
        // Левая сторона
        leftProgress = AdvanceProgress(leftProgress, TrainButton.LeftDoorsOpen);
        ApplyProgress(leftSide, leftClosedPositions, leftProgress);

        // Правая сторона
        rightProgress = AdvanceProgress(rightProgress, TrainButton.RightDoorsOpen);
        ApplyProgress(rightSide, rightClosedPositions, rightProgress);
    }

    private float AdvanceProgress(float progress, bool targetOpen)
    {
        float target = targetOpen ? 1f : 0f;
        return Mathf.MoveTowards(progress, target, Time.deltaTime * animationSpeed);
    }

    private Vector3[] CacheClosedPositions(DoorSide side, string sideName)
    {
        if (side == null || side.leaves == null || side.leaves.Length == 0)
        {
            Debug.LogError($"DoorAnimator: {sideName} — не заданы створки.");
            return Array.Empty<Vector3>();
        }

        var result = new Vector3[side.leaves.Length];
        for (int i = 0; i < side.leaves.Length; i++)
        {
            var data = side.leaves[i];
            if (data == null || data.leaf == null)
            {
                Debug.LogError($"DoorAnimator: {sideName}, створка {i} — Transform не назначен.");
                continue;
            }
            result[i] = data.leaf.localPosition;
        }
        return result;
    }

    private void ApplyProgress(DoorSide side, Vector3[] closedPositions, float progress)
    {
        if (side == null || side.leaves == null || closedPositions == null) return;
        if (closedPositions.Length != side.leaves.Length) return;

        float split = Mathf.Clamp(side.phase1Split, 0.01f, 0.99f);

        // Разбиваем прогресс на две фазы и сглаживаем каждую
        float phase1T = Mathf.Clamp01(progress / split);
        float phase2T = Mathf.Clamp01((progress - split) / (1f - split));
        phase1T = Mathf.SmoothStep(0f, 1f, phase1T);
        phase2T = Mathf.SmoothStep(0f, 1f, phase2T);

        for (int i = 0; i < side.leaves.Length; i++)
        {
            var data = side.leaves[i];
            if (data == null || data.leaf == null) continue;

            Vector3 offset = data.phase1Offset * phase1T + data.phase2Offset * phase2T;
            data.leaf.localPosition = closedPositions[i] + offset;
        }
    }
}