using System;
using CardboardXR.Demos.Video;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CardboardXR.Demos.FlatViewer
{
    public enum FlatBackground
    {
        Void = 0,
        Cinema = 1,
        NightSky = 2,
        Sunset = 3,
        Passthrough = 4,
    }

    /// <summary>
    /// Floating 16:9 (aspect-preserving) cinema screen with gaze-driven move, pinch/button resize,
    /// optional stereo SBS/TB support, and switchable low-overhead backgrounds.
    /// </summary>
    public class FlatScreen : MonoBehaviour
    {
        public const float k_DefaultDistance = 3.5f;
        public const float k_DefaultHeightMeters = 1.65f;
        public const float k_MinScale = 0.5f;
        public const float k_MaxScale = 2.8f;
        public const float k_DomeRadius = 18f;

        [SerializeField] Material m_ScreenMaterial;

        readonly GameObject[] m_Eyes = new GameObject[2];
        readonly Material[] m_EyeMaterials = new Material[2];
        GameObject m_ScreenRoot;
        GameObject m_Frame;
        GameObject m_Dome;
        Mesh m_DomeMesh;
        Material m_DomeMaterial;
        Texture2D m_DomeTexture;
        GameObject m_ClickBackdrop;

        float m_Aspect = 16f / 9f;
        float m_Scale = 1.0f;
        float m_YawDeg;
        float m_PitchDeg;
        bool m_Moving;
        FlatBackground m_Background = FlatBackground.Cinema;

        public event Action ScreenClicked;

        public float Scale => m_Scale;
        public bool IsMoving => m_Moving;
        public FlatBackground Background => m_Background;

        void Awake()
        {
            var unlit = m_ScreenMaterial != null ? m_ScreenMaterial.shader
                : (Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture"));
            if (unlit == null)
            {
                Debug.LogError("[FlatViewer] Unlit shader not found. Assign m_ScreenMaterial via FlatViewerSetup.");
                return;
            }

            m_ScreenRoot = new GameObject("Flat Screen Root");
            m_ScreenRoot.transform.SetParent(transform, false);

            // Subtle dark bezel behind the video quad for crisp cinema contrast.
            m_Frame = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_Frame.name = "Screen Frame";
            m_Frame.transform.SetParent(m_ScreenRoot.transform, false);
            m_Frame.transform.localPosition = new Vector3(0f, 0f, 0.01f);
            var frameCol = m_Frame.GetComponent<Collider>();
            if (frameCol != null) Destroy(frameCol);
            var frameMat = new Material(unlit) { name = "Flat Screen Frame" };
            frameMat.color = new Color(0.06f, 0.06f, 0.08f, 1f);
            m_Frame.GetComponent<Renderer>().sharedMaterial = frameMat;
            m_Frame.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Frame.GetComponent<Renderer>().receiveShadows = false;

            for (int eye = 0; eye < 2; eye++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = eye == 0 ? "Left Eye Quad" : "Right Eye Quad";
                go.transform.SetParent(m_ScreenRoot.transform, false);
                var rend = go.GetComponent<Renderer>();
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                m_EyeMaterials[eye] = new Material(unlit) { name = $"Flat Video {go.name}" };
                rend.sharedMaterial = m_EyeMaterials[eye];
                if (eye == 0)
                {
                    go.AddComponent<ClickRelay>().Clicked += () => ScreenClicked?.Invoke();
                }
                else
                {
                    var col = go.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                }
                go.SetActive(false);
                m_Eyes[eye] = go;
            }

            // Full inward dome for selectable backgrounds (Void, Cinema, Night Sky, Sunset).
            m_DomeMesh = BuildInwardSphere(k_DomeRadius, 24, 48);
            m_Dome = new GameObject("Background Dome");
            m_Dome.transform.SetParent(transform, false);
            m_Dome.AddComponent<MeshFilter>().sharedMesh = m_DomeMesh;
            m_DomeMaterial = new Material(unlit) { name = "Flat Background Dome" };
            var domeRend = m_Dome.AddComponent<MeshRenderer>();
            domeRend.sharedMaterial = m_DomeMaterial;
            domeRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            domeRend.receiveShadows = false;

            // Invisible click surface behind everything so pinching the sky toggles controls too.
            m_ClickBackdrop = new GameObject("Backdrop Click Surface");
            m_ClickBackdrop.transform.SetParent(transform, false);
            m_ClickBackdrop.AddComponent<MeshCollider>().sharedMesh = m_DomeMesh;
            m_ClickBackdrop.AddComponent<ClickRelay>().Clicked += () => ScreenClicked?.Invoke();
            m_ClickBackdrop.SetActive(false);

            ApplyBackground(m_Background);
            ApplyScreenSize();
        }

        void OnDestroy()
        {
            foreach (var mat in m_EyeMaterials)
            {
                if (mat != null) Destroy(mat);
            }
            if (m_DomeMaterial != null) Destroy(m_DomeMaterial);
            if (m_DomeTexture != null) Destroy(m_DomeTexture);
            if (m_DomeMesh != null) Destroy(m_DomeMesh);
            if (m_Frame != null)
            {
                var r = m_Frame.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null) Destroy(r.sharedMaterial);
            }
        }

        void LateUpdate()
        {
            var core = CoreServices.Instance;
            if (core == null || core.Head == null)
                return;

            // Keep background dome centered on head without rotating.
            if (m_Dome != null)
                m_Dome.transform.SetPositionAndRotation(core.Head.position, Quaternion.identity);
            if (m_ClickBackdrop != null)
                m_ClickBackdrop.transform.SetPositionAndRotation(core.Head.position, Quaternion.identity);

            if (m_Moving)
            {
                var fwd = core.Head.forward;
                m_YawDeg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                m_PitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg, -45f, 45f);
            }

            PlaceScreen(core.Head.position);
        }

        public void Show(Texture texture, VideoFormat format)
        {
            bool visible = texture != null;
            m_ScreenRoot.SetActive(visible);
            m_ClickBackdrop.SetActive(visible);
            if (visible && texture.height > 0)
            {
                float rawAspect = (float)texture.width / texture.height;
                if (format.Layout == StereoLayout.SideBySide)
                    rawAspect *= 0.5f;
                else if (format.Layout == StereoLayout.TopBottom)
                    rawAspect *= 2.0f;
                m_Aspect = ClampAspect(rawAspect);
            }

            for (int eye = 0; eye < 2; eye++)
            {
                bool showEye = visible && (eye == 0 || format.IsStereo);
                m_Eyes[eye].SetActive(showEye);
                if (!showEye)
                    continue;
                m_Eyes[eye].layer = !format.IsStereo ? 0
                    : (eye == 0 ? StereoRig.LeftEyeOnlyLayer : StereoRig.RightEyeOnlyLayer);
                var rect = format.EyeRect(eye);
                m_EyeMaterials[eye].mainTexture = texture;
                m_EyeMaterials[eye].mainTextureScale = rect.size;
                m_EyeMaterials[eye].mainTextureOffset = rect.position;
            }
            ApplyScreenSize();
        }

        public void SetScale(float scale)
        {
            m_Scale = ClampScale(scale);
            ApplyScreenSize();
        }

        public void AdjustScale(float delta) => SetScale(m_Scale + delta);

        public void SetMoving(bool moving) => m_Moving = moving;

        public void ResetPosition(Transform head)
        {
            m_Moving = false;
            m_Scale = 1.0f;
            if (head != null)
            {
                var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                m_YawDeg = flat.sqrMagnitude > 1e-4f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : 0f;
            }
            else
            {
                m_YawDeg = 0f;
            }
            m_PitchDeg = 0f;
            ApplyScreenSize();
        }

        public FlatBackground CycleBackground()
        {
            var next = NextBackground(m_Background);
            ApplyBackground(next);
            return next;
        }

        public void ApplyBackground(FlatBackground bg)
        {
            m_Background = bg;
            if (m_Dome == null || m_DomeMaterial == null)
                return;

            if (bg == FlatBackground.Passthrough)
            {
                m_Dome.SetActive(false);
                if (m_DomeTexture != null)
                {
                    Destroy(m_DomeTexture);
                    m_DomeTexture = null;
                }
                m_DomeMaterial.mainTexture = null;
                return;
            }

            m_Dome.SetActive(true);
            if (m_DomeTexture != null)
            {
                Destroy(m_DomeTexture);
                m_DomeTexture = null;
            }

            switch (bg)
            {
                case FlatBackground.Void:
                    m_DomeMaterial.mainTexture = null;
                    m_DomeMaterial.color = new Color(0.01f, 0.01f, 0.02f, 1f);
                    break;
                case FlatBackground.Cinema:
                    m_DomeTexture = GenerateGradientTexture(
                        new Color(0.05f, 0.05f, 0.08f),
                        new Color(0.11f, 0.10f, 0.15f),
                        new Color(0.04f, 0.03f, 0.06f),
                        stars: false);
                    m_DomeMaterial.mainTexture = m_DomeTexture;
                    m_DomeMaterial.color = Color.white;
                    break;
                case FlatBackground.NightSky:
                    m_DomeTexture = GenerateGradientTexture(
                        new Color(0.02f, 0.03f, 0.09f),
                        new Color(0.06f, 0.09f, 0.20f),
                        new Color(0.01f, 0.01f, 0.03f),
                        stars: true);
                    m_DomeMaterial.mainTexture = m_DomeTexture;
                    m_DomeMaterial.color = Color.white;
                    break;
                case FlatBackground.Sunset:
                    m_DomeTexture = GenerateGradientTexture(
                        new Color(0.13f, 0.12f, 0.30f),
                        new Color(0.76f, 0.36f, 0.28f),
                        new Color(0.10f, 0.06f, 0.10f),
                        stars: false);
                    m_DomeMaterial.mainTexture = m_DomeTexture;
                    m_DomeMaterial.color = Color.white;
                    break;
            }
        }

        void PlaceScreen(Vector3 headPos)
        {
            if (m_ScreenRoot == null)
                return;
            var dir = DirectionFromAngles(m_YawDeg, m_PitchDeg);
            var pos = headPos + dir * k_DefaultDistance;
            m_ScreenRoot.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - headPos, Vector3.up));
        }

        void ApplyScreenSize()
        {
            float height = k_DefaultHeightMeters * m_Scale;
            float width = height * m_Aspect;
            for (int eye = 0; eye < 2; eye++)
            {
                if (m_Eyes[eye] != null)
                    m_Eyes[eye].transform.localScale = new Vector3(width, height, 1f);
            }
            if (m_Frame != null)
                m_Frame.transform.localScale = new Vector3(width + 0.08f, height + 0.08f, 1f);
        }

        public static float ClampScale(float scale) => Mathf.Clamp(scale, k_MinScale, k_MaxScale);

        public static float ClampAspect(float aspect) => Mathf.Clamp(aspect, 0.5f, 3.0f);

        public static Vector3 DirectionFromAngles(float yawDeg, float pitchDeg) =>
            Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward;

        public static FlatBackground NextBackground(FlatBackground current) =>
            (FlatBackground)(((int)current + 1) % 5);

        public static string BackgroundLabel(FlatBackground bg) => bg switch
        {
            FlatBackground.Void => "Void",
            FlatBackground.Cinema => "Cinema",
            FlatBackground.NightSky => "Night Sky",
            FlatBackground.Sunset => "Sunset",
            FlatBackground.Passthrough => "Passthrough",
            _ => "Cinema",
        };

        static Texture2D GenerateGradientTexture(Color top, Color horizon, Color bottom, bool stars)
        {
            const int w = 128;
            const int h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "Flat Background Gradient",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color[w * h];
            var rng = new System.Random(1337);
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                Color c = v >= 0.5f
                    ? Color.Lerp(horizon, top, (v - 0.5f) * 2f)
                    : Color.Lerp(bottom, horizon, v * 2f);
                for (int x = 0; x < w; x++)
                {
                    var px = c;
                    if (stars && v > 0.48f && rng.NextDouble() > 0.992)
                        px = Color.Lerp(px, Color.white, 0.85f);
                    pixels[y * w + x] = px;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }

        static Mesh BuildInwardSphere(float radius, int rings, int segments)
        {
            var mesh = new Mesh { name = "Flat Background Sphere" };
            var verts = new Vector3[(rings + 1) * (segments + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rings * segments * 6];

            int vi = 0;
            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float lat = (v - 0.5f) * Mathf.PI;
                float cosLat = Mathf.Cos(lat);
                float sinLat = Mathf.Sin(lat);
                for (int s = 0; s <= segments; s++)
                {
                    float u = s / (float)segments;
                    float lon = u * Mathf.PI * 2f;
                    verts[vi] = new Vector3(cosLat * Mathf.Sin(lon), sinLat, cosLat * Mathf.Cos(lon)) * radius;
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }

            int ti = 0;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int a = r * (segments + 1) + s;
                    int b = a + segments + 1;
                    // Inward-facing winding order
                    tris[ti++] = a;
                    tris[ti++] = a + 1;
                    tris[ti++] = b;
                    tris[ti++] = a + 1;
                    tris[ti++] = b + 1;
                    tris[ti++] = b;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        sealed class ClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public event Action Clicked;
            public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke();
        }
    }
}
