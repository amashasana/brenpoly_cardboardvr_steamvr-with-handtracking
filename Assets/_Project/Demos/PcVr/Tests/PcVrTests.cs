using System;
using CardboardXR.Demos;
using CardboardXR.Stereo;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Demos.PcVr.Tests
{
    public class PcVrTests
    {
        [Test]
        public void ToOpenVrPosition_NegatesZAxis()
        {
            var unity = new Vector3(1.25f, -0.5f, 3.75f);
            var openVr = PcVrProtocol.ToOpenVrPosition(unity);
            Assert.AreEqual(1.25f, openVr.x, 1e-6f);
            Assert.AreEqual(-0.5f, openVr.y, 1e-6f);
            Assert.AreEqual(-3.75f, openVr.z, 1e-6f);
        }

        [Test]
        public void ToOpenVrRotation_FlipsHandednessAndNormalizes()
        {
            var unity = new Quaternion(0.2f, 0.4f, 0.6f, 0.8f); // intentionally unnormalized
            var openVr = PcVrProtocol.ToOpenVrRotation(unity);
            var mag = Mathf.Sqrt(openVr.x * openVr.x + openVr.y * openVr.y + openVr.z * openVr.z + openVr.w * openVr.w);
            Assert.AreEqual(1f, mag, 1e-5f);
            Assert.Less(openVr.x, 0f);
            Assert.Less(openVr.y, 0f);
            Assert.Greater(openVr.z, 0f);
            Assert.Greater(openVr.w, 0f);
        }

        [Test]
        public void ToOpenVrRotation_DegenerateInputReturnsIdentity()
        {
            var openVr = PcVrProtocol.ToOpenVrRotation(new Quaternion(0f, 0f, 0f, 0f));
            Assert.AreEqual(Quaternion.identity, openVr);
        }

        [Test]
        public void TrySerializePose_RoundTripsCorrectly()
        {
            var buffer = new byte[PcVrProtocol.PosePacketBytes];
            var pos = new Vector3(0.15f, 1.68f, -0.42f);
            var rot = Quaternion.Euler(15f, -45f, 5f);

            Assert.IsTrue(PcVrProtocol.TrySerializePose(pos, rot, buffer));
            Assert.IsTrue(PcVrProtocol.TryDeserializePose(buffer, out var outPos, out var outRot));

            Assert.AreEqual(pos.x, outPos.x, 1e-5f);
            Assert.AreEqual(pos.y, outPos.y, 1e-5f);
            Assert.AreEqual(-pos.z, outPos.z, 1e-5f);

            var expectedRot = PcVrProtocol.ToOpenVrRotation(rot);
            Assert.AreEqual(expectedRot.x, outRot.x, 1e-5f);
            Assert.AreEqual(expectedRot.y, outRot.y, 1e-5f);
            Assert.AreEqual(expectedRot.z, outRot.z, 1e-5f);
            Assert.AreEqual(expectedRot.w, outRot.w, 1e-5f);
        }

        [Test]
        public void TrySerializeFramedPose_RoundTripsWithSequenceAndMagic()
        {
            var buffer = new byte[PcVrProtocol.FramedPacketBytes];
            var pos = new Vector3(-0.3f, 1.45f, 0.8f);
            var rot = Quaternion.Euler(-10f, 90f, 0f);

            Assert.IsTrue(PcVrProtocol.TrySerializeFramedPose(pos, rot, 42u, buffer));
            Assert.IsTrue(PcVrProtocol.TryDeserializeFramedPose(buffer, out var seq, out var outPos, out var outRot));

            Assert.AreEqual(42u, seq);
            Assert.AreEqual(pos.x, outPos.x, 1e-5f);
            Assert.AreEqual(pos.y, outPos.y, 1e-5f);
            Assert.AreEqual(-pos.z, outPos.z, 1e-5f);

            var expectedRot = PcVrProtocol.ToOpenVrRotation(rot);
            Assert.AreEqual(expectedRot.x, outRot.x, 1e-5f);
            Assert.AreEqual(expectedRot.y, outRot.y, 1e-5f);
            Assert.AreEqual(expectedRot.z, outRot.z, 1e-5f);
            Assert.AreEqual(expectedRot.w, outRot.w, 1e-5f);

            // Corrupt magic should fail deserialization
            buffer[0] = 0x00;
            Assert.IsFalse(PcVrProtocol.TryDeserializeFramedPose(buffer, out _, out _, out _));
        }

        [Test]
        public void TrySerializePose_RejectsNaNAndShortBuffers()
        {
            var buffer = new byte[PcVrProtocol.PosePacketBytes];
            Assert.IsFalse(PcVrProtocol.TrySerializePose(new Vector3(float.NaN, 0f, 0f), Quaternion.identity, buffer));
            Assert.IsFalse(PcVrProtocol.TrySerializePose(Vector3.zero, new Quaternion(0f, 0f, float.PositiveInfinity, 1f), buffer));
            Assert.IsFalse(PcVrProtocol.TrySerializePose(Vector3.zero, Quaternion.identity, new byte[12]));
        }

        [Test]
        public void TryValidateEndpoint_AcceptsUnicastAndRejectsBroadcastMulticastAndInvalid()
        {
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 9946, out var ip, out var err));
            Assert.IsNull(err);
            Assert.AreEqual("192.168.1.42", ip.ToString());
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("127.0.0.1", 9946, out _, out _));

            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("example.com", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("0.0.0.0", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("255.255.255.255", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("224.0.0.1", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 80, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 70000, out _, out _));
        }

        [Test]
        public void TryParseHostPort_ParsesIpAndOptionalPort()
        {
            Assert.IsTrue(PcVrProtocol.TryParseHostPort("192.168.0.15:9950", 9946, out var ip, out var port, out _));
            Assert.AreEqual("192.168.0.15", ip);
            Assert.AreEqual(9950, port);

            Assert.IsTrue(PcVrProtocol.TryParseHostPort("192.168.0.15", 9946, out ip, out port, out _));
            Assert.AreEqual("192.168.0.15", ip);
            Assert.AreEqual(9946, port);

            Assert.IsFalse(PcVrProtocol.TryParseHostPort("192.168.0.15:abc", 9946, out _, out _, out _));
        }

        [Test]
        public void LaunchOptions_GetStringReadsEnvironmentOverride()
        {
            var key = LaunchOptions.k_EnvironmentPrefix + "pcIp";
            var prior = Environment.GetEnvironmentVariable(key);
            try
            {
                Environment.SetEnvironmentVariable(key, " 10.0.0.25 ");
                Assert.AreEqual("10.0.0.25", LaunchOptions.GetString("pcIp", "192.168.1.100"));
                Environment.SetEnvironmentVariable(key, null);
                Assert.AreEqual("192.168.1.100", LaunchOptions.GetString("pcIp", "192.168.1.100"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(key, prior);
            }
        }

        [Test]
        public void Requirements_ResolveToSixDofWithHandsAndPassthroughOff()
        {
            var prior = new CoreState(sixDof: true, passthrough: true, hands: true);
            var req = new DemoRequirements { SixDof = Need.On, Passthrough = Need.Off, Hands = Need.Off };
            var resolved = CoreState.Resolve(prior, req);

            Assert.IsTrue(resolved.SixDof);
            Assert.IsFalse(resolved.Passthrough);
            Assert.IsFalse(resolved.Hands);
        }
    }
}
