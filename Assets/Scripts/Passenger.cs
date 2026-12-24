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
    public float moveSpeed = 3f;

    private State currentState = State.Waiting;

    private TrainDoor targetDoor;
    private TrainCarriage targetCarriage;
    private Transform mySlot;

    private Vector3 exitDoorPos;
    private Vector3 exitPlatformPos;

    public State CurrentState => currentState;
    public bool IsWaiting => currentState == State.Waiting;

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
                if (MoveTo(exitDoorPos))
                    currentState = State.ExitingToPlatform;
                break;

            case State.ExitingToPlatform:
                if (MoveTo(exitPlatformPos))
                    Destroy(gameObject);
                break;
        }
    }

    public void StartBoarding(TrainDoor door)
    {
        if (currentState != State.Waiting) return;
        if (door == null) return;

        targetDoor = door;
        currentState = State.MovingToDoor;
    }

    public void CancelBoarding()
    {
        if (currentState != State.MovingToDoor) return;

        targetDoor = null;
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

        Vector3 doorPosition = targetDoor.enterPoint != null
            ? targetDoor.enterPoint.position
            : targetDoor.transform.position;

        if (!MoveTo(doorPosition)) return;

        if (!targetDoor.CanBoard)
        {
            CancelBoarding();
            return;
        }

        TrainCarriage carriage = targetDoor.parentCarriage;
        Transform slot = carriage.ClaimFreeSlot(this);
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

        if (!MoveTo(mySlot.position)) return;

        transform.SetParent(mySlot);
        transform.localPosition = Vector3.zero;
        currentState = State.InsideTrain;
    }

    private bool MoveTo(Vector3 targetPosition)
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
}
