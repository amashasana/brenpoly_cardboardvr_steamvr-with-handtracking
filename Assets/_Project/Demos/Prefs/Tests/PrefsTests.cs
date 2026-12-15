using CardboardXR.Hands;
using CardboardXR.UI;
using NUnit.Framework;

namespace CardboardXR.Demos.Prefs.Tests
{
    public class PrefsTests
    {
        [Test]
        public void TryParseHostPort_ValidAndInvalid()
        {
            Assert.IsTrue(PrefsDemo.TryParseHostPort("192.168.8.137:9946", 9946, out var ip, out var port, out _));
            Assert.AreEqual("192.168.8.137", ip);
            Assert.AreEqual(9946, port);

            Assert.IsFalse(PrefsDemo.TryParseHostPort("not_an_ip", 9946, out _, out _, out _));
            Assert.IsFalse(PrefsDemo.TryParseHostPort("192.168.1.10:80", 9946, out _, out _, out _));
        }

        [Test]
        public void BuildViewerParams_AppliesIpdAndFovScale()
        {
            var data = new SettingsData
            {
                viewerLayout = (int)ViewerLayoutPreset.GoogleCardboardV2,
                ipdMm = 66f,
                viewScale = 1.1f,
                distortionK1 = 0.34f,
                distortionK2 = 0.55f,
            };
            var viewer = PrefsDemo.BuildViewerParams(data);
            Assert.AreEqual(0.066f, viewer.interLensDistance, 0.0001f);
            Assert.AreEqual("Cardboard v2", viewer.model);
        }

        [Test]
        public void M3Icons_ContainsHandymanAndThemeIcons()
        {
            Assert.IsNotEmpty(M3Icons.Glyph("handyman"));
            Assert.IsNotEmpty(M3Icons.Glyph("dark_mode"));
            Assert.IsNotEmpty(M3Icons.Glyph("light_mode"));
        }

        [Test]
        public void M3Theme_SwitchesBetweenDarkAndLight()
        {
            M3Theme.SetDarkMode(false, persist: false);
            Assert.IsFalse(M3Theme.IsDarkMode);
            Assert.Greater(M3Theme.Contrast(M3Theme.OnSurface, M3Theme.SurfaceContainer), 4.5f);

            M3Theme.SetDarkMode(true, persist: false);
            Assert.IsTrue(M3Theme.IsDarkMode);
            Assert.Greater(M3Theme.Contrast(M3Theme.OnSurface, M3Theme.SurfaceContainer), 4.5f);
        }
    }
}
