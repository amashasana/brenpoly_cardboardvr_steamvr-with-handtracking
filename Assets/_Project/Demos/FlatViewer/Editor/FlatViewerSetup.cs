using CardboardXR.Demos;
using CardboardXR.Demos.FlatViewer;
using UnityEditor;
using UnityEngine;

namespace ProjectBootstrap
{
    // Registers the "Flat Viewer" entry in DemoCatalog.asset right after "360 Video" and generates FlatViewer.unity.
    class FlatViewerSetup : DemoSetup
    {
        const string k_TexDir = "Assets/_Project/Demos/FlatViewer/Resources/VisionOS/Environments/";

        public override string Name => "FlatViewer";
        public override int Order => 25;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "flatviewer",
            Title = "Flat Viewer",
            Description = "Watch standard 16:9 videos on a curved, wrap-around cinema screen with selectable panoramic environments.",
            Tagline = "Curved floating cinema with panoramic worlds",
            Icon = "movie",
            Tint = new Color(0.24f, 0.44f, 0.62f),
            Requirements = new DemoRequirements { SixDof = Need.Off, Passthrough = Need.Off, Hands = Need.Off },
        };

        public override void BuildScene(string folder)
        {
            var material = StereoBuilder.CreateMaterial("Flat Screen", DemoAssets.Unlit, Color.white, null, 1f, folder);

            var screen = new GameObject("Flat Screen").AddComponent<FlatScreen>();
            var serializedScreen = new SerializedObject(screen);
            serializedScreen.FindProperty("m_ScreenMaterial").objectReferenceValue = material;
            WireTexture(serializedScreen, "m_CinemaTex", "env_cinema.jpg");
            WireTexture(serializedScreen, "m_AuroraTex", "env_aurora.jpg");
            WireTexture(serializedScreen, "m_AlpineLakeTex", "env_alpine_lake.jpg");
            WireTexture(serializedScreen, "m_DesertDuskTex", "env_desert_dusk.jpg");
            WireTexture(serializedScreen, "m_SunsetBeachTex", "env_sunset_beach.jpg");
            WireTexture(serializedScreen, "m_NightSkyTex", "env_night_sky.jpg");
            WireTexture(serializedScreen, "m_CloudscapeTex", "env_cloudscape.jpg");
            serializedScreen.ApplyModifiedPropertiesWithoutUndo();

            var demo = new GameObject("FlatViewer Demo").AddComponent<FlatViewerDemo>();
            var serializedDemo = new SerializedObject(demo);
            serializedDemo.FindProperty("m_Screen").objectReferenceValue = screen;
            serializedDemo.ApplyModifiedPropertiesWithoutUndo();
        }

        static void WireTexture(SerializedObject so, string propName, string filename)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(k_TexDir + filename);
            if (tex != null)
                so.FindProperty(propName).objectReferenceValue = tex;
            else
                Debug.LogWarning($"[FlatViewerSetup] Missing environment texture: {k_TexDir}{filename}");
        }
    }
}
