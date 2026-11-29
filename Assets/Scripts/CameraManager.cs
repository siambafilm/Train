using UnityEngine;
using PauseMenu;

public class CameraManager : MonoBehaviour
{
    public static CameraManager Instance { get; private set; }

    [Header("Камеры (GameObject-ы целиком, чтобы отключались и скрипты)")]
    [SerializeField] private GameObject firstPersonCamera;
    [SerializeField] private GameObject thirdPersonCamera;

    [Header("Управление")]
    [SerializeField] private KeyCode toggleKey = KeyCode.C;

    private bool isFirstPerson = true;
    private bool lockedToFirstPerson = false;
    private bool viewBeforeLock = true; // какой вид был ДО входа в FirstPersonOnly-зону

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        ResolveFirstPersonCamera();
    }

    void Start()
    {
        ApplyView();
    }

    void Update()
    {
        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen) return;

        var pause = PauseMenuController.Instance;
        if (pause != null && (pause.IsPaused || pause.IsBusy)) return;

        if (Input.GetKeyDown(toggleKey) && !lockedToFirstPerson)
        {
            isFirstPerson = !isFirstPerson;
            ApplyView();
            Debug.Log($"[CameraManager] Вид: {(isFirstPerson ? "1-е лицо" : "3-е лицо")}");
        }
    }

    private void ResolveFirstPersonCamera()
    {
        if (firstPersonCamera != null) return;

        Camera activeCam = Camera.main;

        if (activeCam == null)
        {
            Camera[] allCams = FindObjectsOfType<Camera>();
            foreach (var cam in allCams)
            {
                if (cam != null && cam.isActiveAndEnabled)
                {
                    activeCam = cam;
                    break;
                }
            }
        }

        if (activeCam != null)
        {
            firstPersonCamera = activeCam.gameObject;
            Debug.Log($"[CameraManager] firstPersonCamera не задана — использую активную камеру '{activeCam.name}'.");
        }
        else
        {
            Debug.LogWarning("[CameraManager] firstPersonCamera не задана, и в сцене не найдено ни одной активной камеры!");
        }

        if (firstPersonCamera != null && firstPersonCamera == thirdPersonCamera)
        {
            Debug.LogWarning($"[CameraManager] firstPersonCamera и thirdPersonCamera ссылаются на один объект ('{firstPersonCamera.name}'). " +
                             "Камера будет выключаться при переключении на вид от третьего лица.");
        }
    }

    public void OnMarkerPassed(TrainTrackMarker marker)
    {
        if (marker == null) return;

        switch (marker.cameraMode)
        {
            case MarkerCameraMode.FirstPersonOnly:
                if (lockedToFirstPerson) return;

                viewBeforeLock = isFirstPerson;
                isFirstPerson = true;
                lockedToFirstPerson = true;
                ApplyView();
                Debug.Log($"[CameraManager] Маркер '{marker.name}' (FirstPersonOnly): 1-е лицо, переключение ЗАБЛОКИРОВАНО.");
                break;

            case MarkerCameraMode.Both:
                if (!lockedToFirstPerson) return;

                lockedToFirstPerson = false;
                isFirstPerson = viewBeforeLock;
                ApplyView();
                Debug.Log($"[CameraManager] Маркер '{marker.name}' (Both): блок снят, вид восстановлен на {(isFirstPerson ? "1-е" : "3-е")} лицо.");
                break;
        }
    }

    private void ApplyView()
    {
        if (firstPersonCamera != null) firstPersonCamera.SetActive(isFirstPerson);
        if (thirdPersonCamera != null && thirdPersonCamera != firstPersonCamera)
            thirdPersonCamera.SetActive(!isFirstPerson);

        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen) return;

        var pause = PauseMenuController.Instance;
        if (pause != null && (pause.IsPaused || pause.IsBusy)) return;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public bool IsFirstPerson => isFirstPerson;
    public bool IsLocked => lockedToFirstPerson;
}