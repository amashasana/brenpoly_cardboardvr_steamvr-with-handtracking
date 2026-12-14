using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Demos.PcVr
{
    // Receives H.264 stereo SBS video on UDP 9945 via iOS VideoToolbox (PcVrVideoDecoder.mm)
    // and renders left/right halves exclusively to LeftEyeOnlyLayer / RightEyeOnlyLayer.
    public sealed class PcVrVideoReceiver : IDisposable
    {
        public const int DefaultVideoPort = 9945;
        public const uint VideoMagic = 0x50435632; // "PCV2"
        public const int VideoHeaderBytes = 16;
        public const int MaxChunkPayload = 1150;
        public const int MaxChunksPerFrame = 512;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern bool PcVrVideoStart(int port, string allowedPcIp);
        [DllImport("__Internal")] static extern void PcVrVideoStop();
        [DllImport("__Internal")] static extern int PcVrVideoCopyLatestFrame(byte[] outBgra, int maxBytes, out int outWidth, out int outHeight);
        [DllImport("__Internal")] static extern int PcVrVideoGetFps();
#else
        static bool PcVrVideoStart(int port, string allowedPcIp) => false;
        static void PcVrVideoStop() {}
        static int PcVrVideoCopyLatestFrame(byte[] outBgra, int maxBytes, out int outWidth, out int outHeight)
        {
            outWidth = 0;
            outHeight = 0;
            return 0;
        }
        static int PcVrVideoGetFps() => 0;
#endif

        byte[] m_Buffer = new byte[1280 * 640 * 4];
        IntPtr m_LastExternalMetalTex = IntPtr.Zero;
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern IntPtr PcVrVideoGetLatestMetalTexture(out int w, out int h);
#else
        static IntPtr PcVrVideoGetLatestMetalTexture(out int w, out int h) { w = 0; h = 0; return IntPtr.Zero; }
#endif
        public IntPtr ActiveExternalMetalTexture => m_LastExternalMetalTex;
        Texture2D m_Texture;
        GameObject m_LeftQuad;
        GameObject m_RightQuad;
        Material m_LeftMat;
        Material m_RightMat;
        bool m_Running;

        public bool IsRunning => m_Running;
        public bool HasFrame { get; private set; }
        public int VideoFps => m_Running ? PcVrVideoGetFps() : 0;

        // Top-down BGRA VideoToolbox output requires vertical UV flip (scale.y = -1, offset.y = 1)
        public static void CreateEyeUvParams(bool isRightEye, out Vector2 scale, out Vector2 offset)
        {
            scale = new Vector2(0.5f, -1f);
            offset = new Vector2(isRightEye ? 0.5f : 0f, 1f);
        }

        public static bool TryParseVideoChunkHeader(ReadOnlySpan<byte> src, out uint frameId, out ushort chunkIndex,
            out ushort chunkCount, out ushort payloadBytes, out byte flags)
        {
            frameId = 0;
            chunkIndex = 0;
            chunkCount = 0;
            payloadBytes = 0;
            flags = 0;
            if (src.Length < VideoHeaderBytes)
                return false;

            var magic = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(0, 4));
            if (magic != VideoMagic)
                return false;

            frameId = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(4, 4));
            chunkIndex = BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(8, 2));
            chunkCount = BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(10, 2));
            payloadBytes = BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(12, 2));
            flags = src[14];

            if (chunkCount == 0 || chunkCount > MaxChunksPerFrame || chunkIndex >= chunkCount)
                return false;
            if (payloadBytes == 0 || payloadBytes > MaxChunkPayload)
                return false;
            return src.Length >= VideoHeaderBytes + payloadBytes;
        }

        public bool Start(Transform headTransform, int port = DefaultVideoPort, string allowedPcIp = null)
        {
            Stop();
            BuildStereoQuads(headTransform);
            m_Running = PcVrVideoStart(port, allowedPcIp ?? "");
            HasFrame = false;
            return m_Running;
        }

        public void Update()
        {
            if (!m_Running)
                return;

            int bytes = PcVrVideoCopyLatestFrame(m_Buffer, m_Buffer.Length, out int w, out int h);
            if (bytes < 0)
            {
                m_Buffer = new byte[-bytes];
                bytes = PcVrVideoCopyLatestFrame(m_Buffer, m_Buffer.Length, out w, out h);
            }
            if (bytes <= 0 || w <= 0 || h <= 0)
                return;

            if (m_Texture == null || m_Texture.width != w || m_Texture.height != h)
            {
                if (m_Texture != null) UnityEngine.Object.Destroy(m_Texture);
                m_Texture = new Texture2D(w, h, TextureFormat.BGRA32, false, false);
                m_Texture.wrapMode = TextureWrapMode.Clamp;
                m_Texture.filterMode = FilterMode.Bilinear;
                if (m_LeftMat != null) m_LeftMat.mainTexture = m_Texture;
                if (m_RightMat != null) m_RightMat.mainTexture = m_Texture;
                var eyeAspect = (w * 0.5f) / h;
                var quadScale = new Vector3(6f * eyeAspect, 6f, 1f);
                if (m_LeftQuad != null) m_LeftQuad.transform.localScale = quadScale;
                if (m_RightQuad != null) m_RightQuad.transform.localScale = quadScale;
            }

            m_Texture.LoadRawTextureData(m_Buffer);
            m_Texture.Apply(false, false);
            HasFrame = true;
            SetQuadsVisible(true);
        }

        public void Stop()
        {
            if (m_Running)
            {
                PcVrVideoStop();
                m_Running = false;
            }
            HasFrame = false;
            SetQuadsVisible(false);
        }

        public void Dispose()
        {
            Stop();
            if (m_LeftQuad != null) UnityEngine.Object.Destroy(m_LeftQuad);
            if (m_RightQuad != null) UnityEngine.Object.Destroy(m_RightQuad);
            if (m_LeftMat != null) UnityEngine.Object.Destroy(m_LeftMat);
            if (m_RightMat != null) UnityEngine.Object.Destroy(m_RightMat);
            if (m_Texture != null) UnityEngine.Object.Destroy(m_Texture);
            m_LeftQuad = null;
            m_RightQuad = null;
            m_LeftMat = null;
            m_RightMat = null;
            m_Texture = null;
        }

        void BuildStereoQuads(Transform head)
        {
            if (head == null || m_LeftQuad != null)
                return;

            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            if (shader == null)
                return;

            CreateEyeUvParams(false, out var lScale, out var lOff);
            CreateEyeUvParams(true, out var rScale, out var rOff);
            m_LeftMat = new Material(shader) { mainTextureScale = lScale, mainTextureOffset = lOff };
            m_RightMat = new Material(shader) { mainTextureScale = rScale, mainTextureOffset = rOff };

            m_LeftQuad = CreateEyeQuad("PcVr Left Eye", head, StereoRig.LeftEyeOnlyLayer, m_LeftMat);
            m_RightQuad = CreateEyeQuad("PcVr Right Eye", head, StereoRig.RightEyeOnlyLayer, m_RightMat);
            SetQuadsVisible(false);
        }

        static GameObject CreateEyeQuad(string name, Transform head, int layer, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = layer;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            go.transform.SetParent(head, false);
            go.transform.localPosition = new Vector3(0f, 0f, 3.0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(6f, 6f, 1f);
            var rend = go.GetComponent<Renderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            rend.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            rend.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go;
        }

        void SetQuadsVisible(bool visible)
        {
            if (m_LeftQuad != null) m_LeftQuad.SetActive(visible);
            if (m_RightQuad != null) m_RightQuad.SetActive(visible);
        }
    }
}
