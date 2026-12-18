using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Demos.FlatViewer.Tests
{
    public class FlatViewerTests
    {
        [Test]
        public void ClampScale_KeepsWithinBounds()
        {
            Assert.AreEqual(FlatScreen.k_MinScale, FlatScreen.ClampScale(0.1f));
            Assert.AreEqual(FlatScreen.k_MaxScale, FlatScreen.ClampScale(6.5f));
            Assert.AreEqual(1.4f, FlatScreen.ClampScale(1.4f), 0.001f);
        }

        [Test]
        public void ClampAspect_KeepsWithinExactBounds()
        {
            Assert.AreEqual(16f / 9f, FlatScreen.ClampAspect(16f / 9f), 0.001f);
            Assert.AreEqual(0.5f, FlatScreen.ClampAspect(0.01f), 0.001f);
            Assert.AreEqual(3.0f, FlatScreen.ClampAspect(100f), 0.001f);
        }

        [Test]
        public void ClampCurvature_KeepsWithinZeroToOne()
        {
            Assert.AreEqual(0f, FlatScreen.ClampCurvature(-0.5f));
            Assert.AreEqual(1f, FlatScreen.ClampCurvature(1.8f));
            Assert.AreEqual(0.5f, FlatScreen.ClampCurvature(0.5f), 0.001f);
        }

        [Test]
        public void NextCurvature_CyclesAllFiveSteps()
        {
            float c = 0f;
            for (int i = 0; i < 5; i++)
                c = FlatScreen.NextCurvature(c);
            Assert.AreEqual(0f, c, 0.001f);
        }

        [Test]
        public void CurvatureLabel_MatchesExpectedLabels()
        {
            Assert.AreEqual("Flat", FlatScreen.CurvatureLabel(0f));
            Assert.AreEqual("Curve 25%", FlatScreen.CurvatureLabel(0.25f));
            Assert.AreEqual("Curve 50%", FlatScreen.CurvatureLabel(0.5f));
            Assert.AreEqual("Curve 75%", FlatScreen.CurvatureLabel(0.75f));
            Assert.AreEqual("Wrap", FlatScreen.CurvatureLabel(1f));
        }

        [Test]
        public void EffectiveArcAngleRad_RespectsHeadDistanceCap()
        {
            Assert.AreEqual(0f, FlatScreen.EffectiveArcAngleRad(5f, 0f, 3.5f), 0.0001f);
            float small = FlatScreen.EffectiveArcAngleRad(2.93f, 1f, 3.5f);
            Assert.LessOrEqual(small, 2.93f / 3.5f + 0.001f);
            float huge = FlatScreen.EffectiveArcAngleRad(14.67f, 1f, 3.5f);
            Assert.AreEqual(FlatScreen.k_MaxWrapAngleDeg * Mathf.Deg2Rad, huge, 0.001f);
        }

        [Test]
        public void NextBackground_CyclesAllSeven()
        {
            var bg = FlatBackground.Void;
            for (int i = 0; i < FlatScreen.k_BackgroundCount; i++)
                bg = FlatScreen.NextBackground(bg);
            Assert.AreEqual(FlatBackground.Void, bg);
            Assert.AreEqual(FlatBackground.Passthrough, FlatScreen.StepBackground(FlatBackground.Void, -1));
        }

        [Test]
        public void BackgroundLabel_ReturnsAllSevenNames()
        {
            Assert.AreEqual("Void", FlatScreen.BackgroundLabel(FlatBackground.Void));
            Assert.AreEqual("Ocean", FlatScreen.BackgroundLabel(FlatBackground.Ocean));
            Assert.AreEqual("Rainforest", FlatScreen.BackgroundLabel(FlatBackground.Rainforest));
            Assert.AreEqual("Sunset", FlatScreen.BackgroundLabel(FlatBackground.Sunset));
            Assert.AreEqual("Cinema Hall", FlatScreen.BackgroundLabel(FlatBackground.FilmHall));
            Assert.AreEqual("Night Sky", FlatScreen.BackgroundLabel(FlatBackground.NightSky));
            Assert.AreEqual("Passthrough", FlatScreen.BackgroundLabel(FlatBackground.Passthrough));
        }

        [Test]
        public void DirectionFromAngles_ZeroFacesForward()
        {
            var dir = FlatScreen.DirectionFromAngles(0f, 0f);
            Assert.AreEqual(0f, dir.x, 0.001f);
            Assert.AreEqual(0f, dir.y, 0.001f);
            Assert.AreEqual(1f, dir.z, 0.001f);
        }

        [Test]
        public void DirectionFromAngles_HandlesYawAndPitch()
        {
            var right = FlatScreen.DirectionFromAngles(90f, 0f);
            Assert.AreEqual(1f, right.x, 0.001f);
            Assert.AreEqual(0f, right.y, 0.001f);
            Assert.AreEqual(0f, right.z, 0.001f);

            var up = FlatScreen.DirectionFromAngles(0f, 90f);
            Assert.AreEqual(0f, up.x, 0.001f);
            Assert.AreEqual(1f, up.y, 0.001f);
            Assert.AreEqual(0f, up.z, 0.001f);
        }

        [Test]
        public void ClampDim_And_EnvironmentTint_StayInRange()
        {
            Assert.AreEqual(0f, FlatScreen.ClampDim(-0.4f));
            Assert.AreEqual(1f, FlatScreen.ClampDim(1.5f));
            Assert.AreEqual(1.0f, FlatScreen.EnvironmentTint(0f).r, 0.001f);
            Assert.AreEqual(0.08f, FlatScreen.EnvironmentTint(1f).r, 0.001f);
        }

        [Test]
        public void IsValidStreamUrl_AllowsHttpAndHttpsOnly()
        {
            Assert.IsTrue(FlatViewerDemo.IsValidStreamUrl("https://example.com/movie.mp4"));
            Assert.IsTrue(FlatViewerDemo.IsValidStreamUrl("http://example.com/live.m3u8"));
            Assert.IsFalse(FlatViewerDemo.IsValidStreamUrl(""));
            Assert.IsFalse(FlatViewerDemo.IsValidStreamUrl("file:///etc/passwd"));
            Assert.IsFalse(FlatViewerDemo.IsValidStreamUrl("not a url"));
        }

        [Test]
        public void ClampBackgroundIndex_FallsBackToOcean()
        {
            Assert.AreEqual(FlatBackground.Void, FlatScreen.ClampBackgroundIndex(0));
            Assert.AreEqual(FlatBackground.Passthrough, FlatScreen.ClampBackgroundIndex(FlatScreen.k_BackgroundCount - 1));
            Assert.AreEqual(FlatBackground.Ocean, FlatScreen.ClampBackgroundIndex(-1));
            Assert.AreEqual(FlatBackground.Ocean, FlatScreen.ClampBackgroundIndex(99));
        }

        [Test]
        public void ComputeOneHandPinchScale_RespectsMinMaxAndDrag()
        {
            float baseScale = FlatScreen.ComputeOneHandPinchScale(1.0f, Vector2.zero);
            Assert.AreEqual(1.0f, baseScale, 0.001f);
            float bigger = FlatScreen.ComputeOneHandPinchScale(1.0f, new Vector2(100f, 100f));
            Assert.Greater(bigger, 1.0f);
            Assert.AreEqual(FlatScreen.k_MaxScale, FlatScreen.ComputeOneHandPinchScale(1.0f, new Vector2(5000f, 5000f)));
            Assert.AreEqual(FlatScreen.k_MinScale, FlatScreen.ComputeOneHandPinchScale(1.0f, new Vector2(-5000f, -5000f)));
        }

        [Test]
        public void EarphoneClickBridge_ParseCommand_MapsAllAliases()
        {
            Assert.AreEqual(EarphoneCommand.Click, EarphoneClickBridge.ParseCommand("click"));
            Assert.AreEqual(EarphoneCommand.Click, EarphoneClickBridge.ParseCommand("PLAY"));
            Assert.AreEqual(EarphoneCommand.Click, EarphoneClickBridge.ParseCommand("toggle"));
            Assert.AreEqual(EarphoneCommand.Next, EarphoneClickBridge.ParseCommand("next"));
            Assert.AreEqual(EarphoneCommand.Previous, EarphoneClickBridge.ParseCommand("prev"));
            Assert.AreEqual(EarphoneCommand.Previous, EarphoneClickBridge.ParseCommand("previous"));
            Assert.AreEqual(EarphoneCommand.None, EarphoneClickBridge.ParseCommand("unknown"));
            Assert.AreEqual(EarphoneCommand.None, EarphoneClickBridge.ParseCommand(""));
        }

        [Test]
        public void ThermalGovernor_ReturnsExpectedBudgets()
        {
            Assert.AreEqual(60, ThermalGovernor.RecommendedTargetFps(0));
            Assert.AreEqual(60, ThermalGovernor.RecommendedTargetFps(1));
            Assert.AreEqual(60, ThermalGovernor.RecommendedTargetFps(2));
            Assert.AreEqual(60, ThermalGovernor.RecommendedTargetFps(3));
            Assert.AreEqual(1.0f, ThermalGovernor.RecommendedParticleRate(0), 0.001f);
            Assert.AreEqual(0.0f, ThermalGovernor.RecommendedParticleRate(3), 0.001f);
            Assert.AreEqual(0, ThermalGovernor.RecommendedMipmapLimit(2));
            Assert.AreEqual(1, ThermalGovernor.RecommendedMipmapLimit(3));
        }

        [Test]
        public void GlobalEnvironment_ResourcePathsAndAmbienceMatchAllWorlds()
        {
            Assert.AreEqual("VisionOS/Environments/env_ocean", GlobalEnvironment.ResourcePathFor(FlatBackground.Ocean));
            Assert.AreEqual("VisionOS/Environments/env_rainforest", GlobalEnvironment.ResourcePathFor(FlatBackground.Rainforest));
            Assert.AreEqual("VisionOS/Environments/env_sunset", GlobalEnvironment.ResourcePathFor(FlatBackground.Sunset));
            Assert.AreEqual("VisionOS/Environments/env_filmhall", GlobalEnvironment.ResourcePathFor(FlatBackground.FilmHall));
            Assert.AreEqual("VisionOS/Environments/env_nightsky", GlobalEnvironment.ResourcePathFor(FlatBackground.NightSky));
            Assert.IsNull(GlobalEnvironment.ResourcePathFor(FlatBackground.Void));
            Assert.IsNull(GlobalEnvironment.ResourcePathFor(FlatBackground.Passthrough));
            Assert.AreEqual("VisionOS/Audio/amb_sea", GlobalEnvironment.AmbienceResourceFor(FlatBackground.Ocean));
            Assert.AreEqual("VisionOS/Audio/amb_rain", GlobalEnvironment.AmbienceResourceFor(FlatBackground.Rainforest));
            Assert.AreEqual("VisionOS/Audio/amb_wind", GlobalEnvironment.AmbienceResourceFor(FlatBackground.Sunset));
            Assert.AreEqual("VisionOS/Audio/amb_fireplace", GlobalEnvironment.AmbienceResourceFor(FlatBackground.FilmHall));
            Assert.AreEqual("VisionOS/Audio/amb_night", GlobalEnvironment.AmbienceResourceFor(FlatBackground.NightSky));
            Assert.AreEqual(1f, GlobalEnvironment.SceneModeFor(FlatBackground.Ocean));
            Assert.AreEqual(2f, GlobalEnvironment.SceneModeFor(FlatBackground.Rainforest));
            Assert.AreEqual(3f, GlobalEnvironment.SceneModeFor(FlatBackground.Sunset));
            Assert.AreEqual(4f, GlobalEnvironment.SceneModeFor(FlatBackground.FilmHall));
            Assert.AreEqual(5f, GlobalEnvironment.SceneModeFor(FlatBackground.NightSky));
        }

        [Test]
        public void GlobalEnvironment_ComputeSurfaceBrightness_ClampsSafely()
        {
            Assert.AreEqual(1.0f, GlobalEnvironment.ComputeSurfaceBrightness(0f, 1f), 0.001f);
            Assert.AreEqual(0.08f, GlobalEnvironment.ComputeSurfaceBrightness(1f, 1f), 0.001f);
            Assert.AreEqual(0.35f, GlobalEnvironment.ComputeSurfaceBrightness(0f, 0.1f), 0.001f);
        }


        [Test]
        public void GlobalEnvironment_VideoSourceValidation_AcceptsLocalAndHttp()
        {
            Assert.IsTrue(GlobalEnvironment.IsSupportedVideoSource("/var/mobile/env_ocean.mp4"));
            Assert.IsTrue(GlobalEnvironment.IsSupportedVideoSource("/var/mobile/forest.MOV"));
            Assert.IsTrue(GlobalEnvironment.IsSupportedVideoSource("https://example.com/loop.mp4"));
            Assert.IsTrue(GlobalEnvironment.IsSupportedVideoSource("http://example.com/live.m3u8"));
            Assert.IsFalse(GlobalEnvironment.IsSupportedVideoSource(""));
            Assert.IsFalse(GlobalEnvironment.IsSupportedVideoSource("/var/mobile/image.jpg"));
            Assert.IsFalse(GlobalEnvironment.IsSupportedVideoSource("ftp://example.com/loop.mp4"));
        }

        [Test]
        public void GlobalEnvironment_DeriveVideoLabel_StripsPathExtensionAndQuery()
        {
            Assert.AreEqual("ocean_loop", GlobalEnvironment.DeriveVideoLabel("/var/mobile/Environments/ocean_loop.mp4"));
            Assert.AreEqual("rain_forest", GlobalEnvironment.DeriveVideoLabel("https://cdn.example.com/rain_forest.mp4?token=123"));
            Assert.AreEqual("Custom Video", GlobalEnvironment.DeriveVideoLabel(""));
        }

        [Test]
        public void WindowGrabBar_ComputeTwoHandScale_ClampsCorrectly()
        {
            Assert.AreEqual(1.5f, WindowGrabBar.ComputeTwoHandScale(1.0f, 0.2f, 0.3f), 0.001f);
            Assert.AreEqual(2.5f, WindowGrabBar.ComputeTwoHandScale(1.0f, 0.1f, 5.0f), 0.001f);
            Assert.AreEqual(0.5f, WindowGrabBar.ComputeTwoHandScale(1.0f, 1.0f, 0.05f), 0.001f);
            Assert.AreEqual(1.2f, WindowGrabBar.ComputeTwoHandScale(1.2f, 0.0f, 0.5f), 0.001f);
        }
    }
}
