using UnityEngine;

namespace CompanionEmotionsMod
{
    public class EmotionVfxController : MonoBehaviour
    {
        private GameObject _heartsInstance;
        private ParticleSystem _heartsPs;
        private Vector3 _baseLocalScale = Vector3.one;

        private float _prevArousal;
        private float _lastBurstArousal;
        private bool _isDecaying;
        private bool _wasInPeak;

        // Множители цвета поверх штатного Color over Lifetime префаба:
        // Color.white оставляет родной цвет префаба без изменений
        private static readonly Color AmbientTint = Color.white;
        private static readonly Color SurgeTint = new Color(1.00f, 0.72f, 0.78f, 1.00f); // Чуть более насыщенный тёплый оттенок
        private static readonly Color PeakTint = new Color(0.85f, 0.15f, 0.25f, 1.00f); // Глубокий пунцовый множитель поверх префаба

        public bool IsInitialized => _heartsPs != null;

        private string _lastLoggedState = "";
        private bool _loggedBlocked;
        private bool _initFailed;

        public void Initialize(Transform headBone)
        {
            if (IsInitialized || _initFailed) return;
            if (EmotionVfxAssets.HeartsPrefab == null || headBone == null)
            {
                if (EmotionVfxAssets.HeartsPrefab == null) _initFailed = true;
                Plugin.Log?.LogWarning($"[EmotionVfx] Initialize skipped: prefab={EmotionVfxAssets.HeartsPrefab != null}, headBone={headBone != null}");
                return;
            }

            _heartsInstance = Instantiate(EmotionVfxAssets.HeartsPrefab, headBone);
            _heartsInstance.name = "CompanionEmotionHearts_VFX";
            _heartsInstance.transform.localPosition = new Vector3(0f, 0.20f, 0f);
            _heartsInstance.transform.localRotation = Quaternion.identity;
            _baseLocalScale = _heartsInstance.transform.localScale;

            SetLayerRecursively(_heartsInstance, 0);

            _heartsPs = _heartsInstance.GetComponentInChildren<ParticleSystem>(true);
            if (_heartsPs != null)
            {
                var main = _heartsPs.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.playOnAwake = false;

                var emission = _heartsPs.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;

                _heartsPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                Plugin.Log?.LogInfo($"[EmotionVfx] Initialized on {headBone.root.name} (bone: {headBone.name})");
            }
            else
            {
                Plugin.Log?.LogError("[EmotionVfx] ParticleSystem not found in HeartsPrefab!");
            }
        }


