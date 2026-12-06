using CardboardXR.Demos;
using CardboardXR.Demos.PcVr;
using UnityEngine;

namespace ProjectBootstrap
{
    // Registers the "6DoF VR Headset" entry in DemoCatalog.asset and generates PcVr.unity.
    class PcVrSetup : DemoSetup
    {
        public override string Name => "PcVr";
        public override int Order => 60;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "pcvr",
            Title = "6DoF VR Headset",
            Description = "Stream 6DoF head tracking over UDP to a PCVR OpenVR driver with optional hand tracking.",
            Tagline = "Stream 6DoF head tracking to your PC",
            Icon = "view_in_ar",
            Tint = new Color(0.16f, 0.42f, 0.68f),
            Requirements = new DemoRequirements
            {
                SixDof = Need.On,
                Passthrough = Need.Off,
                Hands = Need.Off,
                ScanSurfaces = false,
            },
        };

        public override void BuildScene(string folder)
        {
            new GameObject("PcVr Demo").AddComponent<PcVrDemo>();
        }
    }
}
