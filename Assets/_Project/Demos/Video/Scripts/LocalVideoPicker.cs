using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CardboardXR.Demos.Video
{
    // Picks a local video from iOS Files (UIDocumentPickerViewController) or desktop Editor
    // and copies it into VideoLibrary.VideoFolder for the 360/180 player.
    public class LocalVideoPicker : MonoBehaviour
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern bool PcVrPickLocalVideo(string destFolder, string callbackObj, string callbackMethod);
#else
        static bool PcVrPickLocalVideo(string destFolder, string callbackObj, string callbackMethod) => false;
#endif

        static readonly string[] k_AllowedExtensions = { ".mp4", ".mov", ".m4v", ".webm" };
        Action<string> m_OnComplete;

        public void Pick(Action<string> onComplete)
        {
            if (m_OnComplete != null)
            {
                onComplete?.Invoke(null);
                return;
            }
            m_OnComplete = onComplete;
#if UNITY_EDITOR
            var path = UnityEditor.EditorUtility.OpenFilePanel("Select 360/180 Video", "", "mp4,mov,m4v,webm");
            var imported = string.IsNullOrEmpty(path) ? null : ImportVideoFile(path, VideoLibrary.VideoFolder);
            m_OnComplete?.Invoke(imported);
            m_OnComplete = null;
#elif UNITY_IOS
            if (!PcVrPickLocalVideo(VideoLibrary.VideoFolder, gameObject.name, nameof(OnNativeVideoPicked)))
            {
                m_OnComplete?.Invoke(null);
                m_OnComplete = null;
            }
#else
            Debug.LogWarning("[Video] Local file picker is supported on iOS and Unity Editor.");
            m_OnComplete?.Invoke(null);
            m_OnComplete = null;
#endif
        }

        void OnNativeVideoPicked(string copiedPath)
        {
            var cb = m_OnComplete;
            m_OnComplete = null;
            cb?.Invoke(string.IsNullOrEmpty(copiedPath) ? null : copiedPath);
        }

        public static string ImportVideoFile(string sourcePath, string destFolder)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(destFolder))
                return null;
            if (!File.Exists(sourcePath))
                return null;
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (Array.IndexOf(k_AllowedExtensions, ext) < 0)
                return null;

            Directory.CreateDirectory(destFolder);
            var fileName = Path.GetFileName(sourcePath);
            var stem = Path.GetFileNameWithoutExtension(sourcePath);
            var destPath = Path.Combine(destFolder, fileName);
            var suffix = 1;
            while (File.Exists(destPath))
                destPath = Path.Combine(destFolder, $"{stem}_{suffix++}{ext}");

            File.Copy(sourcePath, destPath);
            return destPath;
        }
    }
}
