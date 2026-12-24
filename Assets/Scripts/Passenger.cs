using System.Collections.Generic;
using UnityEngine;

public class Passenger : MonoBehaviour
{
    public enum State
    {
        Waiting,
        MovingToDoor,
        MovingToSlot,
        InsideTrain,
        ExitingToDoor,
        ExitingToPlatform
    }

    [Header("Перемещение")]
    [Min(0.01f)]
    public float moveSpeed = 6.5f;
    [Tooltip("Минимальная дистанция между пассажирами, чтобы кубики не пересекались.")]
    [Min(0.05f)]
    public float separationRadius = 1.3f;

    private static readonly List<Passenger> ActivePassengers = new List<Passenger>();

    private State currentState = State.Waiting;

    private TrainDoor targetDoor;
    private TrainCarriage targetCarriage;
    private Transform mySlot;

    private Vector3 approachPosition;
    private bool hasApproachPosition;
    private bool hasEntryPermission;
    private bool enteringDoor;

    private Vector3 exitDoorPos;
    private Vector3 exitPlatformPos;

    public State CurrentState => currentState;
    public bool IsWaiting => currentState == State.Waiting;

    private void OnEnable()
    {
        if (!ActivePassengers.Contains(this))
            ActivePassengers.Add(this);
    }

    private void OnDisable()
    {
        ActivePassengers.Remove(this);
    }

    private void Update()
    {
        switch (currentState)
        {
            case State.Waiting:
            case State.InsideTrain:
                break;

            case State.MovingToDoor:
                UpdateMovingToDoor();
                break;

            case State.MovingToSlot:
                UpdateMovingToSlot();
                break;

            case State.ExitingToDoor:
                if (MoveToFlat(exitDoorPos))
                    currentState = State.ExitingToPlatform;
                break;

            case State.ExitingToPlatform:
                if (MoveToFlat(exitPlatformPos))
                    Destroy(gameObject);
                break;
        }
    }

    public void StartBoarding(TrainDoor door)
    {
        StartBoarding(door, door != null ? door.GetEnterPosition() : Vector3.zero);
    }

    /// <summary>Отправляет пассажира к точке сбора у двери (толпой), вход разрешается отдельно.</summary>
    public void StartBoarding(TrainDoor door, Vector3 crowdApproachPosition)
    {
        if (currentState != State.Waiting) return;
        if (door == null) return;

        targetDoor = door;
        approachPosition = crowdApproachPosition;
        hasApproachPosition = true;
        hasEntryPermission = false;
        enteringDoor = false;
        currentState = State.MovingToDoor;
    }

    /// <summary>Разрешает конкретному пассажиру войти в дверь (заход по одному на дверь).</summary>
    public void AllowEntry()
    {
        if (currentState != State.MovingToDoor) return;
        if (targetDoor == null) return;
        hasEntryPermission = true;
    }

    public void CancelBoarding()
    {
        if (currentState != State.MovingToDoor) return;

        targetDoor = null;
        hasApproachPosition = false;
        hasEntryPermission = false;
        enteringDoor = false;
        currentState = State.Waiting;
    }

    public void StartExiting(TrainDoor door, Vector3 platformExitPoint)
    {
        if (currentState != State.InsideTrain && currentState != State.MovingToSlot) return;

        Vector3 doorPosition = transform.position;
        if (door != null)
        {
            doorPosition = door.enterPoint != null
                ? door.enterPoint.position
                : door.transform.position;
        }

        if (targetCarriage != null && mySlot != null)
            targetCarriage.ReleaseSlot(mySlot);

        mySlot = null;
        targetDoor = null;
        transform.SetParent(null, true);

        exitDoorPos = doorPosition;
        exitPlatformPos = platformExitPoint;
        currentState = State.ExitingToDoor;
    }

    private void UpdateMovingToDoor()
    {
        if (targetDoor == null || !targetDoor.isOpen)
        {
            CancelBoarding();
            return;
        }

        if (!enteringDoor)
        {
            Vector3 approach = hasApproachPosition ? approachPosition : targetDoor.GetEnterPosition();
            if (!MoveToFlat(approach))
            {
                ApplySeparationFromOtherPassengers();
                return;
            }

            if (!hasEntryPermission)
            {
                ApplySeparationFromOtherPassengers();
                return;
            }

            enteringDoor = true;
        }

        Vector3 doorPosition = targetDoor.GetEnterPosition();
        if (!MoveToFlat(doorPosition))
            return;

        if (!targetDoor.CanBoard)
        {
            CancelBoarding();
            return;
        }

        TrainCarriage carriage = targetDoor.parentCarriage;
        Transform slot = carriage.ClaimNearestFreeSlot(this, doorPosition);
        if (slot == null)
        {
            CancelBoarding();
            return;
        }

        targetCarriage = carriage;
        mySlot = slot;
        currentState = State.MovingToSlot;
    }

    private void UpdateMovingToSlot()
    {
        if (mySlot == null)
        {
            targetDoor = null;
            currentState = State.Waiting;
            return;
        }

        if (!MoveTo3D(mySlot.position)) return;

        transform.SetParent(mySlot, true);
        transform.localPosition = Vector3.zero;
        currentState = State.InsideTrain;
    }

    private bool MoveToFlat(Vector3 targetPosition)
    {
        Vector3 currentPosition = transform.position;
        Vector3 flatTarget = new Vector3(targetPosition.x, currentPosition.y, targetPosition.z);

        transform.position = Vector3.MoveTowards(
            currentPosition,
            flatTarget,
            moveSpeed * Time.deltaTime);

        Vector3 delta = transform.position - flatTarget;
        delta.y = 0f;
        return delta.sqrMagnitude <= 0.0004f;
    }

    private bool MoveTo3D(Vector3 targetPosition)
    {
        transform.position = Vector3.MoveTowards(
            transform.position,
            targetPosition,
            moveSpeed * Time.deltaTime);

        return (transform.position - targetPosition).sqrMagnitude <= 0.0004f;
    }

    private void ApplySeparationFromOtherPassengers()
    {
        float radius = Mathf.Max(0.05f, separationRadius);
        float radiusSq = radius * radius;
        Vector3 myPosition = transform.position;

        for (int i = 0; i < ActivePassengers.Count; i++)
        {
            Passenger other = ActivePassengers[i];
            if (other == null || other == this) continue;
            if (other.currentState != State.Waiting &&
                other.currentState != State.MovingToDoor &&
                other.currentState != State.ExitingToPlatform)
                continue;

            Vector3 delta = myPosition - other.transform.position;
            delta.y = 0f;
            float sqr = delta.sqrMagnitude;
            if (sqr >= radiusSq) continue;

            if (sqr < 0.0001f)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                delta = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                sqr = 1f;
            }

            float distance = Mathf.Sqrt(sqr);
            float push = (radius - Mathf.Min(distance, radius)) * 0.5f;
            myPosition += delta.normalized * push;
        }

        myPosition.y = transform.position.y;
        transform.position = myPosition;
    }
}
