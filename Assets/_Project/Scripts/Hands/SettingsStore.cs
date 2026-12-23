using System;
using System.IO;
using UnityEngine;

namespace CardboardXR.Hands
{
    public enum ViewerLayoutPreset
    {
        GoogleCardboardV1 = 0,
        GoogleCardboardV2 = 1,
        WideFovViewer = 2,
        FlatUnwarped = 3
    }

    [Serializable]
    public sealed class SettingsData
    {
        public int cameraMode = (int)HandCameraMode.Wide1xWithLiDAR;
        public int targetRefreshHz = 60;
        public int streamWidth = 1280;
        public int streamHeight = 640;
        public int streamBitrateMbps = 6;
        public int handTrackHz = -1;
        public int viewerLayout = (int)ViewerLayoutPreset.GoogleCardboardV2;
        public float ipdMm = 63.0f;
        public float verticalOffsetMm = 0.0f;
        public float viewScale = 1.0f;
        public float distortionK1 = 0.34f;
        public float distortionK2 = 0.55f;
        public bool darkMode = true;
    }

    /// <summary>
    /// Shared JSON settings store persisted at Application.persistentDataPath/cardboardxr_settings.json.
    /// </summary>
    public static class SettingsStore
    {
        const string k_FileName = "cardboardxr_settings.json";
        static SettingsData s_Current;

        public static event Action<SettingsData> Changed;

        public static SettingsData Current
        {
            get
            {
                if (s_Current == null)
                    Load();
                return s_Current;
            }
        }

        static string ConfigPath => Path.Combine(Application.persistentDataPath, k_FileName);

        public static void Load()
        {
            s_Current = new SettingsData();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var parsed = JsonUtility.FromJson<SettingsData>(json);
                        if (parsed != null)
                            s_Current = parsed;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Settings] Failed to read {k_FileName}: {e.Message}");
            }
            Clamp(s_Current);
        }

        public static void Save()
        {
            Clamp(Current);
            try
            {
                File.WriteAllText(ConfigPath, JsonUtility.ToJson(s_Current, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Settings] Failed to write {k_FileName}: {e.Message}");
            }
            Changed?.Invoke(s_Current);
        }

        public static void ResetDefaults()
        {
            s_Current = new SettingsData();
            Save();
        }

        public static void Clamp(SettingsData d)
        {
            d.cameraMode = Mathf.Clamp(d.cameraMode, 0, 1);
            d.targetRefreshHz = d.targetRefreshHz >= 120 ? 120 : (d.targetRefreshHz >= 90 ? 90 : 60);
            d.streamWidth = Mathf.Clamp(d.streamWidth, 640, 3840) & ~1;
            d.streamHeight = Mathf.Clamp(d.streamHeight, 480, 2160) & ~1;
            d.streamBitrateMbps = Mathf.Clamp(d.streamBitrateMbps, 2, 50);
            d.viewerLayout = Mathf.Clamp(d.viewerLayout, 0, 3);
            d.ipdMm = Mathf.Clamp(d.ipdMm, 55.0f, 75.0f);
            d.verticalOffsetMm = Mathf.Clamp(d.verticalOffsetMm, -10.0f, 10.0f);
            d.viewScale = Mathf.Clamp(d.viewScale, 0.80f, 1.25f);
            d.distortionK1 = Mathf.Clamp(d.distortionK1, 0.0f, 0.80f);
            d.distortionK2 = Mathf.Clamp(d.distortionK2, 0.0f, 0.80f);
        }
    }
}