        private static Color ParseHexColor(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var parsed))
                return parsed;
            return fallback;
        }

        private void LogStateTransition(string newState, float arousal, float velocity, float impulse)
        {
            if (_lastLoggedState == newState) return;
            _lastLoggedState = newState;
            string ownerName = _heartsInstance != null ? _heartsInstance.transform.root.name : "Unknown";
            Plugin.Log?.LogInfo($"[EmotionVfx] [{ownerName}] State -> {newState} (Arousal={arousal:F1}, Vel={velocity:F2}/s, Impulse={impulse:F2})");
        }

        public void UpdateVfx(float currentArousal, float impulseDelta, bool allowDisplay)
        {
            if (!IsInitialized) return;

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float velocity = (currentArousal - _prevArousal) / dt;
            _prevArousal = currentArousal;

            if (!allowDisplay)
            {
                LogStateTransition("Blocked", currentArousal, velocity, impulseDelta);
                if (_heartsPs.isPlaying)
                    _heartsPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                _heartsInstance.transform.localScale = _baseLocalScale;
                return;
            }

            float ambientMin = Plugin.HeartVfxMinArousal != null ? Plugin.HeartVfxMinArousal.Value : 25f;
            float peakThreshold = Plugin.HeartVfxPeakArousal != null ? Plugin.HeartVfxPeakArousal.Value : 92f;
            float ambientMinRate = Plugin.HeartVfxAmbientMinRate != null ? Plugin.HeartVfxAmbientMinRate.Value : 0.25f;
            float ambientMaxRate = Plugin.HeartVfxAmbientMaxRate != null ? Plugin.HeartVfxAmbientMaxRate.Value : 1.8f;
            float peakRate = Plugin.HeartVfxPeakRate != null ? Plugin.HeartVfxPeakRate.Value : 9.5f;
            float decayVelThresh = Plugin.HeartVfxDecayVelocityThreshold != null ? Plugin.HeartVfxDecayVelocityThreshold.Value : 1.2f;
            float surgeVelThresh = Plugin.HeartVfxSurgeVelocityThreshold != null ? Plugin.HeartVfxSurgeVelocityThreshold.Value : 2.2f;

            Color surgeTint = Plugin.HeartVfxSurgeTint != null ? Plugin.HeartVfxSurgeTint.Value : SurgeTint;
            Color peakTint = Plugin.HeartVfxPeakTint != null ? Plugin.HeartVfxPeakTint.Value : PeakTint;

            var main = _heartsPs.main;
            var emission = _heartsPs.emission;

            // 1. ПРИОРИТЕТ 1: Разрядка / Пик (Peak)
            if (currentArousal >= peakThreshold)
            {
                LogStateTransition("Peak", currentArousal, velocity, impulseDelta);
                _isDecaying = false;
                if (!_heartsPs.isPlaying) _heartsPs.Play();

                main.startColor = peakTint;
                emission.rateOverTime = peakRate;

                float pulse = 1f + 0.22f * Mathf.Sin(Time.time * 14f);
                _heartsInstance.transform.localScale = _baseLocalScale * pulse;

                if (!_wasInPeak)
                {
                    EmitCustom(5, peakTint, 0.062f);
                    _wasInPeak = true;
                }
                _lastBurstArousal = currentArousal;
                return;
            }

            _wasInPeak = false;
            _heartsInstance.transform.localScale = _baseLocalScale;

            // 2. ПРИОРИТЕТ 2: Быстрый спад (Decay) — полная блокировка даже фоновых сердечек
            if (_isDecaying)
            {
                if (velocity > -decayVelThresh * 0.2f)
                    _isDecaying = false;
            }
            else if (velocity < -decayVelThresh && impulseDelta <= 0f)
            {
                _isDecaying = true;
            }

            if (_isDecaying)
            {
                LogStateTransition("Decay", currentArousal, velocity, impulseDelta);
                emission.rateOverTime = 0f;
                _lastBurstArousal = currentArousal;
                return;
            }

            // 3. ПРИОРИТЕТ 3: Всплеск (Surge) — промежуточная интенсивность (2..4 сердечка)
            bool hasSurge = impulseDelta > 0f || velocity > surgeVelThresh || (currentArousal - _lastBurstArousal >= 4.5f);
            if (hasSurge)
            {
                LogStateTransition("Surge", currentArousal, velocity, impulseDelta);
                if (!_heartsPs.isPlaying) _heartsPs.Play();

                float surgeStrength = Mathf.Max(impulseDelta, Mathf.Max(velocity * 0.6f, currentArousal - _lastBurstArousal));
                int surgeCount = Mathf.Clamp(Mathf.RoundToInt(surgeStrength / 3.0f), 2, 4);
                EmitCustom(surgeCount, surgeTint, 0.055f);
                _lastBurstArousal = currentArousal;
            }

            // 4. ПРИОРИТЕТ 4: Фоновый повышенный Arousal (Ambient) — скупые 1–2 сердечка
            if (currentArousal >= ambientMin)
            {
                if (!hasSurge)
                    LogStateTransition("Ambient", currentArousal, velocity, impulseDelta);

                if (!_heartsPs.isPlaying) _heartsPs.Play();

                main.startColor = AmbientTint;
                float t = Mathf.InverseLerp(ambientMin, peakThreshold, currentArousal);
                emission.rateOverTime = Mathf.Lerp(ambientMinRate, ambientMaxRate, t * t);
            }
            else
            {
                if (!hasSurge)
                    LogStateTransition("Idle", currentArousal, velocity, impulseDelta);

                emission.rateOverTime = 0f;
            }
        }


        private void EmitCustom(int count, Color tintColor, float startSize)
        {
            var emitParams = new ParticleSystem.EmitParams
            {
                startColor = tintColor,
                startSize = startSize,
                applyShapeToPosition = true
            };
            _heartsPs.Emit(emitParams, count);
        }

        private static void SetLayerRecursively(GameObject obj, int newLayer)
        {
            if (obj == null) return;
            obj.layer = newLayer;
            foreach (Transform child in obj.transform)
            {
                if (child != null)
                    SetLayerRecursively(child.gameObject, newLayer);
            }
        }
    }

    public static class EmotionVfxAssets
    {
        public static GameObject HeartsPrefab { get; private set; }
        private static bool _loadAttempted;

        public static void LoadAll(string pluginFolder)
        {
            if (_loadAttempted) return;
            _loadAttempted = true;

            try
            {
                string vfxDir = System.IO.Path.Combine(pluginFolder, "vfx");
                if (!System.IO.Directory.Exists(vfxDir))
                {
                    Plugin.Log?.LogWarning($"[EmotionVfxAssets] VFX directory not found at: {vfxDir}");
                    return;
                }

                string bundlePath = null;
                foreach (var file in System.IO.Directory.GetFiles(vfxDir))
                {
                    if (!file.EndsWith(".manifest", System.StringComparison.OrdinalIgnoreCase) &&
                        !file.EndsWith(".meta", System.StringComparison.OrdinalIgnoreCase))
                    {
                        bundlePath = file;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(bundlePath))
                {
                    Plugin.Log?.LogWarning($"[EmotionVfxAssets] No AssetBundle file found in: {vfxDir}");
                    return;
                }

                var bundle = AssetBundle.LoadFromFile(bundlePath);
                if (bundle != null)
                {
                    HeartsPrefab = bundle.LoadAsset<GameObject>("HeartsPart");
                    if (HeartsPrefab == null)
                    {
                        var allPrefabs = bundle.LoadAllAssets<GameObject>();
                        if (allPrefabs != null && allPrefabs.Length > 0)
                        {
                            HeartsPrefab = allPrefabs[0];
                        }
                    }

                    if (HeartsPrefab != null)
                        Plugin.Log?.LogInfo($"[EmotionVfxAssets] Successfully loaded prefab '{HeartsPrefab.name}' from: {bundlePath}");
                    else
                        Plugin.Log?.LogError($"[EmotionVfxAssets] Bundle loaded, but no GameObject found inside: {string.Join(", ", bundle.GetAllAssetNames())}");

                    bundle.Unload(false);
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Log?.LogError($"[EmotionVfxAssets] Failed to load bundle: {ex.Message}");
            }
        }
    }


}