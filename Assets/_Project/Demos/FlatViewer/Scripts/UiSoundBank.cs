using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Global zero-latency UI sound manager backed by uncompressed PCM WAV clips in Resources.
    /// Ensures iOS AVAudioSession playback is active (bypassing the hardware mute switch),
    /// guarantees an enabled AudioListener exists, and automatically hooks every Button.
    /// </summary>
    public class UiSoundBank : MonoBehaviour
    {
        public const string k_PrefVolume = "VisionOS.MasterVolume";
        public const string k_PrefSpatial = "VisionOS.SpatialAudio";
        public const string k_PrefSwapLR = "VisionOS.SwapAudioLR";

        public static bool SpatialAudio
        {
            get => PlayerPrefs.GetInt(k_PrefSpatial, 1) != 0;
            set
            {
                PlayerPrefs.SetInt(k_PrefSpatial, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        public static bool SwapAudioLR
        {
            get => PlayerPrefs.GetInt(k_PrefSwapLR, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(k_PrefSwapLR, value ? 1 : 0);
                PlayerPrefs.Save();
                StereoChannelSwapFilter.SwapEnabled = value;
            }
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern void AudioSession_EnsureActive();
#endif

        static UiSoundBank s_Instance;

        AudioSource m_Source;
        AudioClip m_HoverClip;
        AudioClip m_ClickClip;
        AudioClip m_SelectClip;
        AudioClip m_OpenClip;
        AudioClip m_CloseClip;
        float m_LastHoverTime = -1f;
        float m_LastClickTime = -1f;
        float m_NextSweepTime;

        public static UiSoundBank Instance => s_Instance;
        public static float MasterVolume
        {
            get => AudioListener.volume;
            set
            {
                float v = Mathf.Clamp01(value);
                AudioListener.volume = v;
                PlayerPrefs.SetFloat(k_PrefVolume, v);
                PlayerPrefs.Save();
            }
        }

        public static void Ensure()
        {
            if (s_Instance != null)
                return;
            var go = new GameObject("[VisionOS] UiSoundBank");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<UiSoundBank>();
        }

        public static void EnsureAudioSession()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try { AudioSession_EnsureActive(); }
            catch { /* Ignore on non-iOS or simulator builds without the symbol. */ }
#endif
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);

            EnsureAudioSession();
            EnsureAudioListener();

            AudioListener.pause = false;
            if (PlayerPrefs.HasKey(k_PrefVolume))
                AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat(k_PrefVolume, 1f));
            else
                AudioListener.volume = 1f;

            m_Source = gameObject.AddComponent<AudioSource>();
            m_Source.playOnAwake = false;
            m_Source.loop = false;
            m_Source.spatialBlend = 0f;
            m_Source.volume = 1f;
            m_Source.mute = false;
            m_Source.priority = 0;
            m_Source.ignoreListenerPause = true;
            m_Source.bypassEffects = true;
            m_Source.bypassListenerEffects = true;
            m_Source.bypassReverbZones = true;

            m_HoverClip = Resources.Load<AudioClip>("VisionOS/Audio/ui_hover");
            m_ClickClip = Resources.Load<AudioClip>("VisionOS/Audio/ui_press");
            m_SelectClip = Resources.Load<AudioClip>("VisionOS/Audio/ui_select");
            m_OpenClip = Resources.Load<AudioClip>("VisionOS/Audio/ui_open");
            m_CloseClip = Resources.Load<AudioClip>("VisionOS/Audio/ui_close");

            Debug.Log($"[UiSoundBank] Loaded hover={m_HoverClip != null} press={m_ClickClip != null} select={m_SelectClip != null} open={m_OpenClip != null} close={m_CloseClip != null}");

            SceneManager.sceneLoaded += OnSceneLoaded;
            HookAllButtons();
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused)
            {
                EnsureAudioSession();
                EnsureAudioListener();
            }
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (s_Instance == this)
                s_Instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureAudioListener();
            m_NextSweepTime = Time.unscaledTime + 0.1f;
        }

        void Update()
        {
            if (Time.unscaledTime >= m_NextSweepTime)
            {
                m_NextSweepTime = Time.unscaledTime + 2.0f;
                EnsureAudioListener();
                HookAllButtons();
            }
        }

        public static void EnsureAudioListener()
        {
            var head = CoreServices.Instance != null ? CoreServices.Instance.Head : null;
            var preferredHost = head != null ? head.gameObject : (Camera.main != null ? Camera.main.gameObject : null);
            AudioListener active = null;

            if (preferredHost != null)
            {
                active = preferredHost.GetComponent<AudioListener>();
                if (active == null)
                {
                    active = preferredHost.AddComponent<AudioListener>();
                    Debug.Log($"[UiSoundBank] Bound AudioListener to {preferredHost.name} for accurate 3D L/R orientation");
                }
                active.enabled = true;

                // Disable any duplicate/misplaced AudioListeners so only the head-forward listener runs.
                var all = FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var listener in all)
                {
                    if (listener != null && listener != active && listener.enabled)
                        listener.enabled = false;
                }

                var swap = preferredHost.GetComponent<StereoChannelSwapFilter>();
                if (swap == null)
                    swap = preferredHost.AddComponent<StereoChannelSwapFilter>();
                StereoChannelSwapFilter.SwapEnabled = SwapAudioLR;
            }
            else
            {
                var existing = FindFirstObjectByType<AudioListener>();
                if (existing != null)
                {
                    existing.enabled = true;
                    var swap = existing.GetComponent<StereoChannelSwapFilter>();
                    if (swap == null)
                        existing.gameObject.AddComponent<StereoChannelSwapFilter>();
                    StereoChannelSwapFilter.SwapEnabled = SwapAudioLR;
                }
            }
        }

        public void HookAllButtons()
        {
            var buttons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var btn in buttons)
            {
                if (btn == null || btn.GetComponent<GlobalUiSoundHook>() != null)
                    continue;
                btn.gameObject.AddComponent<GlobalUiSoundHook>();
            }
        }

        public static void PlayHover()
        {
            Ensure();
            if (s_Instance == null || s_Instance.m_Source == null || s_Instance.m_HoverClip == null)
                return;
            if (Time.unscaledTime - s_Instance.m_LastHoverTime < 0.08f)
                return;
            s_Instance.m_LastHoverTime = Time.unscaledTime;
            s_Instance.m_Source.PlayOneShot(s_Instance.m_HoverClip, 0.72f);
        }

        public static void PlayClick()
        {
            Ensure();
            if (s_Instance == null || s_Instance.m_Source == null)
                return;
            var clip = s_Instance.m_ClickClip != null ? s_Instance.m_ClickClip : s_Instance.m_SelectClip;
            if (clip == null)
                return;
            if (Time.unscaledTime - s_Instance.m_LastClickTime < 0.05f)
                return;
            s_Instance.m_LastClickTime = Time.unscaledTime;
            s_Instance.m_Source.PlayOneShot(clip, 1.0f);
        }

        public static void PlaySelect() { Ensure(); PlayOneShotSafe(s_Instance?.m_SelectClip, 0.90f); }
        public static void PlayOpen() { Ensure(); PlayOneShotSafe(s_Instance?.m_OpenClip, 0.85f); }
        public static void PlayClose() { Ensure(); PlayOneShotSafe(s_Instance?.m_CloseClip, 0.80f); }

        static void PlayOneShotSafe(AudioClip clip, float volume)
        {
            Ensure();
            if (s_Instance == null || s_Instance.m_Source == null || clip == null)
                return;
            s_Instance.m_Source.PlayOneShot(clip, volume);
        }

        sealed class GlobalUiSoundHook : MonoBehaviour, IPointerEnterHandler
        {
            Button m_Button;

            void Awake()
            {
                m_Button = GetComponent<Button>();
                if (m_Button != null)
                    m_Button.onClick.AddListener(OnButtonClicked);
            }

            void OnDestroy()
            {
                if (m_Button != null)
                    m_Button.onClick.RemoveListener(OnButtonClicked);
            }

            void OnButtonClicked() => PlayClick();
            public void OnPointerEnter(PointerEventData eventData) => PlayHover();
        }
    }

    /// <summary>
    /// Optional zero-allocation real-time L/R stereo channel swap filter attached alongside
    /// the head AudioListener so inverted earbuds/viewers can be corrected with one tap.
    /// </summary>
    public class StereoChannelSwapFilter : MonoBehaviour
    {
        public static volatile bool SwapEnabled;

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!SwapEnabled || channels != 2 || data == null)
                return;
            for (int i = 0; i + 1 < data.Length; i += 2)
            {
                float tmp = data[i];
                data[i] = data[i + 1];
                data[i + 1] = tmp;
            }
        }
    }

}
