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
    private bool _isPausedByMenu = false;

    public GameObject FirstPersonCameraObject => firstPersonCamera;
    public GameObject ThirdPersonCameraObject => thirdPersonCamera;

    public GameObject ActiveCameraObject =>
        isFirstPerson
            ? firstPersonCamera
            : (thirdPersonCamera != null ? thirdPersonCamera : firstPersonCamera);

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
        ApplyView(forceUnlockCursor: false);
    }

    void Update()
    {
        var nav = MetroNavigator.Instance;
        if (nav != null && nav.IsFullMapOpen) return;

        var pause = PauseMenuController.Instance;
        if (_isPausedByMenu || (pause != null && (pause.IsPaused || pause.IsBusy))) return;

        if (Input.GetKeyDown(toggleKey) && !lockedToFirstPerson)
        {
            isFirstPerson = !isFirstPerson;
            ApplyView(forceUnlockCursor: false);
            Debug.Log($"[CameraManager] Вид: {(isFirstPerson ? "1-е лицо" : "3-е лицо")}");
        }
    }

    public void ResolveFirstPersonCamera()
    {
        if (firstPersonCamera != null) return;

        GameObject taggedMain = FindValidMainCameraByTag();
        if (taggedMain != null)
        {
            firstPersonCamera = taggedMain;
            Debug.Log($"[CameraManager] firstPersonCamera найдена по тегу MainCamera: '{taggedMain.name}'.");
        }
        else if (Camera.main != null && IsValidGameplayCameraObject(Camera.main.gameObject))
        {
            firstPersonCamera = Camera.main.gameObject;
            Debug.Log($"[CameraManager] firstPersonCamera найдена через Camera.main: '{firstPersonCamera.name}'.");
        }
        else
        {
            Debug.LogWarning("[CameraManager] Не найден объект с тегом 'MainCamera' для firstPersonCamera!");
        }

        if (firstPersonCamera != null && firstPersonCamera == thirdPersonCamera)
        {
            Debug.LogWarning($"[CameraManager] firstPersonCamera и thirdPersonCamera ссылаются на один объект ('{firstPersonCamera.name}'). " +
                             "Камера будет выключаться при переключении на вид от третьего лица.");
        }
    }

    private GameObject FindValidMainCameraByTag()
    {
        try
        {
            GameObject taggedMain = GameObject.FindGameObjectWithTag("MainCamera");
            if (taggedMain != null && IsValidGameplayCameraObject(taggedMain))
                return taggedMain;
        }
        catch (UnityException)
        {
            // На случай если тег не зарегистрирован
        }

        return null;
    }

    private bool IsValidGameplayCameraObject(GameObject candidate)
    {
        if (candidate == null) return false;

        var pause = PauseMenuController.Instance;
        if (pause != null)
        {
            if (pause.MenuCamera != null && candidate == pause.MenuCamera.gameObject)
                return false;

            if (pause.PauseMenuRoot != null && candidate.transform.IsChildOf(pause.PauseMenuRoot.transform))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Вызывается из PauseMenuController: отключает/включает GameObject-ы игровых камер целиком.
    /// </summary>
    public void SetCamerasPaused(bool paused, bool ignorePauseFlagOnResume = false)
    {
        _isPausedByMenu = paused;

        if (paused)
        {
            if (firstPersonCamera != null) firstPersonCamera.SetActive(false);
            if (thirdPersonCamera != null && thirdPersonCamera != firstPersonCamera)
                thirdPersonCamera.SetActive(false);
        }
        else
        {
            ApplyView(forceUnlockCursor: false, ignorePauseFlag: ignorePauseFlagOnResume);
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
                ApplyView(forceUnlockCursor: false);
                Debug.Log($"[CameraManager] Маркер '{marker.name}' (FirstPersonOnly): 1-е лицо, переключение ЗАБЛОКИРОВАНО.");
                break;

            case MarkerCameraMode.Both:
                if (!lockedToFirstPerson) return;

                lockedToFirstPerson = false;
                isFirstPerson = viewBeforeLock;
                ApplyView(forceUnlockCursor: false);
                Debug.Log($"[CameraManager] Маркер '{marker.name}' (Both): блок снят, вид восстановлен на {(isFirstPerson ? "1-е" : "3-е")} лицо.");
                break;
        }
    }

    private void ApplyView(bool forceUnlockCursor = false, bool ignorePauseFlag = false)
    {
        if (firstPersonCamera == null)
            ResolveFirstPersonCamera();

        var nav = MetroNavigator.Instance;
        var pause = PauseMenuController.Instance;
        bool isMenuPaused = !ignorePauseFlag && (_isPausedByMenu || (pause != null && pause.IsPaused));

        if (isMenuPaused)
        {
            if (firstPersonCamera != null) firstPersonCamera.SetActive(false);
            if (thirdPersonCamera != null && thirdPersonCamera != firstPersonCamera)
                thirdPersonCamera.SetActive(false);
            return;
        }

        if (firstPersonCamera != null)
            firstPersonCamera.SetActive(isFirstPerson);

        if (thirdPersonCamera != null && thirdPersonCamera != firstPersonCamera)
            thirdPersonCamera.SetActive(!isFirstPerson);

        if (!forceUnlockCursor)
        {
            if (nav != null && nav.IsFullMapOpen) return;
            if (pause != null && pause.IsBusy) return;
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public bool IsFirstPerson => isFirstPerson;
    public bool IsLocked => lockedToFirstPerson;
}