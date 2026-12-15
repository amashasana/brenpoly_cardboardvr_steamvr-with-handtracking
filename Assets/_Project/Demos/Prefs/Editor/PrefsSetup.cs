using CardboardXR.Demos;
using CardboardXR.Demos.Prefs;
using UnityEngine;

namespace ProjectBootstrap
{
    // Registers the "Prefs" entry in DemoCatalog.asset alongside "6DoF VR Headset" and generates Prefs.unity.
    class PrefsSetup : DemoSetup
    {
        public override string Name => "Prefs";
        public override int Order => 70;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "prefs",
            Title = "Prefs",
            Description = "Phone CPU/GPU/Celsius monitor, Light/Dark Liquid Glass theme, PCVR, and Cardboard viewer settings.",
            Tagline = "Monitor, theme, viewer & PCVR settings",
            Icon = "handyman",
            Tint = new Color(0.32f, 0.38f, 0.56f),
            Requirements = new DemoRequirements
            {
                SixDof = Need.Any,
                Passthrough = Need.Any,
                Hands = Need.Any,
                ScanSurfaces = false,
            },
        };

        public override void BuildScene(string folder)
        {
            new GameObject("Prefs Demo").AddComponent<PrefsDemo>();
        }
    }
}
