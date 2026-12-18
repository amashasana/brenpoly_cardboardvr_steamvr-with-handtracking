using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Global zero-latency UI sound manager backed by real CC0 glass audio clips in Resources.
    /// Automatically hooks every active Button across Home, Settings, and every app.
    /// </summary>
    public class UiSoundBank : MonoBehaviour
    {
        public const string k_PrefVolume = "VisionOS.MasterVolume";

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

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);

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

            SceneManager.sceneLoaded += OnSceneLoaded;
            HookAllButtons();
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (s_Instance == this)
                s_Instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) => m_NextSweepTime = Time.unscaledTime + 0.1f;

        void Update()
        {
            if (Time.unscaledTime >= m_NextSweepTime)
            {
                m_NextSweepTime = Time.unscaledTime + 2.5f;
                HookAllButtons();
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
            if (Time.unscaledTime - s_Instance.m_LastClickTime < 0.04f)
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

        sealed class GlobalUiSoundHook : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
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
            public void OnPointerClick(PointerEventData eventData) => PlayClick();
        }
    }
}
