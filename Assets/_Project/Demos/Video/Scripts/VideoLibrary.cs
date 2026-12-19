using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace CardboardXR.Demos.Video
{
    // One video or subfolder the player can show.
    public class VideoEntry
    {
        public string Title;
        public VideoFormat Format;
        public string Url;
        public string DriveId;
        public string Status;
        public bool IsFolder;
        public bool IsLocked;
        public string FolderPath;

        public bool NeedsDownload => !IsFolder && Url == null && DriveId != null;
    }

    // Shared VideoLibrary used by both Flat Viewer and 360 Viewer.
    // Supports subfolders, creating/renaming/moving/deleting items, and salted SHA-256
    // folder password protection stored in Videos/.folder_meta.json (never plaintext).
    public static class VideoLibrary
    {
        public const string ListFileName = "videos.txt";
        public const string MetaFileName = ".folder_meta.json";
        static readonly string[] k_Extensions = { ".mp4", ".mov", ".m4v", ".webm" };

        static readonly HashSet<string> s_UnlockedFolders = new(StringComparer.OrdinalIgnoreCase);

        public static string VideoFolder => Path.Combine(Application.persistentDataPath, "Videos");
        public static string CacheFolder => Path.Combine(Application.temporaryCachePath, "DriveVideos");

        [Serializable]
        class FolderLockRecord
        {
            public string relPath;
            public string salt;
            public string sha256;
        }

        [Serializable]
        class FolderMetaStore
        {
            public List<FolderLockRecord> locks = new();
        }

        static string MetaFilePath => Path.Combine(VideoFolder, MetaFileName);

        static string NormalizeRel(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath))
                return "";
            var root = Path.GetFullPath(VideoFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(root, full, StringComparison.OrdinalIgnoreCase))
                return "";
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return "";
            return full.Substring(root.Length + 1).Replace('\\', '/');
        }

        static FolderMetaStore LoadMeta()
        {
            try
            {
                if (File.Exists(MetaFilePath))
                {
                    var json = File.ReadAllText(MetaFilePath, Encoding.UTF8);
                    var store = JsonUtility.FromJson<FolderMetaStore>(json);
                    if (store != null && store.locks != null)
                        return store;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Video] Couldn't read folder metadata: {e.Message}");
            }
            return new FolderMetaStore();
        }

        static void SaveMeta(FolderMetaStore store)
        {
            try
            {
                Directory.CreateDirectory(VideoFolder);
                var json = JsonUtility.ToJson(store, true);
                File.WriteAllText(MetaFilePath, json, Encoding.UTF8);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Video] Couldn't save folder metadata: {e.Message}");
            }
        }

        static string ComputeHash(string salt, string password)
        {
            using var sha = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes($"{salt}:{password}");
            var hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static bool IsFolderLocked(string folderPath)
        {
            var rel = NormalizeRel(folderPath);
            if (rel.Length == 0)
                return false;
            var store = LoadMeta();
            return store.locks.Exists(l => string.Equals(l.relPath, rel, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsFolderUnlocked(string folderPath)
        {
            var rel = NormalizeRel(folderPath);
            if (rel.Length == 0)
                return true;
            return !IsFolderLocked(folderPath) || s_UnlockedFolders.Contains(rel);
        }

        public static bool SetFolderPassword(string folderPath, string password)
        {
            var rel = NormalizeRel(folderPath);
            if (rel.Length == 0)
                return false;
            var store = LoadMeta();
            store.locks.RemoveAll(l => string.Equals(l.relPath, rel, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(password))
            {
                var saltBytes = new byte[12];
                using var rng = RandomNumberGenerator.Create();
                rng.GetBytes(saltBytes);
                var salt = Convert.ToBase64String(saltBytes);
                store.locks.Add(new FolderLockRecord
                {
                    relPath = rel,
                    salt = salt,
                    sha256 = ComputeHash(salt, password),
                });
                s_UnlockedFolders.Remove(rel);
            }
            else
            {
                s_UnlockedFolders.Add(rel);
            }
            SaveMeta(store);
            return true;
        }

        public static bool TryUnlockFolder(string folderPath, string password)
        {
            var rel = NormalizeRel(folderPath);
            if (rel.Length == 0)
                return true;
            var store = LoadMeta();
            var rec = store.locks.Find(l => string.Equals(l.relPath, rel, StringComparison.OrdinalIgnoreCase));
            if (rec == null)
                return true;
            if (string.Equals(rec.sha256, ComputeHash(rec.salt, password ?? ""), StringComparison.OrdinalIgnoreCase))
            {
                s_UnlockedFolders.Add(rel);
                return true;
            }
            return false;
        }

        public static void LockSessionFolders() => s_UnlockedFolders.Clear();

        public static string SanitizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Trim());
            for (var i = 0; i < sb.Length; i++)
            {
                if (Array.IndexOf(invalid, sb[i]) >= 0 || sb[i] == '/' || sb[i] == '\\')
                    sb[i] = '_';
            }
            return sb.ToString().Trim().Trim('.');
        }

        public static List<string> ListSubfolders(string parentFolder)
        {
            var result = new List<string>();
            try
            {
                var dir = string.IsNullOrEmpty(parentFolder) ? VideoFolder : parentFolder;
                Directory.CreateDirectory(dir);
                var dirs = new List<string>(Directory.GetDirectories(dir));
                dirs.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirs)
                {
                    var leaf = Path.GetFileName(d);
                    if (string.IsNullOrEmpty(leaf) || leaf.StartsWith("."))
                        continue;
                    result.Add(d);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"[Video] Couldn't list folders: {e.Message}");
            }
            return result;
        }

        public static bool CreateFolder(string parentFolder, string folderName, out string createdPath, out string error)
        {
            createdPath = null;
            error = null;
            var clean = SanitizeName(folderName);
            if (clean.Length == 0)
            {
                error = "Enter a valid folder name.";
                return false;
            }
            try
            {
                var dir = string.IsNullOrEmpty(parentFolder) ? VideoFolder : parentFolder;
                Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, clean);
                if (Directory.Exists(target))
                {
                    error = "Folder already exists.";
                    return false;
                }
                Directory.CreateDirectory(target);
                createdPath = target;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        public static bool RenameItem(string path, string newName, out string newPath, out string error)
        {
            newPath = null;
            error = null;
            var clean = SanitizeName(newName);
            if (clean.Length == 0)
            {
                error = "Enter a valid name.";
                return false;
            }
            try
            {
                if (Directory.Exists(path))
                {
                    var parent = Path.GetDirectoryName(path);
                    newPath = Path.Combine(parent ?? VideoFolder, clean);
                    if (string.Equals(path, newPath, StringComparison.Ordinal))
                        return true;
                    if (Directory.Exists(newPath))
                    {
                        error = "A folder with that name already exists.";
                        return false;
                    }
                    var oldRel = NormalizeRel(path);
                    Directory.Move(path, newPath);
                    var newRel = NormalizeRel(newPath);
                    var store = LoadMeta();
                    bool changed = false;
                    foreach (var l in store.locks)
                    {
                        if (string.Equals(l.relPath, oldRel, StringComparison.OrdinalIgnoreCase))
                        {
                            l.relPath = newRel;
                            changed = true;
                        }
                        else if (l.relPath.StartsWith(oldRel + "/", StringComparison.OrdinalIgnoreCase))
                        {
                            l.relPath = newRel + l.relPath.Substring(oldRel.Length);
                            changed = true;
                        }
                    }
                    if (changed) SaveMeta(store);
                    if (s_UnlockedFolders.Remove(oldRel))
                        s_UnlockedFolders.Add(newRel);
                    return true;
                }
                if (File.Exists(path))
                {
                    var dir = Path.GetDirectoryName(path);
                    var ext = Path.GetExtension(path);
                    var targetName = clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? clean : clean + ext;
                    newPath = Path.Combine(dir ?? VideoFolder, targetName);
                    if (string.Equals(path, newPath, StringComparison.Ordinal))
                        return true;
                    if (File.Exists(newPath))
                    {
                        error = "A file with that name already exists.";
                        return false;
                    }
                    File.Move(path, newPath);
                    return true;
                }
                error = "Item not found.";
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        public static bool MoveFileToFolder(string filePath, string destFolder, out string movedPath, out string error)
        {
            movedPath = null;
            error = null;
            try
            {
                if (!File.Exists(filePath))
                {
                    error = "File not found.";
                    return false;
                }
                Directory.CreateDirectory(destFolder);
                var name = Path.GetFileName(filePath);
                movedPath = Path.Combine(destFolder, name);
                if (string.Equals(Path.GetFullPath(filePath), Path.GetFullPath(movedPath), StringComparison.OrdinalIgnoreCase))
                    return true;
                if (File.Exists(movedPath))
                {
                    error = "A file with that name is already in that folder.";
                    return false;
                }
                File.Move(filePath, movedPath);
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        public static bool DeleteItem(string path, out string error)
        {
            error = null;
            try
            {
                if (Directory.Exists(path))
                {
                    var rel = NormalizeRel(path);
                    Directory.Delete(path, recursive: true);
                    var store = LoadMeta();
                    int removed = store.locks.RemoveAll(l =>
                        string.Equals(l.relPath, rel, StringComparison.OrdinalIgnoreCase) ||
                        l.relPath.StartsWith(rel + "/", StringComparison.OrdinalIgnoreCase));
                    if (removed > 0) SaveMeta(store);
                    s_UnlockedFolders.Remove(rel);
                    return true;
                }
                if (File.Exists(path))
                {
                    File.Delete(path);
                    return true;
                }
                error = "Item not found.";
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        // Backwards-compatible overload for VideoDemo & existing callers.
        public static List<VideoEntry> Find(IEnumerable<string> placeholders, out int count) =>
            FindInFolder(VideoFolder, placeholders, out count);

        public static List<VideoEntry> FindInFolder(string folder, IEnumerable<string> placeholders, out int count)
        {
            var entries = new List<VideoEntry>();
            count = 0;
            bool isRoot = string.IsNullOrEmpty(folder) ||
                          string.Equals(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                        Path.GetFullPath(VideoFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                        StringComparison.OrdinalIgnoreCase);
            var activeFolder = isRoot ? VideoFolder : folder;

            // Bundled videos appear at root level only.
            if (isRoot)
            {
                var bundled = OrderBundled(StreamingAssetsFiles(), placeholders);
                count = bundled.Count;
                foreach (var name in bundled)
                {
                    entries.Add(new VideoEntry
                    {
                        Title = Path.GetFileNameWithoutExtension(name),
                        Format = VideoFormat.FromFileName(name),
                        Url = Path.Combine(Application.streamingAssetsPath, name),
                    });
                }
            }

            try
            {
                Directory.CreateDirectory(activeFolder);
                if (!isRoot && !IsFolderUnlocked(activeFolder))
                    return entries;

                // List subfolders first (both Flat Viewer and 360 Viewer show them cleanly).
                foreach (var sub in ListSubfolders(activeFolder))
                {
                    bool locked = IsFolderLocked(sub);
                    bool unlocked = IsFolderUnlocked(sub);
                    entries.Add(new VideoEntry
                    {
                        Title = Path.GetFileName(sub),
                        IsFolder = true,
                        IsLocked = locked && !unlocked,
                        FolderPath = sub,
                        Status = locked ? (unlocked ? "Unlocked folder" : "Locked folder") : "Folder",
                    });
                }

                var files = new List<string>(Directory.GetFiles(activeFolder));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var leaf = Path.GetFileName(file);
                    if (leaf.StartsWith(".") || !IsVideo(file))
                        continue;
                    entries.Add(new VideoEntry
                    {
                        Title = Path.GetFileNameWithoutExtension(file),
                        Format = VideoFormat.FromFileName(file),
                        Url = file,
                    });
                }

                if (isRoot)
                {
                    var list = Path.Combine(VideoFolder, ListFileName);
                    if (File.Exists(list))
                        entries.AddRange(ParseList(File.ReadAllLines(list)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"[Video] Couldn't read {activeFolder}: {e.Message}");
            }
            return entries;
        }

        static bool IsVideo(string path) => Array.IndexOf(k_Extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

        public static List<string> OrderBundled(IEnumerable<string> present, IEnumerable<string> placeholders)
        {
            var own = new List<string>();
            foreach (var name in present)
            {
                if (IsVideo(name))
                    own.Add(name);
            }
            var found = new List<string>();
            foreach (var name in placeholders)
            {
                var index = own.FindIndex(file => string.Equals(file, name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    continue;
                found.Add(own[index]);
                own.RemoveAt(index);
            }
            own.Sort(StringComparer.OrdinalIgnoreCase);
            own.AddRange(found);
            return own;
        }

        static IEnumerable<string> StreamingAssetsFiles()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                using var assets = activity.Call<AndroidJavaObject>("getAssets");
                return assets.Call<string[]>("list", "") ?? Array.Empty<string>();
            }
            catch (AndroidJavaException e)
            {
                Debug.LogWarning($"[Video] Couldn't list the bundled videos: {e.Message}");
                return Array.Empty<string>();
            }
#else
            var folder = Application.streamingAssetsPath;
            if (!Directory.Exists(folder))
                return Array.Empty<string>();
            var names = new List<string>();
            foreach (var file in Directory.GetFiles(folder))
                names.Add(Path.GetFileName(file));
            return names;
#endif
        }

        public static List<VideoEntry> ParseList(IEnumerable<string> lines)
        {
            var entries = new List<VideoEntry>();
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;
                var space = line.IndexOfAny(new[] { ' ', '\t' });
                var link = space < 0 ? line : line.Substring(0, space);
                var name = space < 0 ? null : line.Substring(space + 1).Trim();
                if (!DriveLink.TryGetFileId(link, out var id))
                {
                    Debug.LogWarning($"[Video] Not a Google Drive link, skipped: {link}");
                    continue;
                }

                var cached = CachedFile(id);
                var fileName = name ?? (cached != null ? Path.GetFileName(cached) : null);
                entries.Add(new VideoEntry
                {
                    Title = fileName != null ? Path.GetFileNameWithoutExtension(fileName) : $"Drive video {id.Substring(0, 6)}",
                    Format = VideoFormat.FromFileName(fileName),
                    Url = cached,
                    DriveId = id,
                });
            }
            return entries;
        }

        public static string CachedFile(string id)
        {
            var folder = Path.Combine(CacheFolder, id);
            if (!Directory.Exists(folder))
                return null;
            var files = Directory.GetFiles(folder);
            return files.Length > 0 ? files[0] : null;
        }
    }
}
