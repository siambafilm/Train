using UnityEngine;

/// <summary>
/// Контроллер звука движения поезда — ДВА слоя + реакция на timeScale:
///   1) Idle  (Resources/TrainIdle)  — тихий гул на остановке
///   2) Move  (Resources/TrainSound) — основной гул/накат при движении
///
/// При Time.timeScale &lt; 1 звук «замедляется» (питч вниз пропорционально timeScale).
/// При Time.timeScale == 0 (пауза) звук плавно затихает до нуля и возвращается при снятии паузы.
/// Компонент и AudioSource'ы создаются автоматически из кода.
/// </summary>
[DisallowMultipleComponent]
public class TrainSoundController : MonoBehaviour
{
    [Header("Ресурсы звуков (папка Resources, без расширения)")]
    [Tooltip("Тихий гул на холостом ходу / при остановке.")]
    [SerializeField] private string idleResourceName = "TrainIdle";
    [Tooltip("Основной звук при движении.")]
    [SerializeField] private string moveResourceName = "TrainSound";

    [Header("Громкость — IDLE слой")]
    [Range(0f, 1f)] [SerializeField] private float idleVolumeAtStop = 0.5f;
    [Tooltip("Громкость idle-слоя на полном ходу (0 = полностью уходит).")]
    [Range(0f, 1f)] [SerializeField] private float idleVolumeWhileMoving = 0.15f;
    [SerializeField] private float idlePitch = 1f;

    [Header("Громкость — MOVE слой")]
    [Range(0f, 1f)] [SerializeField] private float moveVolumeMin = 0.4f;
    [Range(0f, 1f)] [SerializeField] private float moveVolumeMax = 0.85f;

    [Header("Пороги скорости (км/ч)")]
    [SerializeField] private float moveStartSpeedKmh = 2f;
    [SerializeField] private float moveFullSpeedKmh = 50f;

    [Header("Высота тона — MOVE слой")]
    [SerializeField] private float movePitchAtZero = 0.85f;
    [SerializeField] private float movePitchAtMax = 1.15f;

    [Header("Сглаживание (обычный режим)")]
    [SerializeField] private float volumeLerpSpeed = 5f;
    [SerializeField] private float pitchLerpSpeed = 5f;

    [Header("Замедление звука при low timeScale (slow-mo)")]
    [Tooltip("Минимальный множитель питча при timeScale → 0. 1 = звук не замедляется. " +
             "0.35 ≈ в 2.8 раза медленнее на минимуме.")]
    [Range(0.05f, 1f)]
    [SerializeField] private float slowMoMinPitchMul = 0.35f;

    [Header("Пауза")]
    [Tooltip("Скорость затухания звука при паузе (1/сек, unscaled). Больше = быстрее.")]
    [SerializeField] private float pauseFadeSpeed = 8f;

    [Header("3D-звук (0 = полностью 2D)")]
    [Range(0f, 1f)] [SerializeField] private float spatialBlend = 0.15f;
    [SerializeField] private float minDistance = 5f;
    [SerializeField] private float maxDistance = 120f;

    private AudioSource _idleSource;
    private AudioSource _moveSource;

    // Базовые целевые значения, вычисляемые в SetSpeed (БЕЗ модуляции timeScale)
    private float _baseIdleVol;
    private float _baseMoveVol;
    private float _baseMovePitch;

    // Текущие сглаженные значения (после модуляции timeScale)
    private float _idleCurVol;
    private float _moveCurVol;
    private float _idleCurPitch = 1f;
    private float _moveCurPitch = 1f;

    private float _nextRetryTime;

    private void Awake()
    {
        _idleSource = CreateSource("IdleSound");
        _moveSource = CreateSource("MoveSound");
        TryLoadClips();

        _moveCurPitch = movePitchAtZero;
        _idleCurPitch = idlePitch;
    }

