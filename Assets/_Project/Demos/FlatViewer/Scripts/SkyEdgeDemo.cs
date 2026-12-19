using System.Collections.Generic;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace CardboardXR.Demos.FlatViewer
{
    /// <summary>
    /// High-altitude vertigo demo: step out onto a narrow skyscraper plank suspended 85 m above
    /// a glowing city canyon with animated traffic streaks, wind audio that swells with exposure,
    /// adjustable plank width, and Day / Sunset / Night lighting.
    /// </summary>
    public class SkyEdgeDemo : Demo
    {
        public enum TimeOfDay { Night = 0, Sunset = 1, Day = 2 }

        const float k_DropHeight = 85f;
        const float k_PlankLength = 4.4f;
        const float k_WalkStep = 0.55f;
        static readonly float[] k_Widths = { 0.65f, 0.38f, 0.22f };
        static readonly string[] k_WidthLabels = { "Wide", "Narrow", "Extreme" };

        CoreServices m_Core;
        GameObject m_Root;
        GameObject m_Plank;
        GameObject m_TipBeacon;
        GameObject m_CloudLayer;
        readonly List<Transform> m_Traffic = new();
        readonly List<float> m_TrafficSpeeds = new();
        readonly List<Material> m_Materials = new();
        readonly List<GameObject> m_CityTowers = new();
        Material m_SkyMat;
        Material m_BuildingMat;
        Material m_WindowMat;
        Material m_RoofMat;
        Material m_PlankMat;
        AudioSource m_WindSource;
        AudioClip m_WindClip;
        RectTransform m_Hud;
        TMP_Text m_StatusText;
        M3Button m_WidthBtn;
        M3Button m_TimeBtn;

        int m_WidthIndex = 1;
        TimeOfDay m_Time = TimeOfDay.Night;
        float m_WalkOffset;
        Vector3 m_BaseOrigin;
        float m_BaseYaw;

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            VisionOSHost.Instance?.CloseAllPanels();
            VirtualEnvironment.SetAllHidden(true);

            if (core != null && core.Head != null)
            {
                m_BaseOrigin = new Vector3(core.Head.position.x, core.Head.position.y - 1.60f, core.Head.position.z);
                m_BaseYaw = core.Head.eulerAngles.y;
            }
            else
            {
                m_BaseOrigin = new Vector3(0f, -1.60f, 0f);
                m_BaseYaw = 0f;
            }

            m_WalkOffset = 0f;
            BuildWorld();
            ApplyTimeOfDay(m_Time);
            BuildWindAudio();
            BuildHud();
        }

        public override void OnDemoExit(CoreServices core)
        {
            if (m_WindSource != null)
            {
                m_WindSource.Stop();
                Destroy(m_WindSource);
                m_WindSource = null;
            }
            if (m_Root != null)
            {
                Destroy(m_Root);
                m_Root = null;
            }
            if (m_Hud != null)
            {
                Destroy(m_Hud.gameObject);
                m_Hud = null;
            }
            foreach (var m in m_Materials)
            {
                if (m != null) Destroy(m);
            }
            m_Materials.Clear();
            m_Traffic.Clear();
            m_TrafficSpeeds.Clear();
            m_CityTowers.Clear();
            VirtualEnvironment.SetAllHidden(false);
        }

        Material MakeMat(Color color, float smoothness = 0.2f, bool unlit = false)
        {
            var shader = unlit
                ? (Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default"))
                : (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? Shader.Find("Unlit/Color"));
            var mat = new Material(shader) { color = color };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            m_Materials.Add(mat);
            return mat;
        }

        GameObject MakeBox(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        void BuildWorld()
        {
            m_Root = new GameObject("Skyscraper Edge World");
            m_Root.transform.SetPositionAndRotation(m_BaseOrigin, Quaternion.Euler(0f, m_BaseYaw, 0f));

            m_SkyMat = MakeMat(new Color(0.04f, 0.06f, 0.14f), 0f, unlit: true);
            m_RoofMat = MakeMat(new Color(0.18f, 0.19f, 0.22f), 0.15f);
            m_BuildingMat = MakeMat(new Color(0.10f, 0.12f, 0.16f), 0.35f);
            m_WindowMat = MakeMat(new Color(1.0f, 0.88f, 0.62f), 0f, unlit: true);
            m_PlankMat = MakeMat(new Color(0.46f, 0.30f, 0.18f), 0.22f);
            var steelMat = MakeMat(new Color(0.28f, 0.30f, 0.34f), 0.55f);
            var railMat = MakeMat(new Color(0.75f, 0.58f, 0.12f), 0.4f);

            // Surrounding sky shell (Back-face via negative scale inverted sphere).
            var sky = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sky.name = "Sky Shell";
            Destroy(sky.GetComponent<Collider>());
            sky.transform.SetParent(m_Root.transform, false);
            sky.transform.localScale = new Vector3(-260f, 260f, 260f);
            var skyRend = sky.GetComponent<MeshRenderer>();
            skyRend.sharedMaterial = m_SkyMat;
            skyRend.shadowCastingMode = ShadowCastingMode.Off;

            // Main skyscraper roof deck behind the player (z <= 0.35).
            MakeBox("Roof Slab", m_Root.transform, new Vector3(0f, -0.35f, -3.2f), new Vector3(11f, 0.7f, 7.1f), m_RoofMat);
            // Vertical tower drop directly underneath.
            MakeBox("Main Tower Shaft", m_Root.transform, new Vector3(0f, -k_DropHeight * 0.5f - 0.5f, -3.4f), new Vector3(11.4f, k_DropHeight, 7.5f), m_BuildingMat);
            // Safety curb with opening directly around the plank.
            MakeBox("Curb Left", m_Root.transform, new Vector3(-3.0f, 0.18f, 0.22f), new Vector3(4.8f, 0.36f, 0.22f), railMat);
            MakeBox("Curb Right", m_Root.transform, new Vector3(3.0f, 0.18f, 0.22f), new Vector3(4.8f, 0.36f, 0.22f), railMat);
            // Steel I-beam mount under the plank.
            MakeBox("Steel Mount", m_Root.transform, new Vector3(0f, -0.09f, 0.5f), new Vector3(0.95f, 0.14f, 1.3f), steelMat);

            // The plank extending straight over the 85m drop.
            m_Plank = MakeBox("Plank", m_Root.transform, new Vector3(0f, -0.025f, k_PlankLength * 0.5f), new Vector3(k_Widths[m_WidthIndex], 0.05f, k_PlankLength), m_PlankMat);
            // Caution beacon at the tip of the plank.
            var beaconMat = MakeMat(new Color(1.0f, 0.28f, 0.12f), 0f, unlit: true);
            m_TipBeacon = MakeBox("Tip Marker", m_Plank.transform, new Vector3(0f, 0.62f, 0.484f), new Vector3(1f, 0.30f, 0.032f), beaconMat);

            // Ground plane far below.
            var groundMat = MakeMat(new Color(0.05f, 0.06f, 0.08f), 0.1f, unlit: true);
            MakeBox("Street Plane", m_Root.transform, new Vector3(0f, -k_DropHeight, 10f), new Vector3(240f, 0.4f, 240f), groundMat);

            // Surrounding city towers with glowing window strips.
            var rng = new System.Random(1337);
            for (int i = 0; i < 42; i++)
            {
                float angle = (i / 42f) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.18);
                float dist = 22f + (float)rng.NextDouble() * 58f;
                // Keep a dramatic open canyon right in front of the plank.
                float tx = Mathf.Sin(angle) * dist;
                float tz = Mathf.Cos(angle) * dist + 14f;
                if (Mathf.Abs(tx) < 12f && tz > -2f && tz < 28f)
                    continue;
                float w = 8f + (float)rng.NextDouble() * 12f;
                float d = 8f + (float)rng.NextDouble() * 12f;
                float h = 28f + (float)rng.NextDouble() * 68f;
                var tower = MakeBox($"Tower {i}", m_Root.transform, new Vector3(tx, -k_DropHeight + h * 0.5f, tz), new Vector3(w, h, d), m_BuildingMat);
                m_CityTowers.Add(tower);
                // Add two glowing window accent bands per tower.
                for (int band = 0; band < 3; band++)
                {
                    float by = -k_DropHeight + h * (0.28f + band * 0.25f);
                    MakeBox($"Win {i}_{band}", m_Root.transform, new Vector3(tx, by, tz), new Vector3(w + 0.18f, 0.45f, d + 0.18f), m_WindowMat);
                }
            }

            // Moving traffic light streaks far below along the avenue.
            var headMat = MakeMat(new Color(1.0f, 0.94f, 0.72f), 0f, unlit: true);
            var tailMat = MakeMat(new Color(1.0f, 0.18f, 0.14f), 0f, unlit: true);
            for (int i = 0; i < 16; i++)
            {
                bool outbound = (i % 2 == 0);
                float laneX = outbound ? -2.8f : 2.8f;
                float z = -50f + i * 7.5f;
                var car = MakeBox($"Traffic {i}", m_Root.transform, new Vector3(laneX, -k_DropHeight + 0.8f, z), new Vector3(0.7f, 0.35f, 3.2f), outbound ? headMat : tailMat);
                m_Traffic.Add(car.transform);
                m_TrafficSpeeds.Add(outbound ? (11f + (i % 4) * 2f) : -(12f + (i % 3) * 2.5f));
            }

            // Soft drifting mist plane mid-drop for depth perception.
            var cloudMat = MakeMat(new Color(0.78f, 0.82f, 0.90f, 0.10f), 0f, unlit: true);
            m_CloudLayer = MakeBox("Canyon Mist", m_Root.transform, new Vector3(0f, -k_DropHeight * 0.48f, 18f), new Vector3(160f, 0.2f, 160f), cloudMat);
        }

        void BuildWindAudio()
        {
            m_WindClip = Resources.Load<AudioClip>("VisionOS/Audio/amb_wind");
            if (m_WindClip == null)
                return;
            m_WindSource = gameObject.AddComponent<AudioSource>();
            m_WindSource.clip = m_WindClip;
            m_WindSource.loop = true;
            m_WindSource.spatialBlend = 0f;
            m_WindSource.volume = 0.22f;
            m_WindSource.Play();
        }

        void BuildHud()
        {
            m_Hud = WorldUi.Panel("Sky Edge Controls", transform, new Vector2(540f, 168f), 1.6f);
            m_StatusText = M3.Text("Status", m_Hud, $"Height: {k_DropHeight:0} m  •  Edge: 0.0 m", M3Theme.Type.TitleMedium, new Vector2(0f, 44f), new Vector2(492f, 28f));

            M3.Button("StepBack", m_Hud, "Back", M3Button.Variant.Tonal, new Vector2(-196f, -26f), () => MoveWalk(-k_WalkStep), width: 92f);
            M3.Button("StepOut", m_Hud, "Step Out", M3Button.Variant.Filled, new Vector2(-88f, -26f), () => MoveWalk(k_WalkStep), width: 108f);
            m_WidthBtn = M3.Button("Width", m_Hud, k_WidthLabels[m_WidthIndex], M3Button.Variant.Tonal, new Vector2(28f, -26f), CycleWidth, width: 104f);
            m_TimeBtn = M3.Button("Time", m_Hud, m_Time.ToString(), M3Button.Variant.Outlined, new Vector2(134f, -26f), CycleTime, width: 92f);
            M3.IconButton("Exit", m_Hud, "close", M3Button.Variant.Text, new Vector2(226f, -26f), () => FindFirstObjectByType<DemoManager>()?.ExitToLobby());

            WindowGrabBar.AttachToPanel(m_Hud, 1.6f);
            if (m_Core != null && m_Core.Head != null)
                WorldUi.PlaceInFront(m_Hud, m_Core.Head, 1.6f, -18f);
        }

        void MoveWalk(float delta)
        {
            m_WalkOffset = Mathf.Clamp(m_WalkOffset + delta, -1.8f, k_PlankLength - 0.15f);
            if (m_Root != null)
            {
                Vector3 fwd = Quaternion.Euler(0f, m_BaseYaw, 0f) * Vector3.forward;
                m_Root.transform.position = m_BaseOrigin - fwd * m_WalkOffset;
            }
            UpdateHud();
        }

        void CycleWidth()
        {
            m_WidthIndex = (m_WidthIndex + 1) % k_Widths.Length;
            float w = k_Widths[m_WidthIndex];
            if (m_Plank != null)
                m_Plank.transform.localScale = new Vector3(w, 0.05f, k_PlankLength);
            if (m_WidthBtn != null)
                m_WidthBtn.Text = k_WidthLabels[m_WidthIndex];
        }

        void CycleTime()
        {
            m_Time = (TimeOfDay)(((int)m_Time + 1) % 3);
            ApplyTimeOfDay(m_Time);
            if (m_TimeBtn != null)
                m_TimeBtn.Text = m_Time.ToString();
        }

        void ApplyTimeOfDay(TimeOfDay tod)
        {
            Color sky, bldg, win;
            switch (tod)
            {
                case TimeOfDay.Day:
                    sky = new Color(0.45f, 0.68f, 0.92f);
                    bldg = new Color(0.46f, 0.50f, 0.56f);
                    win = new Color(0.72f, 0.84f, 0.95f);
                    break;
                case TimeOfDay.Sunset:
                    sky = new Color(0.86f, 0.42f, 0.24f);
                    bldg = new Color(0.22f, 0.16f, 0.20f);
                    win = new Color(1.0f, 0.72f, 0.34f);
                    break;
                default:
                    sky = new Color(0.03f, 0.05f, 0.12f);
                    bldg = new Color(0.09f, 0.11f, 0.16f);
                    win = new Color(1.0f, 0.86f, 0.58f);
                    break;
            }
            if (m_SkyMat != null) { m_SkyMat.color = sky; if (m_SkyMat.HasProperty("_BaseColor")) m_SkyMat.SetColor("_BaseColor", sky); }
            if (m_BuildingMat != null) { m_BuildingMat.color = bldg; if (m_BuildingMat.HasProperty("_BaseColor")) m_BuildingMat.SetColor("_BaseColor", bldg); }
            if (m_WindowMat != null) { m_WindowMat.color = win; if (m_WindowMat.HasProperty("_BaseColor")) m_WindowMat.SetColor("_BaseColor", win); }
        }

        void UpdateHud()
        {
            if (m_StatusText == null)
                return;
            float exposure = Mathf.Max(0f, m_WalkOffset);
            m_StatusText.text = $"Height: {k_DropHeight:0} m  •  Plank: {exposure:0.0} m / {k_PlankLength:0.0} m";
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            // Subtle wind sway near plank tip for extra immersion.
            if (m_Plank != null)
            {
                float sway = Mathf.Sin(Time.unscaledTime * 1.4f) * 0.4f;
                m_Plank.transform.localRotation = Quaternion.Euler(0f, 0f, sway);
            }
            // Animate avenue traffic far below.
            for (int i = 0; i < m_Traffic.Count; i++)
            {
                var tr = m_Traffic[i];
                if (tr == null) continue;
                var p = tr.localPosition;
                p.z += m_TrafficSpeeds[i] * dt;
                if (p.z > 70f) p.z = -55f;
                if (p.z < -55f) p.z = 70f;
                tr.localPosition = p;
            }
            // Swell wind audio smoothly as the user steps out over the drop.
            if (m_WindSource != null)
            {
                float t = Mathf.Clamp01(m_WalkOffset / k_PlankLength);
                m_WindSource.volume = Mathf.Lerp(0.18f, 0.72f, t) * UiSoundBank.MasterVolume;
                m_WindSource.pitch = Mathf.Lerp(0.92f, 1.18f, t);
            }
            if (m_CloudLayer != null)
            {
                var cp = m_CloudLayer.transform.localPosition;
                cp.x = Mathf.Sin(Time.unscaledTime * 0.08f) * 18f;
                m_CloudLayer.transform.localPosition = cp;
            }
        }
    }
}
