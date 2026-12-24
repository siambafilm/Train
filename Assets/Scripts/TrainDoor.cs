using UnityEngine;

public class TrainDoor : MonoBehaviour
{
    [Header("Вагон и точка входа")]
    public TrainCarriage parentCarriage;
    public Transform enterPoint;

    [Header("Сторона двери")]
    [Tooltip("Заполняется автоматически: левая сторона вагона (отрицательный X в локальных координатах вагона).")]
    public bool isLeftSide;

    [Header("Состояние двери")]
    public bool isOpen;

    public bool CanBoard =>
        isOpen &&
        parentCarriage != null &&
        parentCarriage.HasFreeSpace;

    /// <summary>Направление наружу от вагона (в сторону платформы) для этой двери.</summary>
    public Vector3 OutwardDirection
    {
        get
        {
            if (parentCarriage == null)
                return isLeftSide ? -transform.right : transform.right;

            Vector3 right = parentCarriage.transform.right;
            return (isLeftSide ? -right : right).normalized;
        }
    }

    private void Awake()
    {
        if (parentCarriage == null)
            parentCarriage = GetComponentInParent<TrainCarriage>();
    }

    public Vector3 GetEnterPosition()
    {
        if (enterPoint != null)
            return enterPoint.position;

        return transform.position + OutwardDirection * 1.5f;
    }

    public Vector3 GetDoorPosition()
    {
        return enterPoint != null ? enterPoint.position : transform.position;
    }

    public void SetOpen(bool open)
    {
        isOpen = open;
    }

    /// <summary>Привязывает дверь к вагону и создаёт точку входа, если её ещё нет.</summary>
    public void EnsureConfigured(TrainCarriage carriage, bool leftSide, Vector3 openingCenter)
    {
        if (carriage != null)
            parentCarriage = carriage;
        isLeftSide = leftSide;

        if (enterPoint == null)
            enterPoint = CreateEnterPoint(openingCenter).transform;
        else if (string.IsNullOrEmpty(enterPoint.name) || enterPoint.name == "AutoEnterPoint")
            enterPoint.position = openingCenter + OutwardDirection * 0.5f;
    }

    /// <summary>Создаёт отдельную точку входа, не привязанную к анимируемой створке.</summary>
    public GameObject CreateEnterPoint(Vector3 openingCenter)
    {
        Vector3 position = openingCenter + OutwardDirection * 0.5f;
        GameObject pointObject = new GameObject($"EnterPoint_{(isLeftSide ? "L" : "R")}");
        pointObject.transform.position = position;
        pointObject.transform.rotation = parentCarriage != null ? parentCarriage.transform.rotation : Quaternion.identity;

        // Точка входа должна двигаться вместе с вагоном, но не вместе со створкой двери.
        Transform parent = parentCarriage != null ? parentCarriage.transform : transform.parent;
        if (parent != null)
            pointObject.transform.SetParent(parent, true);

        return pointObject;
    }

    private void OnDrawGizmos()
    {
        if (enterPoint == null) return;

        Gizmos.color = isOpen ? Color.cyan : Color.yellow;
        Gizmos.DrawWireSphere(enterPoint.position, 0.35f);
    }
}