    private AudioSource CreateSource(string childName)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);

        var src = go.AddComponent<AudioSource>();
        src.loop = true;
        src.playOnAwake = false;
        src.spatialBlend = spatialBlend;
        src.minDistance = minDistance;
        src.maxDistance = maxDistance;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.volume = 0f;
        src.pitch = 1f;
        return src;
    }

    private void TryLoadClips()
    {
        if (_idleSource != null && _idleSource.clip == null)
            _idleSource.clip = LoadClip(idleResourceName);
        if (_moveSource != null && _moveSource.clip == null)
            _moveSource.clip = LoadClip(moveResourceName);

        // Fallback: если одного из клипов нет — используем другой,
        // чтобы поезд всё равно был слышен.
        if (_idleSource.clip == null && _moveSource.clip != null)
            _idleSource.clip = _moveSource.clip;
        if (_moveSource.clip == null && _idleSource.clip != null)
            _moveSource.clip = _idleSource.clip;
    }

    private AudioClip LoadClip(string clipName)
    {
        if (string.IsNullOrWhiteSpace(clipName)) return null;

        var c = Resources.Load<AudioClip>(clipName);
        if (c == null) c = Resources.Load<AudioClip>("TrainSounds/" + clipName);
        if (c == null) c = Resources.Load<AudioClip>("Audio/" + clipName);
        if (c == null) c = Resources.Load<AudioClip>("Sounds/" + clipName);
        return c;
    }

    /// <summary>
    /// Установить скорость в км/ч. Вызывается каждый кадр из TrainMovement,
    /// OpposingTrainController или OppositeTrainDirector.
    /// </summary>
    public void SetSpeed(float speedKmh)
    {
        float absSpeed = Mathf.Abs(speedKmh);

        float moveT = Mathf.InverseLerp(moveStartSpeedKmh,
                                        Mathf.Max(moveStartSpeedKmh + 0.01f, moveFullSpeedKmh),
                                        absSpeed);

        _baseIdleVol = Mathf.Lerp(idleVolumeAtStop, idleVolumeWhileMoving, moveT);

        float moveVolumeAtT = Mathf.Lerp(moveVolumeMin, moveVolumeMax, moveT);
        _baseMoveVol = Mathf.Lerp(0f, moveVolumeAtT, moveT);

        _baseMovePitch = Mathf.Lerp(movePitchAtZero, movePitchAtMax, moveT);
    }

    private void Update()
    {
        if (_idleSource == null || _moveSource == null) return;

        // Периодически пытаемся дозагрузить клипы, если их ещё нет.
        // Используем unscaledTime — чтобы попытка работала и на паузе.
        if ((_idleSource.clip == null || _moveSource.clip == null) && Time.unscaledTime >= _nextRetryTime)
        {
            _nextRetryTime = Time.unscaledTime + 1f;
            TryLoadClips();
        }

        float ts = Time.timeScale;
        bool paused = ts < 0.0001f;
        float dt = Time.unscaledDeltaTime; // unscaled, чтобы фейд работал и при ts=0

        float idleVolTarget, moveVolTarget, idlePitchTarget, movePitchTarget;

        if (paused)
        {
            // ПАУЗА: затихаем до нуля. Питч не трогаем — вернётся прежним.
            idleVolTarget = 0f;
            moveVolTarget = 0f;
            idlePitchTarget = _idleCurPitch;
            movePitchTarget = _moveCurPitch;
        }
        else
        {
            // SLOW-MO: питч пропорционален timeScale (с клампом по минимуму)
            float slowMo;
            if (ts >= 1f)
            {
                slowMo = 1f;
            }
            else
            {
                slowMo = Mathf.Clamp(ts, slowMoMinPitchMul, 1f);
            }

            idleVolTarget = _baseIdleVol;
            moveVolTarget = _baseMoveVol;
            idlePitchTarget = idlePitch * slowMo;
            movePitchTarget = _baseMovePitch * slowMo;
        }

        float volSpeed = paused ? pauseFadeSpeed : volumeLerpSpeed;

        _idleCurVol = Mathf.Lerp(_idleCurVol, idleVolTarget, dt * volSpeed);
        _moveCurVol = Mathf.Lerp(_moveCurVol, moveVolTarget, dt * volSpeed);
        _idleCurPitch = Mathf.Lerp(_idleCurPitch, idlePitchTarget, dt * pitchLerpSpeed);
        _moveCurPitch = Mathf.Lerp(_moveCurPitch, movePitchTarget, dt * pitchLerpSpeed);

        if (_idleSource.clip != null)
        {
            _idleSource.volume = _idleCurVol;
            _idleSource.pitch = _idleCurPitch;
            if (!_idleSource.isPlaying && _idleCurVol > 0.001f)
                _idleSource.Play();
        }

        if (_moveSource.clip != null)
        {
            _moveSource.volume = _moveCurVol;
            _moveSource.pitch = _moveCurPitch;
            if (!_moveSource.isPlaying && _moveCurVol > 0.001f)
                _moveSource.Play();
        }
    }

    /// <summary>
    /// Автоматически вешает контроллер на объект (или находит уже существующий).
    /// </summary>
    public static TrainSoundController EnsureOn(GameObject go)
    {
        if (go == null) return null;

        var existing = go.GetComponent<TrainSoundController>();
        if (existing != null)
        {
            if (!existing.enabled) existing.enabled = true;
            return existing;
        }

        existing = go.GetComponentInChildren<TrainSoundController>();
        if (existing != null)
        {
            if (!existing.enabled) existing.enabled = true;
            return existing;
        }

        return go.AddComponent<TrainSoundController>();
    }
}