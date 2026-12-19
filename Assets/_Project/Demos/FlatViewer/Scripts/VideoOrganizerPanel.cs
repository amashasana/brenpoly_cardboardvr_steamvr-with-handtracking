using System;
using System.Collections.Generic;
using System.IO;
using CardboardXR.Demos.Video;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// Shared File Organizer overlay for Flat Viewer & 360 Viewer (both use VideoLibrary.VideoFolder).
    /// Supports creating folders, renaming files/folders, moving files between folders,
    /// deleting with 2-tap confirm, and salted SHA-256 folder password locks.
    /// </summary>
    public class VideoOrganizerPanel : MonoBehaviour
    {
        const int k_RowsPerPage = 5;

        enum KeyboardAction { None, NewFolder, Rename, SetPassword, UnlockPassword }

        RectTransform m_Panel;
        TMP_Text m_Breadcrumb;
        TMP_Text m_Status;
        readonly List<M3Button> m_RowBtns = new();
        readonly List<string> m_ItemPaths = new();
        readonly List<bool> m_ItemIsFolder = new();
        M3Button m_PrevBtn;
        M3Button m_NextBtn;
        TMP_Text m_PageText;
        M3Button m_DeleteBtn;
        M3Button m_LockBtn;
        M3Button m_MoveBtn;

        string m_CurrentFolder;
        string m_SelectedPath;
        bool m_SelectedIsFolder;
        string m_MoveSourceFile;
        int m_Page;
        float m_DeleteConfirmUntil;
        float m_UnlockConfirmUntil;
        TouchScreenKeyboard m_Keyboard;
        KeyboardAction m_PendingAction = KeyboardAction.None;
        string m_PendingTargetPath;
        bool m_HasSavedMono;
        bool m_SavedMono;

        public Action OnLibraryChanged;
        public Action OnClosed;

        public bool IsOpen => m_Panel != null && m_Panel.gameObject.activeSelf;

        public void Open(string startFolder, Transform head)
        {
            m_CurrentFolder = string.IsNullOrEmpty(startFolder) ? VideoLibrary.VideoFolder : startFolder;
            m_SelectedPath = null;
            m_MoveSourceFile = null;
            m_Page = 0;
            if (m_Panel == null)
                BuildPanel();
            m_Panel.gameObject.SetActive(true);
            if (head != null)
                WorldUi.PlaceInFront(m_Panel, head, 1.6f, -8f);
            Reload("Select a file or folder to organize");
        }

        public void Close()
        {
            CloseKeyboard();
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
            OnClosed?.Invoke();
        }

        void OnDestroy()
        {
            CloseKeyboard();
            if (m_Panel != null)
                Destroy(m_Panel.gameObject);
        }

        void BuildPanel()
        {
            m_Panel = WorldUi.Panel("File Organizer", transform, new Vector2(620f, 560f), 1.6f);
            M3.Icon("FolderIco", m_Panel, "folder_open", 24f, new Vector2(-272f, 240f), M3Theme.Primary);
            M3.Text("Title", m_Panel, "Video Organizer", M3Theme.Type.TitleLarge, new Vector2(-80f, 240f), new Vector2(320f, 30f), alignment: TextAlignmentOptions.Left);
            M3.IconButton("Up", m_Panel, "undo", M3Button.Variant.Tonal, new Vector2(198f, 240f), GoUpFolder);
            M3.IconButton("Close", m_Panel, "close", M3Button.Variant.Text, new Vector2(268f, 240f), Close);

            m_Breadcrumb = M3.Text("Path", m_Panel, "Videos/", M3Theme.Type.BodyMedium, new Vector2(0f, 200f), new Vector2(560f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);

            // 5 item rows
            for (int i = 0; i < k_RowsPerPage; i++)
            {
                int idx = i;
                float y = 148f - i * 54f;
                var btn = M3.Button($"Row{i}", m_Panel, "", M3Button.Variant.Outlined, new Vector2(0f, y), () => OnRowClicked(idx), width: 560f);
                m_RowBtns.Add(btn);
            }

            // Paging row
            m_PrevBtn = M3.IconButton("Prev", m_Panel, "chevron_left", M3Button.Variant.Text, new Vector2(-86f, -124f), () => { m_Page = Mathf.Max(0, m_Page - 1); RefreshList(); });
            m_PageText = M3.Text("Page", m_Panel, "1/1", M3Theme.Type.BodyMedium, new Vector2(0f, -124f), new Vector2(96f, 24f), M3Theme.OnSurfaceVariant);
            m_NextBtn = M3.IconButton("Next", m_Panel, "chevron_right", M3Button.Variant.Text, new Vector2(86f, -124f), () => { m_Page++; RefreshList(); });

            // Action row
            M3.Button("NewFolder", m_Panel, "+ Folder", M3Button.Variant.Tonal, new Vector2(-224f, -182f), () => BeginKeyboard(KeyboardAction.NewFolder, m_CurrentFolder, ""), width: 110f);
            M3.Button("Rename", m_Panel, "Rename", M3Button.Variant.Tonal, new Vector2(-112f, -182f), OnRenameClicked, width: 102f);
            m_MoveBtn = M3.Button("Move", m_Panel, "Move", M3Button.Variant.Tonal, new Vector2(0f, -182f), OnMoveClicked, width: 102f);
            m_LockBtn = M3.Button("Lock", m_Panel, "Lock", M3Button.Variant.Outlined, new Vector2(112f, -182f), OnLockClicked, width: 102f);
            m_DeleteBtn = M3.Button("Delete", m_Panel, "Delete", M3Button.Variant.Text, new Vector2(224f, -182f), OnDeleteClicked, width: 102f);

            m_Status = M3.Text("Status", m_Panel, "", M3Theme.Type.BodyMedium, new Vector2(0f, -240f), new Vector2(560f, 28f), M3Theme.OnSurfaceVariant);

            WindowGrabBar.AttachToPanel(m_Panel, 1.6f);
        }

        void Reload(string status = null)
        {
            m_ItemPaths.Clear();
            m_ItemIsFolder.Clear();
            Directory.CreateDirectory(m_CurrentFolder);
            foreach (var sub in VideoLibrary.ListSubfolders(m_CurrentFolder))
            {
                m_ItemPaths.Add(sub);
                m_ItemIsFolder.Add(true);
            }
            foreach (var f in Directory.GetFiles(m_CurrentFolder))
            {
                var leaf = Path.GetFileName(f);
                if (leaf.StartsWith(".")) continue;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".mp4" || ext == ".mov" || ext == ".m4v" || ext == ".webm")
                {
                    m_ItemPaths.Add(f);
                    m_ItemIsFolder.Add(false);
                }
            }
            m_ItemPaths.Sort((a, b) =>
            {
                bool af = Directory.Exists(a), bf = Directory.Exists(b);
                if (af != bf) return af ? -1 : 1;
                return string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
            });
            m_ItemIsFolder.Clear();
            foreach (var p in m_ItemPaths) m_ItemIsFolder.Add(Directory.Exists(p));

            if (m_Breadcrumb != null)
            {
                string root = Path.GetFullPath(VideoLibrary.VideoFolder).TrimEnd(Path.DirectorySeparatorChar);
                string cur = Path.GetFullPath(m_CurrentFolder).TrimEnd(Path.DirectorySeparatorChar);
                m_Breadcrumb.text = string.Equals(root, cur, StringComparison.OrdinalIgnoreCase)
                    ? "Videos/"
                    : "Videos/" + cur.Substring(Mathf.Min(cur.Length, root.Length)).TrimStart(Path.DirectorySeparatorChar) + "/";
            }
            if (status != null && m_Status != null)
                m_Status.text = status;
            RefreshList();
        }

        void RefreshList()
        {
            int pages = Mathf.Max(1, (m_ItemPaths.Count + k_RowsPerPage - 1) / k_RowsPerPage);
            m_Page = Mathf.Clamp(m_Page, 0, pages - 1);
            if (m_PageText != null) m_PageText.text = $"{m_Page + 1}/{pages}";
            if (m_PrevBtn != null) m_PrevBtn.Interactable = m_Page > 0;
            if (m_NextBtn != null) m_NextBtn.Interactable = m_Page < pages - 1;

            for (int i = 0; i < k_RowsPerPage; i++)
            {
                int idx = m_Page * k_RowsPerPage + i;
                var btn = m_RowBtns[i];
                bool has = idx < m_ItemPaths.Count;
                btn.gameObject.SetActive(has);
                if (!has) continue;
                string p = m_ItemPaths[idx];
                bool isFolder = m_ItemIsFolder[idx];
                string label = Path.GetFileName(p);
                if (isFolder)
                {
                    bool locked = VideoLibrary.IsFolderLocked(p);
                    btn.Text = locked ? $"[Locked] {label}/" : $"{label}/";
                    btn.Icon = "folder_open";
                }
                else
                {
                    btn.Text = label;
                    btn.Icon = "movie";
                }
                btn.Selected = string.Equals(p, m_SelectedPath, StringComparison.OrdinalIgnoreCase);
            }
            if (m_MoveBtn != null)
            {
                m_MoveBtn.Text = m_MoveSourceFile != null ? "Drop Here" : "Move";
                m_MoveBtn.Selected = m_MoveSourceFile != null;
            }
            if (m_LockBtn != null)
            {
                bool isSelLocked = m_SelectedIsFolder && !string.IsNullOrEmpty(m_SelectedPath) && VideoLibrary.IsFolderLocked(m_SelectedPath);
                m_LockBtn.Text = isSelLocked ? "Unlock" : "Lock";
            }
            if (m_DeleteBtn != null && Time.unscaledTime > m_DeleteConfirmUntil)
                m_DeleteBtn.Text = "Delete";
        }

        void OnRowClicked(int rowIdx)
        {
            int idx = m_Page * k_RowsPerPage + rowIdx;
            if (idx < 0 || idx >= m_ItemPaths.Count)
                return;
            string p = m_ItemPaths[idx];
            bool isFolder = m_ItemIsFolder[idx];

            // Second click on already-selected folder opens it.
            if (isFolder && string.Equals(p, m_SelectedPath, StringComparison.OrdinalIgnoreCase))
            {
                if (!VideoLibrary.IsFolderUnlocked(p))
                {
                    BeginKeyboard(KeyboardAction.UnlockPassword, p, "", secure: true);
                    return;
                }
                m_CurrentFolder = p;
                m_SelectedPath = null;
                m_Page = 0;
                Reload($"Opened {Path.GetFileName(p)}/");
                return;
            }

            m_SelectedPath = p;
            m_SelectedIsFolder = isFolder;
            m_DeleteConfirmUntil = 0f;
            if (m_Status != null)
                m_Status.text = isFolder
                    ? $"Selected folder '{Path.GetFileName(p)}' (tap again to open)"
                    : $"Selected '{Path.GetFileName(p)}'";
            RefreshList();
        }

        void GoUpFolder()
        {
            string root = Path.GetFullPath(VideoLibrary.VideoFolder).TrimEnd(Path.DirectorySeparatorChar);
            string cur = Path.GetFullPath(m_CurrentFolder).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(root, cur, StringComparison.OrdinalIgnoreCase))
                return;
            m_CurrentFolder = Path.GetDirectoryName(cur) ?? VideoLibrary.VideoFolder;
            m_SelectedPath = null;
            m_Page = 0;
            Reload("Moved up");
        }

        void OnRenameClicked()
        {
            if (string.IsNullOrEmpty(m_SelectedPath))
            {
                if (m_Status != null) m_Status.text = "Select a file or folder first";
                return;
            }
            string initial = m_SelectedIsFolder ? Path.GetFileName(m_SelectedPath) : Path.GetFileNameWithoutExtension(m_SelectedPath);
            BeginKeyboard(KeyboardAction.Rename, m_SelectedPath, initial);
        }

        void OnMoveClicked()
        {
            if (m_MoveSourceFile == null)
            {
                if (string.IsNullOrEmpty(m_SelectedPath) || m_SelectedIsFolder)
                {
                    if (m_Status != null) m_Status.text = "Select a video file to move";
                    return;
                }
                m_MoveSourceFile = m_SelectedPath;
                if (m_Status != null) m_Status.text = $"Open destination folder, then tap Drop Here";
                RefreshList();
                return;
            }
            string dest = m_CurrentFolder;
            if (m_SelectedIsFolder && !string.IsNullOrEmpty(m_SelectedPath))
                dest = m_SelectedPath;
            if (!VideoLibrary.IsFolderUnlocked(dest))
            {
                if (m_Status != null) m_Status.text = "Unlock that folder before moving files in";
                return;
            }
            if (VideoLibrary.MoveFileToFolder(m_MoveSourceFile, dest, out var moved, out var err))
            {
                m_MoveSourceFile = null;
                m_SelectedPath = moved;
                Reload($"Moved to {Path.GetFileName(dest)}/");
                OnLibraryChanged?.Invoke();
            }
            else
            {
                if (m_Status != null) m_Status.text = err ?? "Move failed";
            }
        }

        void OnLockClicked()
        {
            if (string.IsNullOrEmpty(m_SelectedPath) || !m_SelectedIsFolder)
            {
                if (m_Status != null) m_Status.text = "Select a folder to lock/unlock";
                return;
            }
            if (VideoLibrary.IsFolderLocked(m_SelectedPath))
            {
                // Empty password clears lock after entering existing password? Keep simple: verify unlock first, or remove.
                if (VideoLibrary.IsFolderUnlocked(m_SelectedPath))
                {
                    if (Time.unscaledTime > m_UnlockConfirmUntil)
                    {
                        m_UnlockConfirmUntil = Time.unscaledTime + 4f;
                        if (m_LockBtn != null) m_LockBtn.Text = "Confirm?";
                        if (m_Status != null) m_Status.text = $"Tap Confirm? to remove password from {Path.GetFileName(m_SelectedPath)}";
                        return;
                    }
                    m_UnlockConfirmUntil = 0f;
                    VideoLibrary.SetFolderPassword(m_SelectedPath, "");
                    Reload($"Removed password from {Path.GetFileName(m_SelectedPath)}");
                    OnLibraryChanged?.Invoke();
                }
                else
                {
                    BeginKeyboard(KeyboardAction.UnlockPassword, m_SelectedPath, "", secure: true);
                }
            }
            else
            {
                BeginKeyboard(KeyboardAction.SetPassword, m_SelectedPath, "", secure: true);
            }
        }

        void OnDeleteClicked()
        {
            if (string.IsNullOrEmpty(m_SelectedPath))
            {
                if (m_Status != null) m_Status.text = "Select an item to delete";
                return;
            }
            if (Time.unscaledTime > m_DeleteConfirmUntil)
            {
                m_DeleteConfirmUntil = Time.unscaledTime + 4f;
                if (m_DeleteBtn != null) m_DeleteBtn.Text = "Confirm?";
                if (m_Status != null) m_Status.text = $"Tap Confirm? to delete {Path.GetFileName(m_SelectedPath)}";
                return;
            }
            if (VideoLibrary.DeleteItem(m_SelectedPath, out var err))
            {
                string deleted = Path.GetFileName(m_SelectedPath);
                m_SelectedPath = null;
                m_DeleteConfirmUntil = 0f;
                Reload($"Deleted {deleted}");
                OnLibraryChanged?.Invoke();
            }
            else
            {
                if (m_Status != null) m_Status.text = err ?? "Delete failed";
            }
        }

        void BeginKeyboard(KeyboardAction action, string targetPath, string initial, bool secure = false)
        {
            CloseKeyboard();
            m_PendingAction = action;
            m_PendingTargetPath = targetPath;
            var rig = FindFirstObjectByType<CardboardXR.Stereo.StereoRig>();
            if (rig != null && !m_HasSavedMono)
            {
                m_SavedMono = rig.IsMono;
                m_HasSavedMono = true;
                rig.SetMono(true);
            }
            m_Keyboard = TouchScreenKeyboard.Open(initial, TouchScreenKeyboardType.Default, false, false, secure);
        }

        void CloseKeyboard()
        {
            if (m_Keyboard != null)
            {
                m_Keyboard.active = false;
                m_Keyboard = null;
            }
            if (m_HasSavedMono)
            {
                var rig = FindFirstObjectByType<CardboardXR.Stereo.StereoRig>();
                if (rig != null) rig.SetMono(m_SavedMono);
                m_HasSavedMono = false;
            }
            m_PendingAction = KeyboardAction.None;
        }

        void Update()
        {
            if (m_Keyboard == null)
                return;
            if (m_Keyboard.status == TouchScreenKeyboard.Status.Done)
            {
                string text = m_Keyboard.text;
                var action = m_PendingAction;
                var target = m_PendingTargetPath;
                CloseKeyboard();
                HandleKeyboardSubmit(action, target, text);
            }
            else if (m_Keyboard.status == TouchScreenKeyboard.Status.Canceled || m_Keyboard.status == TouchScreenKeyboard.Status.LostFocus)
            {
                CloseKeyboard();
            }
        }

        void HandleKeyboardSubmit(KeyboardAction action, string target, string text)
        {
            switch (action)
            {
                case KeyboardAction.NewFolder:
                    if (VideoLibrary.CreateFolder(target, text, out var created, out var err))
                    {
                        m_SelectedPath = created;
                        m_SelectedIsFolder = true;
                        Reload($"Created {Path.GetFileName(created)}/");
                        OnLibraryChanged?.Invoke();
                    }
                    else if (m_Status != null) m_Status.text = err;
                    break;
                case KeyboardAction.Rename:
                    if (VideoLibrary.RenameItem(target, text, out var renamed, out var rErr))
                    {
                        m_SelectedPath = renamed;
                        Reload($"Renamed to {Path.GetFileName(renamed)}");
                        OnLibraryChanged?.Invoke();
                    }
                    else if (m_Status != null) m_Status.text = rErr;
                    break;
                case KeyboardAction.SetPassword:
                    if (!string.IsNullOrEmpty(text))
                    {
                        VideoLibrary.SetFolderPassword(target, text);
                        Reload($"Locked {Path.GetFileName(target)}/");
                        OnLibraryChanged?.Invoke();
                    }
                    break;
                case KeyboardAction.UnlockPassword:
                    if (VideoLibrary.TryUnlockFolder(target, text))
                    {
                        m_CurrentFolder = target;
                        m_SelectedPath = null;
                        Reload($"Unlocked {Path.GetFileName(target)}/");
                        OnLibraryChanged?.Invoke();
                    }
                    else if (m_Status != null) m_Status.text = "Incorrect password";
                    break;
            }
        }
    }
}
