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
        public void ClampAspect_KeepsWithinReasonableRange()
        {
            Assert.AreEqual(16f / 9f, FlatScreen.ClampAspect(16f / 9f), 0.001f);
            Assert.AreEqual(0.5f, FlatScreen.ClampAspect(0.01f), 0.001f);
            Assert.AreEqual(3.0f, FlatScreen.ClampAspect(100f), 0.001f);
        }

        [Test]
        public void NextBackground_CyclesAllFive()
        {
            var bg = FlatBackground.Void;
            for (int i = 0; i < 5; i++)
                bg = FlatScreen.NextBackground(bg);
            Assert.AreEqual(FlatBackground.Void, bg);
        }

        [Test]
        public void BackgroundLabel_ReturnsNonEmptyUniqueLabels()
        {
            Assert.AreEqual("Void", FlatScreen.BackgroundLabel(FlatBackground.Void));
            Assert.AreEqual("Cinema", FlatScreen.BackgroundLabel(FlatBackground.Cinema));
            Assert.AreEqual("Night Sky", FlatScreen.BackgroundLabel(FlatBackground.NightSky));
            Assert.AreEqual("Sunset", FlatScreen.BackgroundLabel(FlatBackground.Sunset));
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
    }
}
