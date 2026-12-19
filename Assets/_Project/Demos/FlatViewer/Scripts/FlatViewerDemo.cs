using System.Collections;
using System.Collections.Generic;
using CardboardXR.Demos.Video;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Flat Viewer app: watch standard 16:9 videos (and flat 3D SBS/TB) on a movable, resizable
    /// floating cinema screen with selectable backgrounds, sharing VideoLibrary and LocalVideoPicker
    /// with the 360 Video app.
    /// </summary>
    [RequireComponent(typeof(VideoPlayer))]
    public class FlatViewerDemo : Demo
    {
        const float k_ControlsBelowGaze = 20f;
        const float k_LowestPitch = -55f;
        const float k_PanelDistance = 1.6f;
        const float k_SkipSeconds = 10f;
        const int k_EntriesPerPage = 5;
        const float k_ScaleStep = 0.25f;
        const float k_DarkGlassOpacity = 0.72f;
        const float k_LightGlassOpacity = 0.82f;

        static readonly Vector2 k_LibrarySize = new(600f, 536f);
        static readonly Vector2 k_ControlsSize = new(600f, 668f);

        [SerializeField] FlatScreen m_Screen;
        [SerializeField] string[] m_Bundled = { "Sample_360.mp4", "Sample_180_sbs.mp4" };

        CoreServices m_Core;
        VideoPlayer m_Player;
        RenderTexture m_Texture;
        LocalVideoPicker m_Picker;
        FlatViewerFeedback m_Feedback;
        EarphoneClickBridge m_Earphones;
        M3Button m_HoveredButton;
        M3Button m_PodsButton;
        TouchScreenKeyboard m_UrlKeyboard;
        Coroutine m_Download;

        List<VideoEntry> m_Library = new();
        VideoEntry m_ActiveEntry;
        int m_Current = -1;
        int m_Wanted = -1;
        int m_Page;
        string m_LibraryNotice;
        float m_LibraryNoticeUntil;
        bool m_ShowingLibrary;
        bool m_ControlsShown;
        float m_JustDroppedAt = -10f;
        bool m_SavedPassthrough;
        bool m_HasSavedPassthrough;
        bool m_SavedDisableScanning;
        bool m_HasSavedBoundary;

        RectTransform m_Panel;
        Image m_PanelImage;
        RectTransform m_LibraryPage;
        RectTransform m_ControlsPage;
        TMP_Text m_Header;
        TMP_Text m_Title;
        TMP_Text m_InfoLine;
        TMP_Text m_Time;
        M3Button m_Play;
        M3Slider m_Seek;
        M3Slider m_DimSlider;
        TMP_Text m_DimLabel;
        TMP_Text m_DimValue;
        M3Slider m_DepthSlider;
        TMP_Text m_DepthLabel;
        TMP_Text m_DepthValue;
        M3Button m_Mode3DBtn;
        M3Button m_SwapEyesBtn;
        M3Button m_UpFolderBtn;
        VideoOrganizerPanel m_Organizer;
        string m_CurrentFolder;
        M3Button m_BgButton;
        M3Button m_MoveButton;
        M3Button m_SizeLabelButton;
        M3Button m_CurveButton;
        TMP_Text m_PageLabel;
        TMP_Text m_NoticeLabel;
        M3Button m_PreviousPage;
        M3Button m_NextPage;
        TMP_Text m_EmptyMessage;
        readonly List<(M3Button item, TMP_Text supporting)> m_EntryButtons = new();
        readonly List<M3Button> m_AllButtons = new();

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            if (m_Screen == null)
                m_Screen = FindAnyObjectByType<FlatScreen>() ?? new GameObject("Flat Screen").AddComponent<FlatScreen>();

            m_Player = GetComponent<VideoPlayer>();
            m_Player.playOnAwake = false;
            m_Player.source = VideoSource.Url;
            m_Player.renderMode = VideoRenderMode.RenderTexture;
            m_Player.isLooping = true;
            m_Player.skipOnDrop = true;
            if (m_Screen.ScreenAudioSource != null)
            {
                m_Player.audioOutputMode = VideoAudioOutputMode.AudioSource;
                m_Player.EnableAudioTrack(0, true);
                m_Player.SetTargetAudioSource(0, m_Screen.ScreenAudioSource);
            }
            else
            {
                m_Player.audioOutputMode = VideoAudioOutputMode.Direct;
            }
            m_Player.prepareCompleted += OnPrepared;
            m_Player.errorReceived += OnError;
            m_Screen.ScreenClicked += OnScreenClicked;
            M3Theme.ThemeChanged += ApplyThemeColors;

            // Hide room-scan '+' grid markers and stop background plane detection while watching.
            if (m_Core != null && m_Core.Boundary != null)
            {
                m_SavedDisableScanning = m_Core.Boundary.DisableScanning;
                m_HasSavedBoundary = true;
                m_Core.Boundary.DisableScanning = true;
            }

            m_Feedback = GetComponent<FlatViewerFeedback>() ?? gameObject.AddComponent<FlatViewerFeedback>();
            m_Earphones = GetComponent<EarphoneClickBridge>() ?? gameObject.AddComponent<EarphoneClickBridge>();
            m_Earphones.ClickPressed += HandleEarphoneClick;
            m_Earphones.NextPressed += HandleEarphoneNext;
            m_Earphones.PrevPressed += HandleEarphonePrev;
            m_Earphones.SetEnabled(true);
            m_Screen.GrabBarToggled += HandleGrabBarToggled;
            m_Screen.ScaleChanged += HandleScaleChanged;
            m_Picker = GetComponent<LocalVideoPicker>() ?? gameObject.AddComponent<LocalVideoPicker>();
            m_Screen.ResetPosition(m_Core.Head);
            BuildPanel();
            VisionOSHost.Instance?.CloseAllPanels();
            Refresh();
            ShowLibrary();
        }

        public override void OnDemoExit(CoreServices core)
        {
            if (m_Download != null)
            {
                StopCoroutine(m_Download);
                m_Download = null;
            }
            if (m_UrlKeyboard != null)
            {
                m_UrlKeyboard.active = false;
                m_UrlKeyboard = null;
            }
            CleanupInteractions();
            M3Theme.ThemeChanged -= ApplyThemeColors;
            if (m_Player != null)
            {
                m_Player.prepareCompleted -= OnPrepared;
                m_Player.errorReceived -= OnError;
                m_Player.Stop();
            }
            if (m_Screen != null)
            {
                m_Screen.ScreenClicked -= OnScreenClicked;
                m_Screen.Show(null, default);
            }
            RestorePassthrough();
            RestoreBoundary();
            ReleaseTexture();
            if (m_Panel != null)
            {
                Destroy(m_Panel.gameObject);
                m_Panel = null;
            }
            m_PanelImage = null;
            m_Header = null;
            m_EntryButtons.Clear();
            m_AllButtons.Clear();
            m_ActiveEntry = null;
            m_Current = -1;
            m_Core = null;
        }

        void CleanupInteractions()
        {
            m_HoveredButton = null;
            if (m_Core != null && m_Core.Gaze != null)
                m_Core.Gaze.SuppressReticle = false;
            GlobalEnvironment.Instance?.PauseVideoForForegroundMedia(false);
            if (m_Earphones != null)
            {
                m_Earphones.ClickPressed -= HandleEarphoneClick;
                m_Earphones.NextPressed -= HandleEarphoneNext;
                m_Earphones.PrevPressed -= HandleEarphonePrev;
                m_Earphones.SetEnabled(false);
            }
            if (m_Screen != null)
            {
                m_Screen.GrabBarToggled -= HandleGrabBarToggled;
                m_Screen.ScaleChanged -= HandleScaleChanged;
            }
        }

        void OnDestroy()
        {
            CleanupInteractions();
            M3Theme.ThemeChanged -= ApplyThemeColors;
            RestorePassthrough();
            RestoreBoundary();
            ReleaseTexture();
        }

        void Update()
        {
            if (m_Core == null)
                return;
            PollUrlKeyboard();

            bool isPlaying = m_Player != null && m_Player.isPlaying;
            GlobalEnvironment.Instance?.PauseVideoForForegroundMedia(isPlaying || (m_ActiveEntry != null && m_Player != null && !m_Player.isPrepared));

            // Drop & lock moving screen on tap/click anywhere (after brief grace period).
            if (m_Screen != null && m_Screen.IsMoving && m_Screen.MoveElapsedSeconds >= 0.22f)
            {
                var pointer = UnityEngine.InputSystem.Pointer.current;
                if (pointer != null && pointer.press.wasPressedThisFrame)
                {
                    m_JustDroppedAt = Time.unscaledTime;
                    m_Screen.SetMoving(false);
                    HandleGrabBarToggled(false);
                    UiSoundBank.PlaySelect();
                }
            }

            // Hide center gaze reticle while watching fullscreen video cleanly so it never obstructs the view.
            if (m_Core.Gaze != null)
            {
                bool hideReticle = isPlaying && !m_ShowingLibrary && !m_ControlsShown
                    && (m_Screen == null || (!m_Screen.IsMoving && !m_Screen.IsHandleHovered))
                    && m_HoveredButton == null;
                m_Core.Gaze.SuppressReticle = hideReticle;
            }

            if (m_ShowingLibrary)
                UpdateLibraryLabels();
            else if (m_ControlsShown)
                UpdateControls();
        }

        void Refresh()
        {
            if (string.IsNullOrEmpty(m_CurrentFolder))
                m_CurrentFolder = VideoLibrary.VideoFolder;
            m_Library = VideoLibrary.FindInFolder(m_CurrentFolder, m_Bundled, out var bundled);
            m_Page = 0;
            m_Current = m_ActiveEntry != null ? m_Library.IndexOf(m_ActiveEntry) : -1;
            Debug.Log($"[FlatViewer] {m_Library.Count} videos ({bundled} bundled)");
        }

        void Play(int index)
        {
            if (index < 0 || index >= m_Library.Count)
                return;
            var entry = m_Library[index];
            if (entry.IsFolder)
            {
                if (entry.IsLocked && !VideoLibrary.IsFolderUnlocked(entry.FolderPath))
                {
                    OpenOrganizer(entry.FolderPath);
                    return;
                }
                m_CurrentFolder = entry.FolderPath;
                Refresh();
                UpdateLibraryLabels();
                return;
            }
            m_Wanted = index;
            if (entry.NeedsDownload)
            {
                if (m_Download == null)
                    m_Download = StartCoroutine(DownloadThenPlay(entry, index));
                return;
            }

            m_Player.Stop();
            m_Screen.Show(null, default);
            m_Current = index;
            m_ActiveEntry = entry;
            GlobalEnvironment.Instance?.PauseVideoForForegroundMedia(true);
            m_Player.url = entry.Url;
            m_Player.Prepare();
            m_Title.text = entry.Title;
            entry.Status = "Loading";
        }

        IEnumerator DownloadThenPlay(VideoEntry entry, int index)
        {
            yield return DriveDownloader.Download(entry, null);
            m_Download = null;
            if (entry.Url != null && m_Wanted == index)
                Play(index);
        }

        void OnPrepared(VideoPlayer player)
        {
            var entry = m_ActiveEntry;
            if (entry == null)
                return;

            var width = (int)player.width;
            var height = (int)player.height;
            if (width <= 0 || height <= 0)
            {
                OnError(player, "Video has no picture");
                return;
            }

            if (m_Texture == null || m_Texture.width != width || m_Texture.height != height)
            {
                ReleaseTexture();
                m_Texture = new RenderTexture(width, height, 0) { name = "FlatVideo" };
            }
            player.targetTexture = m_Texture;
            // Preserve the user's chosen screen position and scale across track switches.
            // FlatScreen only reads Layout/IsStereo/EyeRect; Projection is unused for the curved arc screen.
            var format = new VideoFormat(Projection.Full360, entry.Format.Layout);
            m_Screen.Show(m_Texture, format);
            player.Play();
            entry.Status = null;
            HidePanel();
        }

        void OnError(VideoPlayer player, string message)
        {
            GlobalEnvironment.Instance?.PauseVideoForForegroundMedia(false);
            if (m_ActiveEntry != null)
                m_ActiveEntry.Status = $"Couldn't play: {message}";
            Debug.LogWarning($"[FlatViewer] Playback error: {message}");
            m_ActiveEntry = null;
            m_Current = -1;
            m_Screen.Show(null, default);
            ShowLibrary();
        }

        void TogglePlay()
        {
            if (m_ActiveEntry == null || !m_Player.isPrepared)
                return;
            if (m_Player.isPlaying)
                m_Player.Pause();
            else
                m_Player.Play();
        }

        void Skip(float seconds) => SeekTo(m_Player.time + seconds);

        void SeekTo(double seconds)
        {
            if (m_ActiveEntry == null || !m_Player.isPrepared || !m_Player.canSetTime)
                return;
            m_Player.time = System.Math.Clamp(seconds, 0.0, System.Math.Max(0.0, m_Player.length - 0.5));
        }

        void Next()
        {
            if (m_Library.Count > 0)
                Play((Mathf.Max(m_Current, 0) + 1) % m_Library.Count);
        }

        void CycleCurvature()
        {
            m_Screen.CycleCurvature();
            UpdateControls();
        }

        void StepBackground(int direction)
        {
            var bg = m_Screen.CycleBackground(direction);
            if (m_Core != null && m_Core.Passthrough != null)
            {
                if (bg == FlatBackground.Passthrough)
                {
                    if (!m_HasSavedPassthrough)
                    {
                        m_SavedPassthrough = m_Core.Passthrough.IsOn;
                        m_HasSavedPassthrough = true;
                    }
                    m_Core.Passthrough.Choose(true);
                }
                else
                {
                    RestorePassthrough();
                }
            }
            UpdateControls();
        }

        void RestorePassthrough()
        {
            if (m_HasSavedPassthrough && m_Core != null && m_Core.Passthrough != null)
            {
                m_Core.Passthrough.Choose(m_SavedPassthrough);
                m_HasSavedPassthrough = false;
            }
        }

        void RestoreBoundary()
        {
            if (m_HasSavedBoundary && m_Core != null && m_Core.Boundary != null)
            {
                m_Core.Boundary.DisableScanning = m_SavedDisableScanning;
                m_HasSavedBoundary = false;
            }
        }

        void ToggleMove()
        {
            bool next = !m_Screen.IsMoving;
            m_Screen.SetMoving(next);
            UpdateControls();
        }

        void AdjustScale(float delta)
        {
            m_Screen.AdjustScale(delta);
            UpdateControls();
        }

        void ResetScreen()
        {
            m_Screen.ResetPosition(m_Core?.Head);
            UpdateControls();
        }

        void GoUpLibraryFolder()
        {
            string root = System.IO.Path.GetFullPath(VideoLibrary.VideoFolder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            string cur = System.IO.Path.GetFullPath(string.IsNullOrEmpty(m_CurrentFolder) ? VideoLibrary.VideoFolder : m_CurrentFolder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            if (string.Equals(root, cur, System.StringComparison.OrdinalIgnoreCase)) return;
            m_CurrentFolder = System.IO.Path.GetDirectoryName(cur) ?? VideoLibrary.VideoFolder;
            Refresh();
            UpdateLibraryLabels();
        }

        void OpenOrganizer(string folder)
        {
            if (m_Organizer == null)
            {
                m_Organizer = GetComponent<VideoOrganizerPanel>() ?? gameObject.AddComponent<VideoOrganizerPanel>();
                m_Organizer.OnLibraryChanged = () => { Refresh(); UpdateLibraryLabels(); };
                m_Organizer.OnClosed = () => { Refresh(); UpdateLibraryLabels(); };
            }
            m_Organizer.Open(folder, m_Core?.Head);
        }

        void TogglePods()
        {
            if (m_Earphones == null)
                return;
            m_Earphones.Toggle();
            UpdateControls();
        }

        void HandleGrabBarToggled(bool moving)
        {
            m_Feedback?.PlayClick();
            UpdateControls();
        }

        void HandleScaleChanged(float scale)
        {
            UpdateControls();
        }

        void HandleEarphoneClick()
        {
            m_Feedback?.PlayClick();
            if (m_Screen != null && m_Screen.IsMoving)
            {
                m_Screen.SetMoving(false);
                HandleGrabBarToggled(false);
                return;
            }
            if (m_HoveredButton != null && m_HoveredButton.Interactable && m_HoveredButton.Button != null)
            {
                m_HoveredButton.Button.onClick.Invoke();
                return;
            }
            OnScreenClicked();
        }

        void HandleEarphoneNext()
        {
            m_Feedback?.PlayClick();
            Next();
        }

        void HandleEarphonePrev()
        {
            m_Feedback?.PlayClick();
            Skip(-k_SkipSeconds);
        }

        void OnScreenClicked()
        {
            if (Time.unscaledTime - m_JustDroppedAt < 0.35f)
                return;
            if (m_Screen.IsMoving)
            {
                m_JustDroppedAt = Time.unscaledTime;
                m_Screen.SetMoving(false);
                UpdateControls();
                return;
            }
            if (m_ShowingLibrary || m_ControlsShown)
                HidePanel();
            else
                ShowControls();
        }

        void PickLocalVideo()
        {
            if (m_Picker == null)
                return;
            m_Picker.Pick(copiedPath =>
            {
                if (this == null || m_Core == null || m_Panel == null || string.IsNullOrEmpty(copiedPath))
                    return;
                Refresh();
                var idx = m_Library.FindIndex(e => string.Equals(e.Url, copiedPath, System.StringComparison.OrdinalIgnoreCase));
                UpdateLibraryLabels();
                if (idx >= 0)
                    Play(idx);
            });
        }

        void OpenUrlPrompt()
        {
            if (m_UrlKeyboard != null && m_UrlKeyboard.active)
                return;
            m_UrlKeyboard = TouchScreenKeyboard.Open("", TouchScreenKeyboardType.URL, false, false, false, false,
                "Paste .mp4 or .m3u8 URL");
        }

        void PollUrlKeyboard()
        {
            if (m_UrlKeyboard == null)
                return;
            var status = m_UrlKeyboard.status;
            if (status == TouchScreenKeyboard.Status.Visible)
                return;
            var raw = status == TouchScreenKeyboard.Status.Done ? m_UrlKeyboard.text?.Trim() : null;
            m_UrlKeyboard = null;
            if (string.IsNullOrEmpty(raw))
                return;
            if (!IsValidStreamUrl(raw))
            {
                m_LibraryNotice = "Use http:// or https:// (.mp4 / .m3u8)";
                m_LibraryNoticeUntil = Time.unscaledTime + 4f;
                Debug.LogWarning($"[FlatViewer] Rejected invalid stream URL: {raw}");
                return;
            }
            PlayStreamUrl(raw);
        }

        void PlayStreamUrl(string url)
        {
            var title = "Stream";
            if (System.Uri.TryCreate(url, System.UriKind.Absolute, out var uri))
            {
                var leaf = System.IO.Path.GetFileName(uri.LocalPath);
                title = string.IsNullOrEmpty(leaf) ? uri.Host : leaf;
            }
            var entry = new VideoEntry
            {
                Title = title,
                Url = url,
                Format = VideoFormat.FromFileName(title),
                Status = "Connecting...",
            };
            m_Library.Insert(0, entry);
            m_Page = 0;
            Play(0);
        }

        public static bool IsValidStreamUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;
            return System.Uri.TryCreate(url.Trim(), System.UriKind.Absolute, out var uri)
                && (uri.Scheme == System.Uri.UriSchemeHttp || uri.Scheme == System.Uri.UriSchemeHttps);
        }

        void ShowLibrary()
        {
            m_ShowingLibrary = true;
            m_ControlsShown = false;
            m_LibraryPage.gameObject.SetActive(true);
            m_ControlsPage.gameObject.SetActive(false);
            PlacePanel(-10f, k_LibrarySize);
            UpdateLibraryLabels();
        }

        void ShowControls()
        {
            if (m_Core == null || m_Core.Head == null)
                return;
            m_ShowingLibrary = false;
            m_ControlsShown = true;
            m_LibraryPage.gameObject.SetActive(false);
            m_ControlsPage.gameObject.SetActive(true);
            float headPitch = Mathf.Asin(Mathf.Clamp(m_Core.Head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            PlacePanel(Mathf.Max(headPitch - k_ControlsBelowGaze, k_LowestPitch), k_ControlsSize);
            UpdateControls();
        }

        void HidePanel()
        {
            m_ShowingLibrary = false;
            m_ControlsShown = false;
            if (m_Panel != null)
                M3Fade.Hide(m_Panel.gameObject);
        }

        void PlacePanel(float pitch, Vector2 size)
        {
            if (m_Core == null || m_Core.Head == null || m_Panel == null)
                return;
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, k_PanelDistance, pitch);
            m_Panel.sizeDelta = size;
            M3Fade.Show(m_Panel.gameObject);
        }

        void UpdateControls()
        {
            var ready = m_ActiveEntry != null && m_Player != null && m_Player.isPrepared;
            if (m_ActiveEntry != null)
            {
                m_Title.text = m_ActiveEntry.Title;
                m_InfoLine.text = m_ActiveEntry.Status
                    ?? $"{FlatScreen.BackgroundLabel(m_Screen.Background)}  •  {m_Screen.Scale:F1}x  •  {FlatScreen.CurvatureLabel(m_Screen.Curvature)}  •  {LayoutLabel(m_ActiveEntry.Format.Layout)}";
            }
            m_Play.Icon = ready && m_Player.isPlaying ? "pause" : "play_arrow";
            m_Time.text = ready ? $"{Clock(m_Player.time)} / {Clock(m_Player.length)}" : "";
            m_Seek.Value = ready && m_Player.length > 0 ? (float)(m_Player.time / m_Player.length) : 0f;
            if (m_BgButton != null)
                m_BgButton.Text = FlatScreen.BackgroundLabel(m_Screen.Background);
            if (m_MoveButton != null)
            {
                m_MoveButton.Text = m_Screen.IsMoving ? "Place" : "Move";
                m_MoveButton.Selected = m_Screen.IsMoving;
            }
            if (m_PodsButton != null && m_Earphones != null)
            {
                m_PodsButton.Text = m_Earphones.IsEnabled ? "Pods On" : "Pods Off";
                m_PodsButton.Selected = m_Earphones.IsEnabled;
            }
            if (m_SizeLabelButton != null)
                m_SizeLabelButton.Text = $"{m_Screen.Scale:F1}x";
            if (m_CurveButton != null)
                m_CurveButton.Text = FlatScreen.CurvatureLabel(m_Screen.Curvature);
            if (m_DimSlider != null && Mathf.Abs(m_DimSlider.Value - m_Screen.EnvironmentDim) > 0.001f)
                m_DimSlider.Value = m_Screen.EnvironmentDim;
            if (m_DimValue != null)
                m_DimValue.text = $"{Mathf.RoundToInt(m_Screen.EnvironmentDim * 100f)}%";
            if (m_DepthSlider != null)
            {
                float normD = Mathf.InverseLerp(FlatScreen.k_MinDistance, FlatScreen.k_MaxDistance, m_Screen.Distance);
                if (Mathf.Abs(m_DepthSlider.Value - normD) > 0.001f)
                    m_DepthSlider.Value = normD;
            }
            if (m_DepthValue != null)
                m_DepthValue.text = $"{m_Screen.Distance:0.0}m";
            if (m_Mode3DBtn != null)
            {
                m_Mode3DBtn.Text = FlatScreen.Mode3DLabel(m_Screen.Mode3D);
                m_Mode3DBtn.Selected = m_Screen.Mode3D != Flat3DMode.Auto && m_Screen.Mode3D != Flat3DMode.Mono2D;
            }
            if (m_SwapEyesBtn != null)
            {
                m_SwapEyesBtn.Text = m_Screen.Swap3DEyes ? "Eyes R/L" : "Eyes L/R";
                m_SwapEyesBtn.Selected = m_Screen.Swap3DEyes;
            }
        }

        void UpdateLibraryLabels()
        {
            var pages = Mathf.Max(1, (m_Library.Count + k_EntriesPerPage - 1) / k_EntriesPerPage);
            m_Page = Mathf.Clamp(m_Page, 0, pages - 1);
            m_PageLabel.text = $"{m_Page + 1} of {pages}";
            var showNotice = m_LibraryNotice != null && Time.unscaledTime < m_LibraryNoticeUntil;
            if (!showNotice)
                m_LibraryNotice = null;
            if (m_NoticeLabel != null)
            {
                m_NoticeLabel.gameObject.SetActive(showNotice);
                if (showNotice)
                    m_NoticeLabel.text = m_LibraryNotice;
            }
            m_PreviousPage.Interactable = m_Page > 0;
            m_NextPage.Interactable = m_Page < pages - 1;
            m_EmptyMessage.gameObject.SetActive(m_Library.Count == 0);
            for (var i = 0; i < m_EntryButtons.Count; i++)
            {
                var index = m_Page * k_EntriesPerPage + i;
                var (item, supporting) = m_EntryButtons[i];
                item.gameObject.SetActive(index < m_Library.Count);
                if (index >= m_Library.Count)
                    continue;
                var entry = m_Library[index];
                item.Text = entry.Title;
                item.Icon = entry.IsFolder ? "folder_open" : (entry.NeedsDownload ? "cloud_download" : "movie");
                supporting.text = entry.Status ?? (entry.NeedsDownload
                    ? "Google Drive: pinch to download"
                    : LayoutLabel(entry.Format.Layout));
                if (item.Selected != (entry == m_ActiveEntry))
                    item.Selected = entry == m_ActiveEntry;
            }
        }

        void ApplyThemeColors()
        {
            if (m_PanelImage != null)
                m_PanelImage.color = GlassColor();
            if (m_Header != null)
                m_Header.color = M3Theme.OnSurface;
            if (m_Title != null)
                m_Title.color = M3Theme.OnSurface;
            if (m_InfoLine != null)
                m_InfoLine.color = M3Theme.OnSurfaceVariant;
            if (m_Time != null)
                m_Time.color = M3Theme.OnSurfaceVariant;
            if (m_PageLabel != null)
                m_PageLabel.color = M3Theme.OnSurfaceVariant;
            if (m_NoticeLabel != null) m_NoticeLabel.color = M3Theme.OnSurfaceVariant;
            if (m_EmptyMessage != null)
                m_EmptyMessage.color = M3Theme.OnSurfaceVariant;
            if (m_DimLabel != null)
                m_DimLabel.color = M3Theme.OnSurfaceVariant;
            if (m_DimValue != null)
                m_DimValue.color = M3Theme.OnSurfaceVariant;
            if (m_Seek != null)
                m_Seek.ApplyTheme();
            if (m_DimSlider != null)
                m_DimSlider.ApplyTheme();
            foreach (var (_, supporting) in m_EntryButtons)
            {
                if (supporting != null)
                    supporting.color = M3Theme.OnSurfaceVariant;
            }
            foreach (var btn in m_AllButtons)
            {
                if (btn != null)
                    btn.Apply();
            }
        }

        T Track<T>(T btn) where T : M3Button
        {
            if (btn != null)
            {
                m_AllButtons.Add(btn);
                m_Feedback?.Attach(btn, scaleOnHover: true);
                if (btn.Button != null)
                    btn.Button.onClick.AddListener(() => m_Feedback?.PlayClick());
                var hoverRelay = btn.gameObject.GetComponent<ButtonHoverTracker>()
                    ?? btn.gameObject.AddComponent<ButtonHoverTracker>();
                hoverRelay.Init(this, btn);
            }
            return btn;
        }

        static Color GlassColor() => M3Theme.WithAlpha(M3Theme.SurfaceContainer,
            M3Theme.IsDarkMode ? k_DarkGlassOpacity : k_LightGlassOpacity);

        static string LayoutLabel(StereoLayout layout) => layout switch
        {
            StereoLayout.SideBySide => "Flat 3D SBS",
            StereoLayout.TopBottom => "Flat 3D TB",
            _ => "Flat 2D",
        };

        void BuildPanel()
        {
            m_EntryButtons.Clear();
            m_AllButtons.Clear();

            m_Panel = WorldUi.Panel("Flat Viewer Panel", transform, k_LibrarySize, k_PanelDistance, GlassColor());
            m_PanelImage = m_Panel.GetComponent<Image>();

            // Library Page (reuses VideoLibrary & LocalVideoPicker from 360 Video)
            m_LibraryPage = WorldUi.CreateGroup("Library", m_Panel);
            m_Header = M3.Text("Header", m_LibraryPage, "Flat Viewer", M3Theme.Type.TitleLarge, new Vector2(-176f, 220f), new Vector2(200f, 32f),
                alignment: TextAlignmentOptions.Left);
            Track(M3.Button("StreamUrl", m_LibraryPage, "URL", M3Button.Variant.Outlined, new Vector2(18f, 220f), OpenUrlPrompt, width: 92f));
            Track(M3.Button("AddVideo", m_LibraryPage, "Add Video", M3Button.Variant.Tonal, new Vector2(142f, 220f), PickLocalVideo, width: 136f));
            Track(M3.IconButton("Refresh", m_LibraryPage, "refresh", M3Button.Variant.Text, new Vector2(248f, 220f), () =>
            {
                Refresh();
                UpdateLibraryLabels();
            }));
            for (var i = 0; i < k_EntriesPerPage; i++)
            {
                var slot = i;
                var entryTuple = M3.ListItem($"Entry {i}", m_LibraryPage, "movie", new Vector2(0f, 152f - i * 68f), 552f,
                    () => Play(m_Page * k_EntriesPerPage + slot));
                Track(entryTuple.item);
                m_EntryButtons.Add(entryTuple);
            }
            m_EmptyMessage = M3.Text("Empty", m_LibraryPage,
                "No videos yet.\n\nTap Add Video to pick an MP4, MOV, M4V, or WEBM from Files, or copy files into the app's Videos folder via Finder/adb.",
                M3Theme.Type.BodyMedium, new Vector2(0f, 16f), new Vector2(520f, 200f), M3Theme.OnSurfaceVariant);
            m_NoticeLabel = M3.Text("Notice", m_LibraryPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, -167f), new Vector2(520f, 22f),
                M3Theme.OnSurfaceVariant);
            m_NoticeLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_NoticeLabel.overflowMode = TextOverflowModes.Ellipsis;
            m_NoticeLabel.gameObject.SetActive(false);
            m_PreviousPage = Track(M3.IconButton("Previous page", m_LibraryPage, "chevron_left", M3Button.Variant.Text, new Vector2(-86f, -212f),
                () => { m_Page--; UpdateLibraryLabels(); }));
            m_PageLabel = M3.Text("Page", m_LibraryPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, -212f), new Vector2(100f, 24f),
                M3Theme.OnSurfaceVariant);
            m_NextPage = Track(M3.IconButton("Next page", m_LibraryPage, "chevron_right", M3Button.Variant.Text, new Vector2(86f, -212f),
                () => { m_Page++; UpdateLibraryLabels(); }));
            m_UpFolderBtn = Track(M3.Button("UpFolder", m_LibraryPage, "Up", M3Button.Variant.Outlined, new Vector2(-216f, -212f), GoUpLibraryFolder, "undo", 96f));
            Track(M3.Button("Organize", m_LibraryPage, "Organize", M3Button.Variant.Tonal, new Vector2(210f, -212f), () => OpenOrganizer(m_CurrentFolder), "folder_open", 124f));

            // Controls Page (symmetric 24dp top/bottom margins inside 600x668)
            m_ControlsPage = WorldUi.CreateGroup("Controls", m_Panel);
            m_Title = M3.Text("Title", m_ControlsPage, "", M3Theme.Type.TitleMedium, new Vector2(0f, 298f), new Vector2(552f, 24f));
            m_Title.textWrappingMode = TextWrappingModes.NoWrap;
            m_InfoLine = M3.Text("Info", m_ControlsPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, 274f), new Vector2(552f, 20f),
                M3Theme.OnSurfaceVariant);
            m_Seek = M3.Slider("Seek", m_ControlsPage, new Vector2(0f, 232f), 552f);
            m_Seek.Clicked += fraction =>
            {
                m_Feedback?.PlayClick();
                if (m_ActiveEntry != null && m_Player.isPrepared)
                    SeekTo(fraction * m_Player.length);
            };
            m_Feedback?.Attach(m_Seek, scaleOnHover: false);
            m_Time = M3.Text("Time", m_ControlsPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, 190f), new Vector2(552f, 20f),
                M3Theme.OnSurfaceVariant);

            Track(M3.IconButton("Back 10 s", m_ControlsPage, "replay_10", M3Button.Variant.Tonal, new Vector2(-100f, 134f),
                () => Skip(-k_SkipSeconds)));
            m_Play = Track(M3.IconButton("Play", m_ControlsPage, "play_arrow", M3Button.Variant.Filled, new Vector2(0f, 134f), TogglePlay, 80f));
            Track(M3.IconButton("Ahead 10 s", m_ControlsPage, "forward_10", M3Button.Variant.Tonal, new Vector2(100f, 134f),
                () => Skip(k_SkipSeconds)));

            // Row 1: Library, Next, Move/Place, EarPods click toggle
            Track(M3.Button("Library", m_ControlsPage, "Library", M3Button.Variant.Tonal, new Vector2(-198f, 46f), ShowLibrary, width: 124f));
            Track(M3.Button("Next", m_ControlsPage, "Next", M3Button.Variant.Tonal, new Vector2(-66f, 46f), Next, width: 124f));
            m_MoveButton = Track(M3.Button("Move", m_ControlsPage, "Move", M3Button.Variant.Tonal, new Vector2(66f, 46f), ToggleMove, width: 124f));
            m_PodsButton = Track(M3.Button("Pods", m_ControlsPage, "Pods On", M3Button.Variant.Tonal, new Vector2(198f, 46f), TogglePods, width: 124f));

            // Row 2: Smaller, Reset Size, Larger, Curve
            Track(M3.Button("SizeDown", m_ControlsPage, "Smaller", M3Button.Variant.Outlined, new Vector2(-198f, -18f), () => AdjustScale(-k_ScaleStep), width: 124f));
            m_SizeLabelButton = Track(M3.Button("SizeReset", m_ControlsPage, "1.0x", M3Button.Variant.Outlined, new Vector2(-66f, -18f), ResetScreen, width: 124f));
            Track(M3.Button("SizeUp", m_ControlsPage, "Larger", M3Button.Variant.Outlined, new Vector2(66f, -18f), () => AdjustScale(k_ScaleStep), width: 124f));
            m_CurveButton = Track(M3.Button("Curve", m_ControlsPage, FlatScreen.CurvatureLabel(FlatScreen.k_DefaultCurvature), M3Button.Variant.Outlined, new Vector2(198f, -18f), CycleCurvature, width: 124f));

            // Row 3: 3D Movie Controls (2D / HSBS / FSBS / HTB / FTB / Auto + Swap Eyes)
            m_Mode3DBtn = Track(M3.Button("Mode3D", m_ControlsPage, "3D Auto", M3Button.Variant.Tonal, new Vector2(-136f, -82f), () => { m_Screen.Cycle3DMode(); UpdateControls(); }, "aspect_ratio", 252f));
            m_SwapEyesBtn = Track(M3.Button("SwapEyes", m_ControlsPage, "Eyes L/R", M3Button.Variant.Outlined, new Vector2(136f, -82f), () => { m_Screen.ToggleSwap3DEyes(); UpdateControls(); }, width: 252f));

            // Row 4: Prev BG, Environment Name, Next BG
            Track(M3.IconButton("PrevBg", m_ControlsPage, "chevron_left", M3Button.Variant.Tonal, new Vector2(-232f, -148f), () => StepBackground(-1)));
            m_BgButton = Track(M3.Button("Background", m_ControlsPage, "Ocean", M3Button.Variant.Tonal, new Vector2(0f, -148f), () => StepBackground(1), width: 392f));
            Track(M3.IconButton("NextBg", m_ControlsPage, "chevron_right", M3Button.Variant.Tonal, new Vector2(232f, -148f), () => StepBackground(1)));

            // Row 5: Cinema Theater Dimming Slider
            m_DimLabel = M3.Text("DimLabel", m_ControlsPage, "Dim", M3Theme.Type.BodyMedium, new Vector2(-240f, -214f), new Vector2(68f, 24f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_DimSlider = M3.Slider("Dim", m_ControlsPage, new Vector2(0f, -214f), 392f);
            m_DimSlider.Clicked += fraction =>
            {
                m_Feedback?.PlayClick();
                m_Screen.SetEnvironmentDim(fraction);
                UpdateControls();
            };
            m_Feedback?.Attach(m_DimSlider, scaleOnHover: false);
            m_DimValue = M3.Text("DimValue", m_ControlsPage, "0%", M3Theme.Type.BodyMedium, new Vector2(240f, -214f), new Vector2(68f, 24f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);

            // Row 6: True 3D Screen Distance Slider (moves screen closer/farther in 3D space)
            m_DepthLabel = M3.Text("DepthLabel", m_ControlsPage, "Depth", M3Theme.Type.BodyMedium, new Vector2(-240f, -278f), new Vector2(68f, 24f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_DepthSlider = M3.Slider("Depth", m_ControlsPage, new Vector2(0f, -278f), 392f);
            m_DepthSlider.Clicked += fraction =>
            {
                m_Feedback?.PlayClick();
                float d = Mathf.Lerp(FlatScreen.k_MinDistance, FlatScreen.k_MaxDistance, fraction);
                m_Screen.SetDistance(d);
                GlobalEnvironment.Instance?.RefreshRayFade();
                if (m_DepthValue != null)
                    m_DepthValue.text = $"{m_Screen.Distance:0.0}m";
            };
            m_Feedback?.Attach(m_DepthSlider, scaleOnHover: false);
            m_DepthValue = M3.Text("DepthValue", m_ControlsPage, $"{FlatScreen.k_DefaultDistance:0.0}m", M3Theme.Type.BodyMedium, new Vector2(240f, -278f), new Vector2(68f, 24f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);
        }

        void ReleaseTexture()
        {
            if (m_Texture == null)
                return;
            if (m_Player != null && m_Player.targetTexture == m_Texture)
                m_Player.targetTexture = null;
            m_Texture.Release();
            Destroy(m_Texture);
            m_Texture = null;
        }

        static string Clock(double seconds)
        {
            var s = System.Math.Max(0, (int)seconds);
            return s >= 3600 ? $"{s / 3600}:{(s / 60) % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        }
        sealed class ButtonHoverTracker : MonoBehaviour,
            UnityEngine.EventSystems.IPointerEnterHandler,
            UnityEngine.EventSystems.IPointerExitHandler
        {
            FlatViewerDemo m_Owner;
            M3Button m_Button;

            public void Init(FlatViewerDemo owner, M3Button button)
            {
                m_Owner = owner;
                m_Button = button;
            }

            public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData eventData)
            {
                if (m_Owner != null)
                    m_Owner.m_HoveredButton = m_Button;
            }

            public void OnPointerExit(UnityEngine.EventSystems.PointerEventData eventData)
            {
                if (m_Owner != null && m_Owner.m_HoveredButton == m_Button)
                    m_Owner.m_HoveredButton = null;
            }

            void OnDisable()
            {
                if (m_Owner != null && m_Owner.m_HoveredButton == m_Button)
                    m_Owner.m_HoveredButton = null;
            }
        }
    }
}
