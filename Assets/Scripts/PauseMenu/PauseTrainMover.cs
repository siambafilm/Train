using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PauseMenu
{
    public class PauseTrainMover : MonoBehaviour
    {
        [Header("Rails")]
        [SerializeField] private GameObject railsPrefab;
        [SerializeField] private bool stretchRailsToDistance = true;

        [Header("Train")]
        [SerializeField] private GameObject trainPrefab;

        [Header("Path (World Space)")]
        [SerializeField] private Transform startPoint;
        [SerializeField] private Transform stopPoint;

        [Header("SubMenu Pivot Rotation")]
        [Tooltip("Угол поворота конструкции (Поезд + Рельсы) вокруг stopPoint при переходе в подменю.")]
        [SerializeField] private float rotationAngle = 90f;
        [SerializeField] private Vector3 rotationAxis = Vector3.up;
        [SerializeField] private float subMenuRotateDuration = 0.55f;
        [SerializeField] private AnimationCurve subMenuRotateCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Movement")]
        [SerializeField] private float baseSpeed = 25f;
        [Tooltip("Скорость как множитель от baseSpeed вдоль дистанции (0 — старт, 1 — стоп).")]
        [SerializeField] private AnimationCurve brakeCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        [Tooltip("Доп. локальный угол наклона/поворота вагона.")]
        [SerializeField] private Vector3 tiltEuler = Vector3.zero;
        [SerializeField] private float safetyTimeout = 15f;

        [Header("Fall Down Exit (legacy)")]
        [SerializeField] private float fallDuration = 0.7f;
        [SerializeField] private float fallDistance = 30f;
        [SerializeField] private float fallTilt = 25f;
        [SerializeField] private AnimationCurve fallCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Drive Away Exit (train leaves forward)")]
        [Tooltip("Дистанция, которую поезд проезжает вперёд по направлению start→stop. " +
                 "Должно хватить, чтобы поезд гарантированно вышел из кадра.")]
        [SerializeField] private float driveAwayDistance = 400f;
        [SerializeField] private float driveAwaySpeed = 90f;
        [Tooltip("Кривая прогресса (0 — старт, 1 — конец) для позиции поезда при уезде.")]
        [SerializeField] private AnimationCurve driveAwayCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField] private float driveAwayTimeout = 8f;
        [Tooltip("Спрятать рельсы сразу при старте уезда (если поезд успевает уехать за конец рельс и это заметно).")]
        [SerializeField] private bool hideRailsOnDriveAway = false;

        private GameObject _trainInstance;
        private GameObject _railsInstance;

        private struct TargetSnapshot
        {
            public Transform transform;
            public Vector3 position;
            public Quaternion rotation;
        }

        private readonly List<TargetSnapshot> _baseSnapshots = new List<TargetSnapshot>();
        private bool _hasBaseSnapshots;
        private float _currentPivotAngle;

        public float SubMenuRotateDuration => Mathf.Max(0.01f, subMenuRotateDuration);

        // ---------- Fall Down (legacy, не используется новым CloseSequence) ----------
        public IEnumerator FallDown()
        {
            var targets = new List<Transform>(2);
            if (_trainInstance != null) targets.Add(_trainInstance.transform);
            if (_railsInstance != null) targets.Add(_railsInstance.transform);
            if (targets.Count == 0) yield break;

            int n = targets.Count;
            var startPos = new Vector3[n];
            var startRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                startPos[i] = targets[i].position;
                startRot[i] = targets[i].rotation;
            }

            AnimationCurve curve = (fallCurve == null || fallCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : fallCurve;

            float dur = Mathf.Max(0.0001f, fallDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);

                for (int i = 0; i < n; i++)
                {
                    if (targets[i] == null) continue;
                    targets[i].position = startPos[i] + Vector3.down * (fallDistance * e);
                    targets[i].rotation = startRot[i] * Quaternion.Euler(fallTilt * e, 0f, 0f);
                }
                yield return null;
            }
        }

        // ---------- Drive Away (train leaves backward along start→stop) ----------
        public IEnumerator DriveAway()
        {
            if (_trainInstance == null) yield break;

            Vector3 dir;
            if (startPoint != null && stopPoint != null)
                dir = (startPoint.position - stopPoint.position).normalized;
            else
                dir = -_trainInstance.transform.forward;

            if (dir.sqrMagnitude < 0.0001f) dir = -_trainInstance.transform.forward;

            if (hideRailsOnDriveAway && _railsInstance != null)
                _railsInstance.SetActive(false);

            Vector3 startPos = _trainInstance.transform.position;
            float dist = Mathf.Max(1f, driveAwayDistance);
            Vector3 endPos = startPos + dir * dist;
            Quaternion baseRot = _trainInstance.transform.rotation;

            AnimationCurve curve = (driveAwayCurve == null || driveAwayCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : driveAwayCurve;

            float speed = Mathf.Max(0.01f, driveAwaySpeed);
            float elapsed = 0f;

            while (elapsed < driveAwayTimeout)
            {
                elapsed += Time.unscaledDeltaTime;
                float traveled = speed * elapsed;
                float p = Mathf.Clamp01(traveled / dist);
                float e = curve.Evaluate(p);

                _trainInstance.transform.position = Vector3.LerpUnclamped(startPos, endPos, e);
                _trainInstance.transform.rotation = baseRot;

                if (p >= 1f) yield break;
                yield return null;
            }
        }

        // ---------- SubMenu Pivot Rotation around stopPoint ----------
        public IEnumerator RotateToSubMenu()
        {
            EnsureBaseSnapshots();
            yield return RotateAroundStopPoint(fromAngle: _currentPivotAngle, toAngle: rotationAngle);
        }

        public IEnumerator RotateBackFromSubMenu()
        {
            EnsureBaseSnapshots();
            float startAngle = Mathf.Approximately(_currentPivotAngle, 0f) ? rotationAngle : _currentPivotAngle;
            yield return RotateAroundStopPoint(fromAngle: startAngle, toAngle: 0f);
        }

        private IEnumerator RotateAroundStopPoint(float fromAngle, float toAngle)
        {
            if (stopPoint == null)
            {
                Debug.LogWarning("[PauseTrainMover] Не назначен stopPoint для поворота поезда и рельс.");
                yield break;
            }

            if (_baseSnapshots.Count == 0) yield break;

            Vector3 pivotPos = stopPoint.position;
            Vector3 axis = rotationAxis.sqrMagnitude > 0.0001f ? rotationAxis.normalized : Vector3.up;

            AnimationCurve curve = (subMenuRotateCurve == null || subMenuRotateCurve.length == 0)
                ? AnimationCurve.EaseInOut(0f, 0f, 1f, 1f)
                : subMenuRotateCurve;

            float dur = Mathf.Max(0.0001f, subMenuRotateDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float e = curve.Evaluate(t);
                float angle = Mathf.LerpUnclamped(fromAngle, toAngle, e);

                ApplyAngleFromBase(pivotPos, axis, angle);
                yield return null;
            }

            ApplyAngleFromBase(pivotPos, axis, toAngle);

            if (Mathf.Approximately(toAngle, 0f))
                _hasBaseSnapshots = false;
        }

        private void EnsureBaseSnapshots()
        {
            if (_hasBaseSnapshots && _baseSnapshots.Count > 0) return;

            _baseSnapshots.Clear();

            if (_trainInstance != null)
            {
                _baseSnapshots.Add(new TargetSnapshot
                {
                    transform = _trainInstance.transform,
                    position = _trainInstance.transform.position,
                    rotation = _trainInstance.transform.rotation
                });
            }

            if (_railsInstance != null && _railsInstance.activeSelf)
            {
                _baseSnapshots.Add(new TargetSnapshot
                {
                    transform = _railsInstance.transform,
                    position = _railsInstance.transform.position,
                    rotation = _railsInstance.transform.rotation
                });
            }

            _hasBaseSnapshots = _baseSnapshots.Count > 0;
        }

        private void ApplyAngleFromBase(Vector3 pivotPos, Vector3 axis, float angle)
        {
            for (int i = 0; i < _baseSnapshots.Count; i++)
            {
                var snap = _baseSnapshots[i];
                if (snap.transform == null) continue;

                snap.transform.SetPositionAndRotation(snap.position, snap.rotation);
                if (!Mathf.Approximately(angle, 0f))
                    snap.transform.RotateAround(pivotPos, axis, angle);
            }
            _currentPivotAngle = angle;
        }

        public void ResetTrain()
        {
            _baseSnapshots.Clear();
            _hasBaseSnapshots = false;
            _currentPivotAngle = 0f;

            if (_trainInstance != null) Destroy(_trainInstance);
            if (_railsInstance != null) Destroy(_railsInstance);
            _trainInstance = null;
            _railsInstance = null;
        }

        public IEnumerator PlayTrainRide()
        {
            if (trainPrefab == null || startPoint == null || stopPoint == null)
            {
                Debug.LogError("[PauseTrainMover] Не назначены trainPrefab / startPoint / stopPoint.");
                yield break;
            }

            ResetTrain();
            SpawnRails();
            SpawnTrain();

            Vector3 a = startPoint.position;
            Vector3 b = stopPoint.position;
            float distance = Vector3.Distance(a, b);
            if (distance < 0.001f) yield break;

            Vector3 dir = (b - a).normalized;
            Quaternion baseRot = Quaternion.LookRotation(dir, Vector3.up);
            _trainInstance.transform.rotation = baseRot * Quaternion.Euler(tiltEuler);

            AnimationCurve curve = (brakeCurve == null || brakeCurve.length == 0)
                ? AnimationCurve.Linear(0f, 1f, 1f, 0f)
                : brakeCurve;

            float traveled = 0f;
            float elapsed = 0f;

            while (traveled < distance && elapsed < safetyTimeout)
            {
                elapsed += Time.unscaledDeltaTime;

                float progress = traveled / distance;
                float speedMul = Mathf.Max(0f, curve.Evaluate(progress));
                traveled += baseSpeed * speedMul * Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(traveled / distance);
                _trainInstance.transform.position = Vector3.LerpUnclamped(a, b, p);
                _trainInstance.transform.rotation = baseRot * Quaternion.Euler(tiltEuler);

                yield return null;
            }

            _trainInstance.transform.position = b;
            _trainInstance.transform.rotation = baseRot * Quaternion.Euler(tiltEuler);
            _currentPivotAngle = 0f;
            _hasBaseSnapshots = false;
        }

        private void SpawnRails()
        {
            if (railsPrefab == null) return;

            Vector3 a = startPoint.position;
            Vector3 b = stopPoint.position;
            Vector3 delta = b - a;
            float len = delta.magnitude;
            if (len < 0.001f) return;

            Vector3 mid = a + delta * 0.5f;
            Quaternion rot = Quaternion.LookRotation(delta.normalized, Vector3.up);

            _railsInstance = Instantiate(railsPrefab, mid, rot);

            if (stretchRailsToDistance)
            {
                var s = _railsInstance.transform.localScale;
                s.z = len;
                _railsInstance.transform.localScale = s;
            }
        }

        private void SpawnTrain()
        {
            _trainInstance = Instantiate(trainPrefab, startPoint.position, Quaternion.identity);
        }
    }
}