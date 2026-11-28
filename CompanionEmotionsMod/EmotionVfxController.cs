using System.IO;
using UnityEngine;

namespace CompanionEmotionsMod
{
    public static class EmotionVfxAssets
    {
        public static GameObject HeartsPrefab { get; private set; }

        public static void LoadAll(string modFolder)
        {
            if (HeartsPrefab != null) return;

            string bundlePath = Path.Combine(Path.Combine(modFolder, "vfx"), "emotionHearts_vfx");
            if (!File.Exists(bundlePath))
            {
                Plugin.Log.LogWarning($"[{Plugin.PluginName}] VFX bundle not found at: {bundlePath}");
                return;
            }

            AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                Plugin.Log.LogError($"[{Plugin.PluginName}] Failed to load AssetBundle from: {bundlePath}");
                return;
            }

            GameObject[] prefabs = bundle.LoadAllAssets<GameObject>();
            if (prefabs != null && prefabs.Length > 0)
            {
                int firstIndex = 0;
                HeartsPrefab = prefabs[firstIndex];
                Plugin.Log.LogInfo($"[{Plugin.PluginName}] Loaded VFX prefab '{HeartsPrefab.name}'");
            }

            bundle.Unload(false);
        }
    }

    public class EmotionVfxController : MonoBehaviour
    {
        private GameObject _heartsInstance;
        private ParticleSystem _heartsPs;
        private float _lastArousal;

        public bool IsInitialized => _heartsPs != null;

        public void Initialize(Transform headBone)
        {
            if (IsInitialized) return;
            if (EmotionVfxAssets.HeartsPrefab == null || headBone == null) return;

            _heartsInstance = Instantiate(EmotionVfxAssets.HeartsPrefab, headBone);
            _heartsInstance.name = "CompanionEmotionHearts_VFX";
            _heartsInstance.transform.localPosition = new Vector3(0f, 0.20f, 0f);
            _heartsInstance.transform.localRotation = Quaternion.identity;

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
            }
        }

        public void UpdateVfx(float currentArousal, float impulseDelta, bool allowDisplay)
        {
            if (!IsInitialized) return;

            if (!allowDisplay)
            {
                if (_heartsPs.isPlaying)
                    _heartsPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                return;
            }

            float minThreshold = Plugin.HeartVfxMinArousal != null ? Plugin.HeartVfxMinArousal.Value : 25f;
            float maxRate = Plugin.HeartVfxMaxRate != null ? Plugin.HeartVfxMaxRate.Value : 4.5f;

            var emission = _heartsPs.emission;

            // 1. Фоновый поток сердечек при высоком уровне Arousal
            if (currentArousal >= minThreshold)
            {
                if (!_heartsPs.isPlaying)
                    _heartsPs.Play();

                float intensity = Mathf.InverseLerp(minThreshold, 100f, currentArousal);
                emission.rateOverTime = Mathf.Lerp(0.3f, maxRate, intensity);
            }
            else
            {
                emission.rateOverTime = 0f;
            }

            // 2. Всплеск при прямом стимуле (AddArousal) или каждые +3.0 роста Arousal
            if (impulseDelta > 0f)
            {
                if (!_heartsPs.isPlaying)
                    _heartsPs.Play();

                int count = Mathf.Clamp(Mathf.CeilToInt(impulseDelta / 2.5f), 1, 5);
                _heartsPs.Emit(count);
                _lastArousal = currentArousal;
            }
            else if (currentArousal - _lastArousal >= 3.0f)
            {
                if (!_heartsPs.isPlaying)
                    _heartsPs.Play();

                _heartsPs.Emit(1);
                _lastArousal = currentArousal;
            }
            else if (currentArousal < _lastArousal)
            {
                _lastArousal = currentArousal;
            }
        }

        private static void SetLayerRecursively(GameObject obj, int layer)
        {
            obj.layer = layer;
            foreach (Transform child in obj.transform)
                SetLayerRecursively(child.gameObject, layer);
        }

        private void OnDestroy()
        {
            if (_heartsInstance != null)
                Destroy(_heartsInstance);
        }
    }
}
