using System;
using System.Collections.Generic;
using System.IO;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos.FlatViewer
{
    public enum MicroAppKind
    {
        Notes,
        Clock,
        Photos,
        Docs,
    }

    /// <summary>
    /// Lightweight native world-space micro-apps (Notes, Clock/Timer, Photos, Docs)
    /// with universal visionOS Grab Bars and real glass UI sounds.
    /// </summary>
    public class MicroApps : MonoBehaviour
    {
        const string k_PrefNotes = "VisionOS.Notes";

        RectTransform m_NotesPanel;
        TMP_Text m_NotesBody;
        TouchScreenKeyboard m_NoteKeyboard;
        readonly List<string> m_Notes = new();

        RectTransform m_ClockPanel;
        TMP_Text m_ClockText;
        TMP_Text m_TimerText;
        float m_TimerRemaining;
        bool m_TimerRunning;

        RectTransform m_PhotosPanel;
        RawImage m_PhotoImage;
        TMP_Text m_PhotoTitle;
        Texture2D m_ActivePhoto;
        readonly List<string> m_PhotoPaths = new();
        int m_PhotoIndex;

        RectTransform m_DocsPanel;
        TMP_Text m_DocTitle;
        TMP_Text m_DocBody;
        readonly List<string> m_DocPaths = new();
        int m_DocIndex;

        public Action OnWindowClosed;

        public void Open(MicroAppKind kind, Transform head)
        {
            UiSoundBank.PlayOpen();
            RectTransform panel = kind switch
            {
                MicroAppKind.Notes => EnsureNotes(),
                MicroAppKind.Clock => EnsureClock(),
                MicroAppKind.Photos => EnsurePhotos(),
                MicroAppKind.Docs => EnsureDocs(),
                _ => null,
            };
            if (panel == null)
                return;
            PlaceInFront(panel, head, 1.65f);
            panel.gameObject.SetActive(true);
            if (kind == MicroAppKind.Photos) RefreshPhotos();
            if (kind == MicroAppKind.Docs) RefreshDocs();
        }

        public void CloseAll()
        {
            if (m_NoteKeyboard != null)
            {
                m_NoteKeyboard.active = false;
                m_NoteKeyboard = null;
            }
            if (m_NotesPanel != null) m_NotesPanel.gameObject.SetActive(false);
            if (m_ClockPanel != null) m_ClockPanel.gameObject.SetActive(false);
            if (m_PhotosPanel != null) m_PhotosPanel.gameObject.SetActive(false);
            if (m_DocsPanel != null) m_DocsPanel.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (m_ActivePhoto != null) Destroy(m_ActivePhoto);
        }

        void Update()
        {
            if (m_NoteKeyboard != null && m_NoteKeyboard.status != TouchScreenKeyboard.Status.Visible)
            {
                if (m_NoteKeyboard.status == TouchScreenKeyboard.Status.Done)
                {
                    var text = m_NoteKeyboard.text?.Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        m_Notes.Insert(0, $"• {DateTime.Now:HH:mm} — {text}");
                        if (m_Notes.Count > 12) m_Notes.RemoveAt(m_Notes.Count - 1);
                        SaveNotes();
                        RefreshNotesText();
                    }
                }
                m_NoteKeyboard = null;
            }

            if (m_ClockPanel != null && m_ClockPanel.gameObject.activeSelf)
            {
                m_ClockText.text = DateTime.Now.ToString("HH:mm:ss");
                if (m_TimerRunning)
                {
                    m_TimerRemaining -= Time.unscaledDeltaTime;
                    if (m_TimerRemaining <= 0f)
                    {
                        m_TimerRemaining = 0f;
                        m_TimerRunning = false;
                        UiSoundBank.PlaySelect();
                    }
                }
                var ts = TimeSpan.FromSeconds(Mathf.CeilToInt(m_TimerRemaining));
                m_TimerText.text = $"Timer  {(int)ts.TotalMinutes:00}:{ts.Seconds:00}";
            }
        }

        static void PlaceInFront(RectTransform panel, Transform head, float dist)
        {
            if (head == null)
                return;
            var pos = head.position + head.forward * dist;
            panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
        }

        RectTransform CreateWindow(string name, Vector2 size, Action onClose)
        {
            var panel = WorldUi.Panel(name, transform, size, 1.65f);
            M3.IconButton("Close", panel, "close", M3Button.Variant.Text, new Vector2(size.x * 0.5f - 32f, size.y * 0.5f - 32f), () =>
            {
                UiSoundBank.PlayClose();
                onClose?.Invoke();
                OnWindowClosed?.Invoke();
            });
            WindowGrabBar.AttachToPanel(panel, 1.65f);
            panel.gameObject.SetActive(false);
            return panel;
        }

        RectTransform EnsureNotes()
        {
            if (m_NotesPanel != null) return m_NotesPanel;
            LoadNotes();
            m_NotesPanel = CreateWindow("NotesApp", new Vector2(460f, 380f), () => m_NotesPanel.gameObject.SetActive(false));
            M3.Text("Title", m_NotesPanel, "Notes", M3Theme.Type.TitleLarge, new Vector2(-120f, 158f), new Vector2(180f, 32f), alignment: TextAlignmentOptions.Left);
            m_NotesBody = M3.Text("Body", m_NotesPanel, "", M3Theme.Type.BodyMedium, new Vector2(0f, 14f), new Vector2(400f, 210f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.TopLeft);
            M3.Button("Add", m_NotesPanel, "Add Note", M3Button.Variant.Tonal, new Vector2(-84f, -138f), () =>
            {
                m_NoteKeyboard = TouchScreenKeyboard.Open("", TouchScreenKeyboardType.Default, false, false, false, false, "Type a quick note...");
            }, width: 148f);
            M3.Button("Clear", m_NotesPanel, "Clear", M3Button.Variant.Outlined, new Vector2(84f, -138f), () =>
            {
                m_Notes.Clear();
                SaveNotes();
                RefreshNotesText();
            }, width: 148f);
            RefreshNotesText();
            return m_NotesPanel;
        }

        void LoadNotes()
        {
            m_Notes.Clear();
            var raw = PlayerPrefs.GetString(k_PrefNotes, "");
            if (!string.IsNullOrEmpty(raw))
                m_Notes.AddRange(raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        void SaveNotes()
        {
            PlayerPrefs.SetString(k_PrefNotes, string.Join("\n", m_Notes));
            PlayerPrefs.Save();
        }

        void RefreshNotesText()
        {
            if (m_NotesBody == null) return;
            m_NotesBody.text = m_Notes.Count == 0
                ? "No notes yet. Tap Add Note to jot down a quick thought."
                : string.Join("\n", m_Notes);
        }

        RectTransform EnsureClock()
        {
            if (m_ClockPanel != null) return m_ClockPanel;
            m_ClockPanel = CreateWindow("ClockApp", new Vector2(420f, 280f), () => m_ClockPanel.gameObject.SetActive(false));
            M3.Text("Title", m_ClockPanel, "Clock & Timer", M3Theme.Type.TitleMedium, new Vector2(-86f, 108f), new Vector2(200f, 28f), alignment: TextAlignmentOptions.Left);
            m_ClockText = M3.Text("Clock", m_ClockPanel, "00:00:00", M3Theme.Type.HeadlineSmall, new Vector2(0f, 44f), new Vector2(360f, 52f));
            m_TimerText = M3.Text("Timer", m_ClockPanel, "Timer  00:00", M3Theme.Type.TitleMedium, new Vector2(0f, -14f), new Vector2(360f, 32f), M3Theme.OnSurfaceVariant);
            M3.Button("Plus1", m_ClockPanel, "+1m", M3Button.Variant.Outlined, new Vector2(-128f, -84f), () => m_TimerRemaining += 60f, width: 76f);
            M3.Button("Plus5", m_ClockPanel, "+5m", M3Button.Variant.Outlined, new Vector2(-42f, -84f), () => m_TimerRemaining += 300f, width: 76f);
            M3.Button("Start", m_ClockPanel, "Start/Stop", M3Button.Variant.Tonal, new Vector2(56f, -84f), () => m_TimerRunning = !m_TimerRunning, width: 108f);
            M3.Button("Reset", m_ClockPanel, "Reset", M3Button.Variant.Text, new Vector2(152f, -84f), () => { m_TimerRunning = false; m_TimerRemaining = 0f; }, width: 70f);
            return m_ClockPanel;
        }

        RectTransform EnsurePhotos()
        {
            if (m_PhotosPanel != null) return m_PhotosPanel;
            m_PhotosPanel = CreateWindow("PhotosApp", new Vector2(500f, 390f), () => m_PhotosPanel.gameObject.SetActive(false));
            m_PhotoTitle = M3.Text("Title", m_PhotosPanel, "Photos", M3Theme.Type.TitleMedium, new Vector2(-40f, 162f), new Vector2(360f, 28f), alignment: TextAlignmentOptions.Left);
            var imgGo = new GameObject("PhotoView", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(m_PhotosPanel, false);
            var rt = (RectTransform)imgGo.transform;
            rt.sizeDelta = new Vector2(440f, 236f);
            rt.anchoredPosition = new Vector2(0f, 2f);
            m_PhotoImage = imgGo.GetComponent<RawImage>();
            M3.Button("Prev", m_PhotosPanel, "Prev", M3Button.Variant.Tonal, new Vector2(-90f, -148f), () => StepPhoto(-1), width: 140f);
            M3.Button("Next", m_PhotosPanel, "Next", M3Button.Variant.Tonal, new Vector2(90f, -148f), () => StepPhoto(1), width: 140f);
            return m_PhotosPanel;
        }

        void RefreshPhotos()
        {
            m_PhotoPaths.Clear();
            var dir = Path.Combine(Application.persistentDataPath, "Photos");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".jpg" || ext == ".jpeg" || ext == ".png")
                    m_PhotoPaths.Add(f);
            }
            m_PhotoPaths.Sort(StringComparer.OrdinalIgnoreCase);
            ShowPhoto(0);
        }

        void StepPhoto(int delta)
        {
            if (m_PhotoPaths.Count == 0) return;
            ShowPhoto((m_PhotoIndex + delta + m_PhotoPaths.Count) % m_PhotoPaths.Count);
        }

        void ShowPhoto(int index)
        {
            if (m_ActivePhoto != null) { Destroy(m_ActivePhoto); m_ActivePhoto = null; }
            if (m_PhotoPaths.Count == 0)
            {
                m_PhotoImage.texture = null;
                m_PhotoTitle.text = "Photos (drop JPG/PNG in app's Photos folder)";
                return;
            }
            m_PhotoIndex = Mathf.Clamp(index, 0, m_PhotoPaths.Count - 1);
            var bytes = File.ReadAllBytes(m_PhotoPaths[m_PhotoIndex]);
            m_ActivePhoto = new Texture2D(2, 2);
            m_ActivePhoto.LoadImage(bytes);
            m_PhotoImage.texture = m_ActivePhoto;
            m_PhotoTitle.text = $"{m_PhotoIndex + 1}/{m_PhotoPaths.Count}  {Path.GetFileName(m_PhotoPaths[m_PhotoIndex])}";
        }

        RectTransform EnsureDocs()
        {
            if (m_DocsPanel != null) return m_DocsPanel;
            m_DocsPanel = CreateWindow("DocsApp", new Vector2(520f, 400f), () => m_DocsPanel.gameObject.SetActive(false));
            m_DocTitle = M3.Text("Title", m_DocsPanel, "Docs", M3Theme.Type.TitleMedium, new Vector2(-40f, 168f), new Vector2(380f, 28f), alignment: TextAlignmentOptions.Left);
            m_DocBody = M3.Text("Body", m_DocsPanel, "", M3Theme.Type.BodyMedium, new Vector2(0f, 14f), new Vector2(460f, 240f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.TopLeft);
            M3.Button("Prev", m_DocsPanel, "Prev", M3Button.Variant.Tonal, new Vector2(-90f, -152f), () => StepDoc(-1), width: 140f);
            M3.Button("Next", m_DocsPanel, "Next", M3Button.Variant.Tonal, new Vector2(90f, -152f), () => StepDoc(1), width: 140f);
            return m_DocsPanel;
        }

        void RefreshDocs()
        {
            m_DocPaths.Clear();
            var dir = Path.Combine(Application.persistentDataPath, "Documents");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".txt" || ext == ".md" || ext == ".pdf")
                    m_DocPaths.Add(f);
            }
            m_DocPaths.Sort(StringComparer.OrdinalIgnoreCase);
            ShowDoc(0);
        }

        void StepDoc(int delta)
        {
            if (m_DocPaths.Count == 0) return;
            ShowDoc((m_DocIndex + delta + m_DocPaths.Count) % m_DocPaths.Count);
        }

        void ShowDoc(int index)
        {
            if (m_DocPaths.Count == 0)
            {
                m_DocTitle.text = "Docs";
                m_DocBody.text = "No documents yet. Copy .txt, .md, or .pdf files into the app's Documents folder via Finder/Files.";
                return;
            }
            m_DocIndex = Mathf.Clamp(index, 0, m_DocPaths.Count - 1);
            var path = m_DocPaths[m_DocIndex];
            var ext = Path.GetExtension(path).ToLowerInvariant();
            m_DocTitle.text = $"{m_DocIndex + 1}/{m_DocPaths.Count}  {Path.GetFileName(path)}";
            if (ext == ".pdf")
            {
                var kb = new FileInfo(path).Length / 1024f;
                m_DocBody.text = $"PDF Document ({kb:0.0} KB)\n\nPath:\n{path}\n\n(Binary PDF preview requires native PDFKit viewer — .txt and .md render inline right here.)";
            }
            else
            {
                var content = File.ReadAllText(path);
                if (content.Length > 700) content = content.Substring(0, 700) + "...";
                m_DocBody.text = content;
            }
        }
    }
}
