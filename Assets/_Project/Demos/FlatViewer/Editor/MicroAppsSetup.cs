using CardboardXR.Demos;
using CardboardXR.Demos.FlatViewer;
using UnityEditor;
using UnityEngine;

namespace ProjectBootstrap
{
    abstract class MicroAppSetupBase : DemoSetup
    {
        protected abstract MicroAppKind Kind { get; }

        public override void BuildScene(string folder)
        {
            var go = new GameObject($"{Name} Demo");
            var demo = go.AddComponent<MicroAppDemo>();
            var so = new SerializedObject(demo);
            so.FindProperty("m_Kind").enumValueIndex = (int)Kind;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    class NotesSetup : MicroAppSetupBase
    {
        public override string Name => "Notes";
        public override int Order => 26;
        protected override MicroAppKind Kind => MicroAppKind.Notes;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "notes",
            Title = "Notes",
            Description = "Quick spatial text notes and checklists saved locally on your phone.",
            Tagline = "Quick spatial notes & checklists",
            Icon = "notes",
            Tint = new Color(0.82f, 0.62f, 0.18f),
            Requirements = new DemoRequirements { SixDof = Need.Off, Passthrough = Need.Off, Hands = Need.Off },
        };
    }

    class ClockSetup : MicroAppSetupBase
    {
        public override string Name => "Clock";
        public override int Order => 27;
        protected override MicroAppKind Kind => MicroAppKind.Clock;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "clock",
            Title = "Clock",
            Description = "Floating clock and quick focus timer you can place anywhere in your room.",
            Tagline = "Spatial clock & focus timer",
            Icon = "schedule",
            Tint = new Color(0.28f, 0.56f, 0.78f),
            Requirements = new DemoRequirements { SixDof = Need.Off, Passthrough = Need.Off, Hands = Need.Off },
        };
    }

    class PhotosSetup : MicroAppSetupBase
    {
        public override string Name => "Photos";
        public override int Order => 28;
        protected override MicroAppKind Kind => MicroAppKind.Photos;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "photos",
            Title = "Photos",
            Description = "Browse and frame your local images as floating spatial prints.",
            Tagline = "Spatial viewer for local photos",
            Icon = "photo",
            Tint = new Color(0.62f, 0.36f, 0.72f),
            Requirements = new DemoRequirements { SixDof = Need.Off, Passthrough = Need.Off, Hands = Need.Off },
        };
    }

    class DocsSetup : MicroAppSetupBase
    {
        public override string Name => "Docs";
        public override int Order => 29;
        protected override MicroAppKind Kind => MicroAppKind.Docs;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "docs",
            Title = "Docs",
            Description = "Read local text and document files comfortably on a floating panel.",
            Tagline = "Floating reader for local documents",
            Icon = "description",
            Tint = new Color(0.28f, 0.62f, 0.48f),
            Requirements = new DemoRequirements { SixDof = Need.Off, Passthrough = Need.Off, Hands = Need.Off },
        };
    }

    class SkyEdgeSetup : DemoSetup
    {
        public override string Name => "Sky Edge";
        public override int Order => 30;

        public override void BuildScene(string folder)
        {
            var go = new GameObject("Sky Edge Demo");
            go.AddComponent<SkyEdgeDemo>();
        }

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "sky_edge",
            Title = "Sky Edge",
            Description = "Walk out onto a narrow skyscraper plank 85 meters above a glowing city canyon.",
            Tagline = "High-altitude ledge walk demo",
            Icon = "terrain",
            Tint = new Color(0.24f, 0.34f, 0.58f),
            Requirements = new DemoRequirements { SixDof = Need.On, Passthrough = Need.Off, Hands = Need.Off },
        };
    }
}
