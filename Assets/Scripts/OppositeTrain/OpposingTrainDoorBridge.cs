using System;
using UnityEngine;

[DisallowMultipleComponent]
public class OpposingTrainDoorBridge : MonoBehaviour
{
    [Serializable]
    public class DoorLeafData
    {
        public Transform leaf;
        public Vector3 phase1Offset;
        public Vector3 phase2Offset;
    }

    [Serializable]
    public class DoorSideData
    {
        public DoorLeafData[] leaves = Array.Empty<DoorLeafData>();
        [Range(0.05f, 0.95f)]
        public float phase1Split = 0.5f;
    }

    [Header("Створки дверей")]
    [SerializeField] private DoorSideData leftDoors = new DoorSideData();
    [SerializeField] private DoorSideData rightDoors = new DoorSideData();

    [Header("Скорость анимации")]
    [Min(0.05f)]
    [SerializeField] private float animationSpeed = 3f;

    [SerializeField] private bool isOpen;

    private float leftProgress;
    private float rightProgress;
    private Vector3[] leftClosedPos;
    private Vector3[] rightClosedPos;

    private void Awake()
    {
        leftClosedPos = CachePositions(leftDoors);
        rightClosedPos = CachePositions(rightDoors);
    }

    public void SetDoorsOpen(bool open)
    {
        isOpen = open;
    }

    private void Update()
    {
        float target = isOpen ? 1f : 0f;
        leftProgress = Mathf.MoveTowards(leftProgress, target, Time.deltaTime * animationSpeed);
        rightProgress = Mathf.MoveTowards(rightProgress, target, Time.deltaTime * animationSpeed);

        ApplyProgress(leftDoors, leftClosedPos, leftProgress);
        ApplyProgress(rightDoors, rightClosedPos, rightProgress);
    }

    private static Vector3[] CachePositions(DoorSideData side)
    {
        if (side == null || side.leaves == null || side.leaves.Length == 0)
            return Array.Empty<Vector3>();

        var cached = new Vector3[side.leaves.Length];
        for (int i = 0; i < side.leaves.Length; i++)
        {
            if (side.leaves[i] != null && side.leaves[i].leaf != null)
                cached[i] = side.leaves[i].leaf.localPosition;
        }
        return cached;
    }

    private static void ApplyProgress(DoorSideData side, Vector3[] closedPos, float progress)
    {
        if (side == null || side.leaves == null || closedPos == null) return;
        if (side.leaves.Length != closedPos.Length) return;

        float split = Mathf.Clamp(side.phase1Split, 0.01f, 0.99f);
        float p1 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / split));
        float p2 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - split) / (1f - split)));

        for (int i = 0; i < side.leaves.Length; i++)
        {
            var d = side.leaves[i];
            if (d == null || d.leaf == null) continue;
            d.leaf.localPosition = closedPos[i] + d.phase1Offset * p1 + d.phase2Offset * p2;
        }
    }
}