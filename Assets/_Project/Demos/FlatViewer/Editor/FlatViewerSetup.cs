using CardboardXR.Demos;
using CardboardXR.Demos.FlatViewer;
using UnityEditor;
using UnityEngine;

namespace ProjectBootstrap
{
    // Registers the "Flat Viewer" entry in DemoCatalog.asset right after "360 Video" and generates FlatViewer.unity.
    class FlatViewerSetup : DemoSetup
    {
        public override string Name => "FlatViewer";
        public override int Order => 25;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "flatviewer",
            Title = "Flat Viewer",
            Description = "Watch standard 16:9 videos on a movable, resizable floating cinema screen with selectable backgrounds.",
            Tagline = "16:9 floating cinema with custom backdrops",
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
            serializedScreen.ApplyModifiedPropertiesWithoutUndo();

            var demo = new GameObject("FlatViewer Demo").AddComponent<FlatViewerDemo>();
            var serializedDemo = new SerializedObject(demo);
            serializedDemo.FindProperty("m_Screen").objectReferenceValue = screen;
            serializedDemo.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
