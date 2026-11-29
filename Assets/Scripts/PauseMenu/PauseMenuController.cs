using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PauseMenu
{
    public class PauseMenuController : MonoBehaviour
    {
        public static PauseMenuController Instance { get; private set; }

        [Header("Refs")]
        [SerializeField] private GameObject pauseMenuRoot;
        [SerializeField] private PauseTrainMover trainMover;
        [SerializeField] private PauseMenuUIBuilder uiBuilder;
        [SerializeField] private Camera menuCamera;

        [Header("Resume Countdown Hook")]
        [Tooltip("Вызывается перед снятием паузы (например, для запуска 3-секундного отсчета в игре).")]
        public UnityEngine.Events.UnityEvent onBeforeResume;

        [Header("Gameplay camera (через CameraManager / тег MainCamera)")]
        [SerializeField] private bool disableGameplayCameraWhilePaused = true;

        [Header("Input")]
        [SerializeField] private KeyCode toggleKey = KeyCode.Escape;

        [Header("Exit")]
        [Tooltip("Страховка для FallDownAll. Уезд поезда ограничен своим driveAwayTimeout в PauseTrainMover.")]
        [SerializeField] private float exitSafetyTimeout = 3f;

        [Header("Snapshot Background")]
        [SerializeField] private bool useSnapshotBackground = true;
        [SerializeField] private float snapshotQuadDistance = 1f;
        [SerializeField] private Color snapshotTint = new Color(0.28f, 0.30f, 0.38f, 1f);

        [Header("HUD")]
        [SerializeField] private bool hideHudDuringPause = true;

        [Header("Cursor")]
        [SerializeField] private bool manageCursorDuringPause = true;

        public GameObject PauseMenuRoot => pauseMenuRoot;
        public Camera MenuCamera => menuCamera;
        public bool DisableGameplayCameraWhilePaused => disableGameplayCameraWhilePaused;

        public bool IsPaused { get; private set; }
        public bool IsBusy => _isOpening || _isClosing || _isTransitioning;

        private Coroutine _openRoutine;
        private Coroutine _closeRoutine;
        private Coroutine _subMenuRoutine;
        private bool _isOpening;
        private bool _isClosing;
        private bool _isTransitioning;

        private RenderTexture _snapshotRT;
        private GameObject _snapshotQuad;
        private Material _snapshotMaterial;

        private GameObject _pausedGameplayCameraObject;
        private bool _cameraWasDisabledByPause;

        private bool _hudStateSaved;
        private bool _savedDotVisible;
        private bool _savedMenuVisible;
        private bool _savedHotkeyActive;

        private CursorLockMode _savedCursorLockMode;
        private bool _savedCursorVisible;

        private bool MenuCameraIsSeparate =>
            menuCamera != null && pauseMenuRoot != null && !menuCamera.transform.IsChildOf(pauseMenuRoot.transform);

        private void Awake()
        {
            if (Instance == null) Instance = this;
            else Debug.LogWarning("[PauseMenuController] На сцене несколько PauseMenuController — оставь один!");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;

            if (_snapshotRT != null) { _snapshotRT.Release(); Destroy(_snapshotRT); _snapshotRT = null; }
            if (_snapshotMaterial != null) { Destroy(_snapshotMaterial); _snapshotMaterial = null; }
            if (_snapshotQuad != null) { Destroy(_snapshotQuad); _snapshotQuad = null; }
        }

        private void Update()
        {
            bool backPressed = Input.GetKeyDown(toggleKey) || Input.GetKeyDown(KeyCode.Escape);
            if (!backPressed) return;

            if (!IsPaused)
            {
                OpenMenu();
                return;
            }

            if (IsBusy) return;

            if (uiBuilder != null && uiBuilder.IsConfirmDialogOpen)
            {
                uiBuilder.CloseConfirmDialog();
                return;
            }

            if (uiBuilder != null && uiBuilder.IsSubMenuOpen)
            {
                NavigateBackFromSubMenu();
                return;
            }

            CloseMenu();
        }

        public void Toggle()
        {
            if (IsPaused) CloseMenu();
            else OpenMenu();
        }

        public void ResumeGame()
        {
            if (!IsPaused || IsBusy) return;

            // Сразу включаем GameObject камеры в момент нажатия выхода из паузы,
            // до запуска анимаций закрытия и до вызова onBeforeResume.
            EnableGameplayCameraOnExit();
            onBeforeResume?.Invoke();
            CloseMenu();
        }

        public void OpenSettingsSubMenu()
        {
            if (!IsPaused || IsBusy) return;
            if (uiBuilder != null && uiBuilder.IsSubMenuOpen) return;

            if (_subMenuRoutine != null) StopCoroutine(_subMenuRoutine);
            _subMenuRoutine = StartCoroutine(OpenSettingsSubMenuRoutine());
        }

        public void NavigateBackFromSubMenu()
        {
            if (!IsPaused || IsBusy) return;
            if (uiBuilder == null || !uiBuilder.IsSubMenuOpen) return;

            if (_subMenuRoutine != null) StopCoroutine(_subMenuRoutine);
            _subMenuRoutine = StartCoroutine(CloseSettingsSubMenuRoutine());
        }

        private IEnumerator OpenSettingsSubMenuRoutine()
        {
            _isTransitioning = true;
            if (uiBuilder != null) uiBuilder.SetInteractable(false);

            bool slideDone = uiBuilder == null;
            bool rotDone = trainMover == null;

            if (uiBuilder != null)
                StartCoroutine(RunAndFlag(uiBuilder.SlideToSubMenu(), () => slideDone = true));

            if (trainMover != null)
                StartCoroutine(RunAndFlag(trainMover.RotateToSubMenu(), () => rotDone = true));

            float maxWait = Mathf.Max(
                uiBuilder != null ? uiBuilder.SubMenuSlideDuration : 0f,
                trainMover != null ? trainMover.SubMenuRotateDuration : 0f) + 1.5f;
            float elapsed = 0f;

            while ((!slideDone || !rotDone) && elapsed < maxWait)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            if (uiBuilder != null) uiBuilder.SetInteractable(true);
            _isTransitioning = false;
            _subMenuRoutine = null;
        }

        private IEnumerator CloseSettingsSubMenuRoutine()
        {
            _isTransitioning = true;
            if (uiBuilder != null) uiBuilder.SetInteractable(false);

            bool slideDone = uiBuilder == null;
            bool rotDone = trainMover == null;

            if (uiBuilder != null)
                StartCoroutine(RunAndFlag(uiBuilder.SlideBackFromSubMenu(), () => slideDone = true));

            if (trainMover != null)
                StartCoroutine(RunAndFlag(trainMover.RotateBackFromSubMenu(), () => rotDone = true));

            float maxWait = Mathf.Max(
                uiBuilder != null ? uiBuilder.SubMenuSlideDuration : 0f,
                trainMover != null ? trainMover.SubMenuRotateDuration : 0f) + 1.5f;
            float elapsed = 0f;

            while ((!slideDone || !rotDone) && elapsed < maxWait)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            if (uiBuilder != null) uiBuilder.SetInteractable(true);
            _isTransitioning = false;
            _subMenuRoutine = null;
        }

        public void OpenMenu()
        {
            if (IsPaused || _isClosing || _isOpening) return;

            var nav = MetroNavigator.Instance;
            if (nav != null && nav.IsFullMapOpen) return;

            IsPaused = true;
            _isOpening = true;

            if (manageCursorDuringPause) ApplyPauseCursor();
            HideHudForPause();

            Camera sourceCam = ResolveGameplayCameraForSnapshot();

            // 1. Сначала создаём snapshot-фон пока камера ещё активна
            if (useSnapshotBackground)
                CaptureSnapshot(sourceCam);

            // 2. Строго после создания snapshot отключаем GameObject игровой камеры целиком
            DisableGameplayCameraAfterSnapshot(sourceCam);

            Time.timeScale = 0f;

            if (MenuCameraIsSeparate) menuCamera.gameObject.SetActive(true);

            pauseMenuRoot.SetActive(true);
            if (uiBuilder != null)
                uiBuilder.ShowBackdrop(instant: false);

            if (_openRoutine != null) StopCoroutine(_openRoutine);
            _openRoutine = StartCoroutine(OpenSequence());
        }

        public void CloseMenu()
        {
            if (!IsPaused || _isClosing) return;

            // Включаем GameObject камеры сразу при нажатии выхода из паузы
            EnableGameplayCameraOnExit();

            IsPaused = false;
            _isOpening = false;
            _isTransitioning = false;
            _isClosing = true;

            if (_openRoutine != null) { StopCoroutine(_openRoutine); _openRoutine = null; }
            if (_subMenuRoutine != null) { StopCoroutine(_subMenuRoutine); _subMenuRoutine = null; }
            StopAllCoroutines();

            if (uiBuilder != null) uiBuilder.CancelRunningAnimations();

            _closeRoutine = StartCoroutine(CloseSequence());
        }

        private void DisableGameplayCameraAfterSnapshot(Camera sourceCam)
        {
            _cameraWasDisabledByPause = false;
            _pausedGameplayCameraObject = null;

            if (!disableGameplayCameraWhilePaused) return;

            if (CameraManager.Instance != null)
            {
                CameraManager.Instance.SetCamerasPaused(true);
                _cameraWasDisabledByPause = true;
                return;
            }

            GameObject camObj = sourceCam != null ? sourceCam.gameObject : FindMainCameraObjectByTag();
            if (!IsValidGameplayCamera(camObj)) return;

            _pausedGameplayCameraObject = camObj;
            _pausedGameplayCameraObject.SetActive(false);
            _cameraWasDisabledByPause = true;
        }

        private void EnableGameplayCameraOnExit()
        {
            if (!_cameraWasDisabledByPause) return;
            _cameraWasDisabledByPause = false;

            if (CameraManager.Instance != null)
            {
                CameraManager.Instance.SetCamerasPaused(false, ignorePauseFlagOnResume: true);
                _pausedGameplayCameraObject = null;
                return;
            }

            if (_pausedGameplayCameraObject != null)
            {
                _pausedGameplayCameraObject.SetActive(true);
                _pausedGameplayCameraObject = null;
            }
        }

        private IEnumerator OpenSequence()
        {
            if (trainMover != null) yield return trainMover.PlayTrainRide();
            if (uiBuilder != null) yield return uiBuilder.RevealFan();
            _isOpening = false;
            _openRoutine = null;
        }

        private IEnumerator CloseSequence()
        {
            // 1. Заглушки пунктов меню падают вниз (как реализовано сейчас).
            bool uiDone = uiBuilder == null;
            if (uiBuilder != null)
            {
                uiBuilder.FadeOutBackdrop(fallDuration: 0.45f);
                StartCoroutine(RunAndFlag(uiBuilder.FallDownAll(), () => uiDone = true));
            }

            float waitElapsed = 0f;
            while (!uiDone && waitElapsed < exitSafetyTimeout)
            {
                waitElapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            // 2. Поезд уезжает вперёд вдоль start → stop (за stopPoint, пока не выйдет из кадра).
            if (trainMover != null)
                yield return trainMover.DriveAway();

            // 3. Всё скрываем одним махом.
            if (trainMover != null) trainMover.ResetTrain();
            if (uiBuilder != null) uiBuilder.HideAll();

            pauseMenuRoot.SetActive(false);
            if (MenuCameraIsSeparate) menuCamera.gameObject.SetActive(false);

            Time.timeScale = 1f;

            EnableGameplayCameraOnExit();

            RestoreHudAfterPause();

            if (manageCursorDuringPause) RestoreCursorAfterPause();

            _isClosing = false;
            _closeRoutine = null;
        }

        private IEnumerator RunAndFlag(IEnumerator routine, Action onDone)
        {
            yield return StartCoroutine(routine);
            onDone?.Invoke();
        }

        // ---------- HUD save / restore ----------

        private void HideHudForPause()
        {
            if (!hideHudDuringPause) return;
            if (TrainHUD.Instance == null) return;

            _savedDotVisible = TrainHUD.Instance.IsDotVisible;
            _savedMenuVisible = TrainHUD.Instance.IsMenuVisible;
            _savedHotkeyActive = TrainHUD.Instance.HotkeyEnabled;
            _hudStateSaved = true;

            TrainHUD.Instance.SetHotkeyActive(false);
            TrainHUD.Instance.HideAll();
        }

        private void RestoreHudAfterPause()
        {
            if (!_hudStateSaved) return;
            _hudStateSaved = false;

            if (TrainHUD.Instance == null) return;

            TrainHUD.Instance.SetDotVisible(_savedDotVisible);
            TrainHUD.Instance.SetMenuVisible(_savedMenuVisible);
            TrainHUD.Instance.SetHotkeyActive(_savedHotkeyActive);
        }

        // ---------- Cursor ----------

        private void ApplyPauseCursor()
        {
            _savedCursorLockMode = Cursor.lockState;
            _savedCursorVisible = Cursor.visible;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void RestoreCursorAfterPause()
        {
            Cursor.lockState = _savedCursorLockMode;
            Cursor.visible = _savedCursorVisible;
        }

        // ---------- Gameplay camera lookup ----------

        private bool IsValidGameplayCamera(GameObject obj)
        {
            if (obj == null) return false;
            if (menuCamera != null && obj == menuCamera.gameObject) return false;
            if (pauseMenuRoot != null && obj.transform.IsChildOf(pauseMenuRoot.transform)) return false;
            return true;
        }

        private Camera ResolveGameplayCameraForSnapshot()
        {
            if (CameraManager.Instance != null && CameraManager.Instance.ActiveCameraObject != null)
            {
                GameObject activeObj = CameraManager.Instance.ActiveCameraObject;
                if (IsValidGameplayCamera(activeObj))
                {
                    var managedCam = activeObj.GetComponent<Camera>();
                    if (managedCam != null)
                        return managedCam;
                }
            }

            GameObject taggedObj = FindMainCameraObjectByTag();
            if (taggedObj != null)
            {
                var taggedCam = taggedObj.GetComponent<Camera>();
                if (taggedCam != null)
                    return taggedCam;
            }

            if (Camera.main != null && IsValidGameplayCamera(Camera.main.gameObject))
                return Camera.main;

            return null;
        }

        private GameObject FindMainCameraObjectByTag()
        {
            try
            {
                GameObject obj = GameObject.FindGameObjectWithTag("MainCamera");
                if (IsValidGameplayCamera(obj))
                    return obj;
            }
            catch (UnityException)
            {
                // Тег MainCamera отсутствует
            }

            return null;
        }

        // ---------- Snapshot background (без fade) ----------

        private void CaptureSnapshot(Camera sourceCamera)
        {
            if (sourceCamera == null || menuCamera == null)
            {
                if (useSnapshotBackground)
                    Debug.LogWarning("[PauseMenuController] Игровая камера для snapshot не найдена — snapshot-фон пропущен.");
                return;
            }

            int w = Mathf.Max(1, Screen.width);
            int h = Mathf.Max(1, Screen.height);
            var format = (sourceCamera.allowHDR && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.DefaultHDR))
                ? RenderTextureFormat.DefaultHDR
                : RenderTextureFormat.ARGB32;

            if (_snapshotRT == null ||
                _snapshotRT.width != w ||
                _snapshotRT.height != h ||
                _snapshotRT.format != format)
            {
                if (_snapshotRT != null)
                {
                    _snapshotRT.Release();
                    Destroy(_snapshotRT);
                }
                _snapshotRT = new RenderTexture(w, h, 24, format) { name = "PauseSnapshotRT" };
                _snapshotRT.Create();
            }

            if (_snapshotMaterial != null)
                _snapshotMaterial.mainTexture = null;

            bool wasObjActive = sourceCamera.gameObject.activeSelf;
            bool wasCamEnabled = sourceCamera.enabled;
            if (!wasObjActive) sourceCamera.gameObject.SetActive(true);
            sourceCamera.enabled = true;

            var prevTarget = sourceCamera.targetTexture;
            sourceCamera.targetTexture = _snapshotRT;
            sourceCamera.Render();
            sourceCamera.targetTexture = prevTarget;

            sourceCamera.enabled = wasCamEnabled;
            if (!wasObjActive) sourceCamera.gameObject.SetActive(false);

            EnsureSnapshotQuad();
            UpdateSnapshotMaterial();
            PositionQuadInFrontOfCamera(_snapshotQuad, menuCamera, snapshotQuadDistance);
            _snapshotQuad.SetActive(true);
        }

        private void EnsureSnapshotQuad()
        {
            if (_snapshotQuad != null) return;

            _snapshotQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _snapshotQuad.name = "PauseSnapshotBackground";

            var col = _snapshotQuad.GetComponent<Collider>();
            if (col != null) Destroy(col);

            var shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            _snapshotMaterial = new Material(shader) { name = "PauseSnapshotMat" };
            _snapshotMaterial.renderQueue = 1000;

            var mr = _snapshotQuad.GetComponent<MeshRenderer>();
            mr.material = _snapshotMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            int layer = LayerMask.NameToLayer("PauseMenu");
            if (layer != -1) _snapshotQuad.layer = layer;
            else Debug.LogWarning("[PauseMenuController] Слой 'PauseMenu' не найден. Создай его в Project Settings → Tags and Layers.");

            _snapshotQuad.transform.SetParent(pauseMenuRoot.transform, false);
        }

        private void UpdateSnapshotMaterial()
        {
            if (_snapshotMaterial == null || _snapshotRT == null) return;
            _snapshotMaterial.mainTexture = _snapshotRT;
            if (_snapshotMaterial.HasProperty("_Color"))
                _snapshotMaterial.color = snapshotTint;
        }

        private void PositionQuadInFrontOfCamera(GameObject quad, Camera cam, float distance)
        {
            float dist = Mathf.Max(distance, cam.nearClipPlane + 0.01f);

            var t = quad.transform;
            t.SetPositionAndRotation(
                cam.transform.position + cam.transform.forward * dist,
                cam.transform.rotation);

            float height, width;
            if (cam.orthographic)
            {
                height = cam.orthographicSize * 2f;
                width = height * cam.aspect;
            }
            else
            {
                height = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                width = height * cam.aspect;
            }

            t.localScale = new Vector3(width * 1.05f, height * 1.05f, 1f);
        }
    }
}