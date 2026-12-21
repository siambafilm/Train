using UnityEngine;

[DisallowMultipleComponent]
public class TrainSoundController : MonoBehaviour
{
    [Header("Ресурсы звуков (папка Resources, без расширения)")]
    [SerializeField] private string idleResourceName = "TrainIdle";
    [SerializeField] private string moveResourceName = "TrainSound";

    [Header("Громкость — IDLE слой")]
    [Range(0f, 1f)] [SerializeField] private float idleVolumeAtStop = 0.5f;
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

    [Header("Замедление звука при low timeScale (slow-mo карты)")]
    [Tooltip("Минимальный множитель питча при timeScale → 0. 1 = звук не замедляется.")]
    [Range(0.05f, 1f)] [SerializeField] private float slowMoMinPitchMul = 0.35f;

    [Header("Пауза")]
    [Tooltip("Скорость затухания громкости при паузе (1/сек, unscaled).")]
    [SerializeField] private float pauseFadeSpeed = 8f;

    [Header("3D-звук (0 = полностью 2D)")]
    [Range(0f, 1f)] [SerializeField] private float spatialBlend = 0.15f;
    [SerializeField] private float minDistance = 5f;
    [SerializeField] private float maxDistance = 120f;

    private AudioSource _idleSource;
    private AudioSource _moveSource;

    private float _baseIdleVol;
    private float _baseMoveVol;
    private float _baseMovePitch;

    private float _idleCurVol;
    private float _moveCurVol;
    private float _idleCurPitch = 1f;
    private float _moveCurPitch = 1f;

    // === Защита от рестарта ===
    private bool _idleStarted;   // Play() вызывался? (второй раз — нельзя)
    private bool _moveStarted;
    private float _lastTimeScale = 1f; // для детекта перехода игра↔пауза

    private float _nextRetryTime;

    // Внешний множитель громкости SFX (0..1). Ставится из PauseMenuUIBuilder.
    private float _sfxVolumeMultiplier = 1f;

    // ==================== Public API ====================

    /// <summary>
    /// Внешний множитель громкости (0..1). Устанавливается из PauseMenuUIBuilder.
    /// Применяется к обоим слоям (idle + move) поверх расчётных значений.
    /// </summary>
    public float SfxVolumeMultiplier
    {
        get => _sfxVolumeMultiplier;
        set => _sfxVolumeMultiplier = Mathf.Clamp01(value);
    }

    /// <summary>
    /// AudioSource'ы, которыми управляет этот контроллер. Нужны внешним системам
    /// (например, настройкам звука), чтобы не крутить их volume напрямую —
    /// иначе Update() перезатрёт значение на следующем кадре.
    /// </summary>
    public AudioSource[] ManagedSources => new[] { _idleSource, _moveSource };

    // ==================== Lifecycle ====================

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

        // Fallback: если одного клипа нет — используем другой, чтобы поезд был слышен.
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
    /// Установить скорость в км/ч. Вызывается каждый кадр из TrainMovement /
    /// OpposingTrainController / OppositeTrainDirector.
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

        // Периодически пробуем дозагрузить клипы
        if ((_idleSource.clip == null || _moveSource.clip == null) && Time.unscaledTime >= _nextRetryTime)
        {
            _nextRetryTime = Time.unscaledTime + 1f;
            TryLoadClips();
        }

        float ts = Time.timeScale;
        bool paused    = ts < 0.0001f;
        bool wasPaused = _lastTimeScale < 0.0001f;
        float dt = Time.unscaledDeltaTime;

        // =====================================================================
        //  ПАУЗА: физически Pause() / UnPause() — позиция в клипе сохраняется.
        // =====================================================================
        if (paused && !wasPaused)
        {
            if (_idleStarted) _idleSource.Pause();
            if (_moveStarted) _moveSource.Pause();
        }
        else if (!paused && wasPaused)
        {
            if (_idleStarted) _idleSource.UnPause();
            if (_moveStarted) _moveSource.UnPause();
        }
        _lastTimeScale = ts;

        // =====================================================================
        //  ЦЕЛЕВЫЕ ЗНАЧЕНИЯ
        // =====================================================================
        float idleVolTarget, moveVolTarget, idlePitchTarget, movePitchTarget;
        float volSpeed;

        if (paused)
        {
            // На паузе — громкость в 0 (плавно), питч не трогаем
            idleVolTarget  = 0f;
            moveVolTarget  = 0f;
            idlePitchTarget = _idleCurPitch;
            movePitchTarget = _moveCurPitch;
            volSpeed = pauseFadeSpeed;
        }
        else
        {
            // Slow-mo: питч пропорционален timeScale (клампится по минимуму)
            float slowMo = ts >= 1f ? 1f : Mathf.Clamp(ts, slowMoMinPitchMul, 1f);

            idleVolTarget  = _baseIdleVol;
            moveVolTarget  = _baseMoveVol;
            idlePitchTarget = idlePitch * slowMo;
            movePitchTarget = _baseMovePitch * slowMo;
            volSpeed = volumeLerpSpeed;
        }

        // =====================================================================
        //  СГЛАЖИВАНИЕ
        // =====================================================================
        _idleCurVol   = Mathf.Lerp(_idleCurVol,   idleVolTarget,   dt * volSpeed);
        _moveCurVol   = Mathf.Lerp(_moveCurVol,   moveVolTarget,   dt * volSpeed);
        _idleCurPitch = Mathf.Lerp(_idleCurPitch, idlePitchTarget, dt * pitchLerpSpeed);
        _moveCurPitch = Mathf.Lerp(_moveCurPitch, movePitchTarget, dt * pitchLerpSpeed);

        // =====================================================================
        //  ПРИМЕНЕНИЕ (с внешним множителем SFX)
        // =====================================================================
        if (_idleSource.clip != null)
        {
            _idleSource.volume = _idleCurVol * _sfxVolumeMultiplier;
            _idleSource.pitch  = _idleCurPitch;
        }
        if (_moveSource.clip != null)
        {
            _moveSource.volume = _moveCurVol * _sfxVolumeMultiplier;
            _moveSource.pitch  = _moveCurPitch;
        }

        // =====================================================================
        //  СТАРТ — Play() ровно ОДИН раз. Никаких перезапусков.
        // =====================================================================
        if (!_idleStarted && _idleSource.clip != null && _idleCurVol > 0.001f)
        {
            _idleSource.Play();
            _idleStarted = true;
        }
        if (!_moveStarted && _moveSource.clip != null && _moveCurVol > 0.001f)
        {
            _moveSource.Play();
            _moveStarted = true;
        }
    }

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