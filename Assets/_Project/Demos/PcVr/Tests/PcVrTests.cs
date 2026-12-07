using System;
using CardboardXR.Demos;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using System.Buffers.Binary;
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
            var unity = new Quaternion(0.2f, 0.4f, 0.6f, 0.8f);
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

            buffer[0] = 0x00;
            Assert.IsFalse(PcVrProtocol.TryDeserializeFramedPose(buffer, out _, out _, out _));
        }

        [Test]
        public void TrySerializeHandPose_RoundTripsAll21JointsAndUntrackedSignal()
        {
            var joints = new Vector3[PcVrProtocol.HandJointCount];
            for (var i = 0; i < joints.Length; i++)
                joints[i] = new Vector3(0.01f * i, 1.2f + 0.005f * i, 0.35f);

            var buffer = new byte[PcVrProtocol.HandPacketBytes];
            Assert.IsTrue(PcVrProtocol.TrySerializeHandPose(true, true, 0.018f, 0.28f, joints, 99u, buffer));

            var outJoints = new Vector3[PcVrProtocol.HandJointCount];
            Assert.IsTrue(PcVrProtocol.TryDeserializeHandPose(buffer, out var seq, out var tracked, out var isRight,
                out var pinchDist, out var pinchRatio, outJoints));

            Assert.AreEqual(99u, seq);
            Assert.IsTrue(tracked);
            Assert.IsTrue(isRight);
            Assert.AreEqual(0.018f, pinchDist, 1e-5f);
            Assert.AreEqual(0.28f, pinchRatio, 1e-5f);

            for (var i = 0; i < PcVrProtocol.HandJointCount; i++)
            {
                Assert.AreEqual(joints[i].x, outJoints[i].x, 1e-5f);
                Assert.AreEqual(joints[i].y, outJoints[i].y, 1e-5f);
                Assert.AreEqual(-joints[i].z, outJoints[i].z, 1e-5f);
            }

            // Explicit untracked signal (isTracked = false, joints = null)
            Assert.IsTrue(PcVrProtocol.TrySerializeHandPose(false, true, 0f, 1f, null, 100u, buffer));
            Assert.IsTrue(PcVrProtocol.TryDeserializeHandPose(buffer, out seq, out tracked, out _, out _, out _, outJoints));
            Assert.AreEqual(100u, seq);
            Assert.IsFalse(tracked);

            joints[4] = new Vector3(float.NaN, 0f, 0f);
            Assert.IsFalse(PcVrProtocol.TrySerializeHandPose(true, true, 0.02f, 0.3f, joints, 101u, buffer));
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
        public void TryValidateEndpoint_AcceptsLanAndRejectsPublicBroadcastMulticastAndInvalid()
        {
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 9946, out var ip, out var err));
            Assert.IsNull(err);
            Assert.AreEqual("192.168.1.42", ip.ToString());
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("127.0.0.1", 9946, out _, out _));
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("10.0.0.5", 9946, out _, out _));
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("::1", 9946, out _, out _));

            // Reject public WAN IPs by default for privacy
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("8.8.8.8", 9946, out _, out _));
            Assert.IsTrue(PcVrProtocol.TryValidateEndpoint("8.8.8.8", 9946, out _, out _, allowPublicIp: true));

            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("example.com", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("0.0.0.0", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("255.255.255.255", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("224.0.0.1", 9946, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 80, out _, out _));
            Assert.IsFalse(PcVrProtocol.TryValidateEndpoint("192.168.1.42", 70000, out _, out _));
        }

        [Test]
        public void TryParseHostPort_ParsesIpv4AndBracketedIpv6()
        {
            Assert.IsTrue(PcVrProtocol.TryParseHostPort("192.168.0.15:9950", 9946, out var ip, out var port, out _));
            Assert.AreEqual("192.168.0.15", ip);
            Assert.AreEqual(9950, port);

            Assert.IsTrue(PcVrProtocol.TryParseHostPort("192.168.0.15", 9946, out ip, out port, out _));
            Assert.AreEqual("192.168.0.15", ip);
            Assert.AreEqual(9946, port);

            Assert.IsTrue(PcVrProtocol.TryParseHostPort("[::1]:9952", 9946, out ip, out port, out _));
            Assert.AreEqual("::1", ip);
            Assert.AreEqual(9952, port);

            Assert.IsTrue(PcVrProtocol.TryParseHostPort("::1", 9946, out ip, out port, out _));
            Assert.AreEqual("::1", ip);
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

        [Test]
        public void FormatStatusHelpers_RenderExpectedStrings()
        {
            Assert.AreEqual("Off", PcVrDemo.FormatHandStatus(false, false, false));
            Assert.AreEqual("Paused (Scan)", PcVrDemo.FormatHandStatus(true, true, false));
            Assert.AreEqual("Searching", PcVrDemo.FormatHandStatus(true, false, false));
            Assert.AreEqual("Live (21j)", PcVrDemo.FormatHandStatus(true, false, true));

            Assert.AreEqual("Disconnected: Bad IP",
                PcVrDemo.FormatStreamStatus(false, false, 0, 0, "Off", "Bad IP"));
            Assert.IsTrue(PcVrDemo.FormatStreamStatus(true, true, 0, 0, "Off", "").Contains("Stream paused"));
            Assert.IsTrue(PcVrDemo.FormatStreamStatus(true, false, 120, 0, "Live (21j)", "").Contains("120 Hz"));
            Assert.IsTrue(PcVrDemo.FormatStreamStatus(true, false, 120, 3, "Off", "").Contains("3 drops"));
        }

        [Test]
        public void VideoChunkHeader_ParsesValidAndRejectsInvalid()
        {
            var pkt = new byte[PcVrVideoReceiver.VideoHeaderBytes + 10];
            BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(0, 4), PcVrVideoReceiver.VideoMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(4, 4), 77u);
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(8, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(10, 2), 3);
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(12, 2), 10);
            pkt[14] = 1;

            Assert.IsTrue(PcVrVideoReceiver.TryParseVideoChunkHeader(pkt, out var frameId, out var idx, out var count, out var len, out var flags));
            Assert.AreEqual(77u, frameId);
            Assert.AreEqual(1, idx);
            Assert.AreEqual(3, count);
            Assert.AreEqual(10, len);
            Assert.AreEqual(1, flags);

            pkt[0] = 0; // Corrupt magic
            Assert.IsFalse(PcVrVideoReceiver.TryParseVideoChunkHeader(pkt, out _, out _, out _, out _, out _));

            PcVrVideoReceiver.CreateEyeUvParams(false, out var lScale, out var lOff);
            PcVrVideoReceiver.CreateEyeUvParams(true, out var rScale, out var rOff);
            Assert.AreEqual(new Vector2(0.5f, -1f), lScale);
            Assert.AreEqual(new Vector2(0f, 1f), lOff);
            Assert.AreEqual(new Vector2(0.5f, -1f), rScale);
            Assert.AreEqual(new Vector2(0.5f, 1f), rOff);

            Assert.AreEqual("Hands: 60 Hz", PcVrDemo.FormatHandRateLabel(60));
            Assert.AreEqual("Hands: 20 Hz", PcVrDemo.FormatHandRateLabel(20));
            Assert.AreEqual("Hands: Auto", PcVrDemo.FormatHandRateLabel(-1));

            bool hasHand = false;
            float chance = 0f;
            bool isRight = PcVrDemo.SmoothHandedness(0.8f, ref hasHand, ref chance, false);
            Assert.IsTrue(isRight);
            // Brief dip to 0.45 stays right due to hysteresis
            isRight = PcVrDemo.SmoothHandedness(0.45f, ref hasHand, ref chance, isRight);
            Assert.IsTrue(isRight);

            Assert.AreEqual(0f, HandTracker.ThermalIntervalForState("nominal"), 1e-5f);
            Assert.AreEqual(1f / 20f, HandTracker.ThermalIntervalForState("fair"), 1e-5f);
            Assert.AreEqual(1f / 15f, HandTracker.ThermalIntervalForState("serious"), 1e-5f);
            Assert.AreEqual(1f / 10f, HandTracker.ThermalIntervalForState("critical"), 1e-5f);

            Assert.IsTrue(PcVrDemo.ShouldHoldHandGrace(true, true, 0.10f));
            Assert.IsFalse(PcVrDemo.ShouldHoldHandGrace(true, true, 0.30f));
            Assert.IsFalse(PcVrDemo.ShouldHoldHandGrace(true, false, 0.05f));
        }

        [Test]
        public void OneEuroPoseFilter_SmoothsJitterAndTracksFastMotion()
        {
            var filter = new OneEuroPoseFilter();
            filter.Filter(Vector3.zero, Quaternion.identity, 1.0, out var p0, out var r0);
            Assert.AreEqual(Vector3.zero, p0);
            Assert.AreEqual(Quaternion.identity, r0);

            // Small micro-jitter at 60 Hz should be damped
            var jitterPos = new Vector3(0.01f, -0.01f, 0.005f);
            var jitterRot = Quaternion.Euler(1.5f, -1.5f, 0f);
            filter.Filter(jitterPos, jitterRot, 1.0 + 1.0 / 60.0, out var p1, out var r1);
            Assert.Less(p1.magnitude, jitterPos.magnitude);
            Assert.Less(Quaternion.Angle(Quaternion.identity, r1), Quaternion.Angle(Quaternion.identity, jitterRot));

            // Fast motion should converge quickly with low lag
            double t = 1.0 + 1.0 / 60.0;
            Vector3 pFast = p1;
            for (int i = 0; i < 15; i++)
            {
                t += 1.0 / 60.0;
                filter.Filter(new Vector3(1.0f, 0f, 0f), Quaternion.Euler(0f, 60f, 0f), t, out pFast, out _);
            }
            Assert.Greater(pFast.x, 0.85f);

            // Non-monotonic timestamp should hold previous filtered pose safely
            filter.Filter(new Vector3(5f, 5f, 5f), Quaternion.Euler(90f, 0f, 0f), 1.0, out var pHold, out _);
            Assert.AreEqual(pFast, pHold);
        }
    }
}
