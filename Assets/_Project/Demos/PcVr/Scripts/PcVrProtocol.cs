using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace CardboardXR.Demos.PcVr
{
    // Pure, allocation-free protocol and coordinate-math helpers for streaming 6DoF head poses
    // and optional 21-joint hand tracking from Unity (left-handed, +Z forward) to a PCVR OpenVR
    // driver or diagnostic monitor (right-handed, -Z forward).
    // Uses only .NET Standard 2.1 APIs for full Unity 6000.6.8f1 iOS/Android/Editor compatibility.
    public static class PcVrProtocol
    {
        public const int DefaultPort = 9946;
        public const string DefaultIp = "192.168.1.100";
        public const int MinPort = 1024;
        public const int MaxPort = 65535;

        // 28-byte raw OpenVR pose packet: 7 little-endian IEEE 754 floats (px, py, pz, qx, qy, qz, qw)
        public const int PosePacketBytes = 28;

        // 40-byte versioned head packet: magic (4) + version (2) + type (2) + sequence (4) + pose (28)
        public const uint Magic = 0x50435652; // "PCVR"
        public const ushort ProtocolVersion = 1;
        public const ushort PacketTypeHeadPose = 1;
        public const ushort PacketTypeHandPose = 2;
        public const int FramedPacketBytes = 40;

        // 276-byte versioned hand packet:
        // header (12) + flags/count (4: tracked u8, isRight u8, jointCount u16) + pinch (8: dist f32, ratio f32) + 21 * 3 f32 (252)
        public const int HandJointCount = 21;
        public const int HandPacketBytes = 12 + 4 + 8 + (HandJointCount * 12); // 276 bytes

        public static Vector3 ToOpenVrPosition(Vector3 unityPosition) =>
            new(unityPosition.x, unityPosition.y, -unityPosition.z);

        public static Quaternion NormalizeOrIdentity(Quaternion q)
        {
            var sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (sqrMag < 1e-8f || float.IsNaN(sqrMag) || float.IsInfinity(sqrMag))
                return Quaternion.identity;
            var invMag = 1f / Mathf.Sqrt(sqrMag);
            return new Quaternion(q.x * invMag, q.y * invMag, q.z * invMag, q.w * invMag);
        }

        public static Quaternion ToOpenVrRotation(Quaternion unityRotation)
        {
            var sqrMag = unityRotation.x * unityRotation.x + unityRotation.y * unityRotation.y +
                         unityRotation.z * unityRotation.z + unityRotation.w * unityRotation.w;
            if (sqrMag < 1e-8f || float.IsNaN(sqrMag) || float.IsInfinity(sqrMag))
                return Quaternion.identity;

            var invMag = 1f / Mathf.Sqrt(sqrMag);
            return new Quaternion(
                -unityRotation.x * invMag,
                -unityRotation.y * invMag,
                unityRotation.z * invMag,
                unityRotation.w * invMag);
        }

        public static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        public static bool IsFinite(Vector3 v) =>
            IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        public static bool IsFinite(Quaternion q) =>
            IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w);

        static void WriteFloatLE(Span<byte> dest, float value) =>
            BinaryPrimitives.WriteInt32LittleEndian(dest, BitConverter.SingleToInt32Bits(value));

        static float ReadFloatLE(ReadOnlySpan<byte> src) =>
            BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(src));

        // Serializes a Unity world-space pose into a 28-byte little-endian OpenVR pose packet
        // without heap allocations. Returns false if the input contains NaN/Infinity or buffer is too small.
        public static bool TrySerializePose(Vector3 unityPosition, Quaternion unityRotation, Span<byte> destination)
        {
            if (destination.Length < PosePacketBytes)
                return false;
            if (!IsFinite(unityPosition) || !IsFinite(unityRotation))
                return false;

            var pos = ToOpenVrPosition(unityPosition);
            var rot = ToOpenVrRotation(unityRotation);

            WriteFloatLE(destination.Slice(0, 4), pos.x);
            WriteFloatLE(destination.Slice(4, 4), pos.y);
            WriteFloatLE(destination.Slice(8, 4), pos.z);
            WriteFloatLE(destination.Slice(12, 4), rot.x);
            WriteFloatLE(destination.Slice(16, 4), rot.y);
            WriteFloatLE(destination.Slice(20, 4), rot.z);
            WriteFloatLE(destination.Slice(24, 4), rot.w);
            return true;
        }

        public static bool TryDeserializePose(ReadOnlySpan<byte> source, out Vector3 openVrPosition, out Quaternion openVrRotation)
        {
            openVrPosition = Vector3.zero;
            openVrRotation = Quaternion.identity;
            if (source.Length < PosePacketBytes)
                return false;

            openVrPosition = new Vector3(
                ReadFloatLE(source.Slice(0, 4)),
                ReadFloatLE(source.Slice(4, 4)),
                ReadFloatLE(source.Slice(8, 4)));

            openVrRotation = new Quaternion(
                ReadFloatLE(source.Slice(12, 4)),
                ReadFloatLE(source.Slice(16, 4)),
                ReadFloatLE(source.Slice(20, 4)),
                ReadFloatLE(source.Slice(24, 4)));

            return IsFinite(openVrPosition) && IsFinite(openVrRotation);
        }

        // Serializes a versioned, sequenced 40-byte head packet for extensible PCVR drivers.
        public static bool TrySerializeFramedPose(Vector3 unityPosition, Quaternion unityRotation, uint sequence,
            Span<byte> destination)
        {
            if (destination.Length < FramedPacketBytes)
                return false;

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), Magic);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4, 2), ProtocolVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(6, 2), PacketTypeHeadPose);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(8, 4), sequence);
            return TrySerializePose(unityPosition, unityRotation, destination.Slice(12, PosePacketBytes));
        }

        public static bool TryDeserializeFramedPose(ReadOnlySpan<byte> source, out uint sequence,
            out Vector3 openVrPosition, out Quaternion openVrRotation)
        {
            sequence = 0;
            openVrPosition = Vector3.zero;
            openVrRotation = Quaternion.identity;
            if (source.Length < FramedPacketBytes)
                return false;

            var magic = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4));
            var version = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(4, 2));
            var type = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(6, 2));
            if (magic != Magic || version != ProtocolVersion || type != PacketTypeHeadPose)
                return false;

            sequence = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(8, 4));
            return TryDeserializePose(source.Slice(12, PosePacketBytes), out openVrPosition, out openVrRotation);
        }

        // Serializes 21 world-space hand joints (converted to OpenVR right-handed coordinates) into a 276-byte packet.
        // Supports isTracked == false to explicitly signal hand loss with zeroed joints.
        public static bool TrySerializeHandPose(bool isTracked, bool isRightHand, float pinchDistance, float pinchRatio,
            Vector3[] unityJoints, uint sequence, Span<byte> destination)
        {
            if (destination.Length < HandPacketBytes)
                return false;
            if (isTracked && (unityJoints == null || unityJoints.Length < HandJointCount))
                return false;
            if (!IsFinite(pinchDistance) || !IsFinite(pinchRatio))
                return false;

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), Magic);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4, 2), ProtocolVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(6, 2), PacketTypeHandPose);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(8, 4), sequence);

            destination[12] = isTracked ? (byte)1 : (byte)0;
            destination[13] = isRightHand ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(14, 2), HandJointCount);
            WriteFloatLE(destination.Slice(16, 4), pinchDistance);
            WriteFloatLE(destination.Slice(20, 4), pinchRatio);

            for (var i = 0; i < HandJointCount; i++)
            {
                var offset = 24 + i * 12;
                if (!isTracked)
                {
                    WriteFloatLE(destination.Slice(offset, 4), 0f);
                    WriteFloatLE(destination.Slice(offset + 4, 4), 0f);
                    WriteFloatLE(destination.Slice(offset + 8, 4), 0f);
                    continue;
                }
                if (!IsFinite(unityJoints[i]))
                    return false;
                var ovr = ToOpenVrPosition(unityJoints[i]);
                WriteFloatLE(destination.Slice(offset, 4), ovr.x);
                WriteFloatLE(destination.Slice(offset + 4, 4), ovr.y);
                WriteFloatLE(destination.Slice(offset + 8, 4), ovr.z);
            }
            return true;
        }

        public static bool TryDeserializeHandPose(ReadOnlySpan<byte> source, out uint sequence, out bool isTracked,
            out bool isRightHand, out float pinchDistance, out float pinchRatio, Vector3[] outOpenVrJoints)
        {
            sequence = 0;
            isTracked = false;
            isRightHand = false;
            pinchDistance = 0f;
            pinchRatio = 0f;
            if (source.Length < HandPacketBytes || outOpenVrJoints == null || outOpenVrJoints.Length < HandJointCount)
                return false;

            var magic = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4));
            var version = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(4, 2));
            var type = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(6, 2));
            if (magic != Magic || version != ProtocolVersion || type != PacketTypeHandPose)
                return false;

            sequence = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(8, 4));
            isTracked = source[12] != 0;
            isRightHand = source[13] != 0;
            var count = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(14, 2));
            if (count != HandJointCount)
                return false;

            pinchDistance = ReadFloatLE(source.Slice(16, 4));
            pinchRatio = ReadFloatLE(source.Slice(20, 4));
            if (!IsFinite(pinchDistance) || !IsFinite(pinchRatio))
                return false;

            for (var i = 0; i < HandJointCount; i++)
            {
                var offset = 24 + i * 12;
                var j = new Vector3(
                    ReadFloatLE(source.Slice(offset, 4)),
                    ReadFloatLE(source.Slice(offset + 4, 4)),
                    ReadFloatLE(source.Slice(offset + 8, 4)));
                if (!IsFinite(j))
                    return false;
                outOpenVrJoints[i] = j;
            }
            return true;
        }

        // Parses "ip", "ip:port", or bracketed IPv6 "[::1]:port" input.
        public static bool TryParseHostPort(string input, int fallbackPort, out string ip, out int port, out string error)
        {
            ip = null;
            port = fallbackPort;
            if (string.IsNullOrWhiteSpace(input))
            {
                error = "IP address is empty";
                return false;
            }

            var trimmed = input.Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                var closeIdx = trimmed.IndexOf(']');
                if (closeIdx <= 1)
                {
                    error = $"Invalid IPv6 bracket format: {input}";
                    return false;
                }
                ip = trimmed.Substring(1, closeIdx - 1).Trim();
                var rest = trimmed.Substring(closeIdx + 1).Trim();
                if (rest.StartsWith(":", StringComparison.Ordinal))
                {
                    var portText = rest.Substring(1).Trim();
                    if (!int.TryParse(portText, out port))
                    {
                        error = $"Invalid port: {portText}";
                        return false;
                    }
                }
                else if (rest.Length > 0)
                {
                    error = $"Unexpected trailing text: {rest}";
                    return false;
                }
            }
            else
            {
                var colon = trimmed.LastIndexOf(':');
                if (colon > 0 && trimmed.IndexOf(':') == colon)
                {
                    ip = trimmed.Substring(0, colon).Trim();
                    var portText = trimmed.Substring(colon + 1).Trim();
                    if (!int.TryParse(portText, out port))
                    {
                        error = $"Invalid port: {portText}";
                        return false;
                    }
                }
                else
                {
                    ip = trimmed;
                }
            }

            return TryValidateEndpoint(ip, port, out _, out error);
        }

        // Validates that the target endpoint is a literal private/loopback/link-local unicast IP
        // (preventing DNS leaks, broadcast, multicast, or accidental WAN pose transmission)
        // and a valid user-space UDP port.
        public static bool TryValidateEndpoint(string ipText, int port, out IPAddress address, out string error,
            bool allowPublicIp = false)
        {
            address = null;
            if (string.IsNullOrWhiteSpace(ipText))
            {
                error = "IP address is empty";
                return false;
            }
            if (!IPAddress.TryParse(ipText.Trim(), out address) ||
                (address.AddressFamily != AddressFamily.InterNetwork &&
                 address.AddressFamily != AddressFamily.InterNetworkV6))
            {
                address = null;
                error = $"Invalid IP: {ipText}";
                return false;
            }
            if (IPAddress.Any.Equals(address) || IPAddress.IPv6Any.Equals(address) ||
                IPAddress.Broadcast.Equals(address) || IsMulticast(address))
            {
                address = null;
                error = $"Unsupported address: {ipText}";
                return false;
            }
            if (!allowPublicIp && !IsLocalOrPrivate(address))
            {
                address = null;
                error = $"Only LAN/loopback IPs allowed: {ipText}";
                return false;
            }
            if (port < MinPort || port > MaxPort)
            {
                error = $"Port {port} out of range ({MinPort}-{MaxPort})";
                return false;
            }
            error = null;
            return true;
        }

        public static bool IsLocalOrPrivate(IPAddress address)
        {
            if (IPAddress.IsLoopback(address))
                return true;
            var b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork && b.Length == 4)
            {
                if (b[0] == 10 || b[0] == 127)
                    return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    return true;
                if (b[0] == 192 && b[1] == 168)
                    return true;
                if (b[0] == 169 && b[1] == 254)
                    return true;
                return false;
            }
            if (address.AddressFamily == AddressFamily.InterNetworkV6 && b.Length == 16)
            {
                if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
                    return true;
                // Unique local IPv6 (fc00::/7)
                return (b[0] & 0xFE) == 0xFC;
            }
            return false;
        }

        static bool IsMulticast(IPAddress address)
        {
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
                return address.IsIPv6Multicast;
            var bytes = address.GetAddressBytes();
            return bytes.Length == 4 && bytes[0] >= 224 && bytes[0] <= 239;
        }
    }

    // Adaptive One-Euro filter for 6DoF head position & rotation: suppresses ARKit micro-jitter
    // when holding still while keeping near-zero lag during fast head turns.
    public sealed class OneEuroPoseFilter
    {
        readonly float m_PosMinCutoff;
        readonly float m_PosBeta;
        readonly float m_RotMinCutoff;
        readonly float m_RotBeta;
        readonly float m_DCutoff;

        bool m_Initialized;
        double m_LastTime;
        Vector3 m_Pos;
        Vector3 m_PosDeriv;
        Quaternion m_Rot = Quaternion.identity;
        float m_RotSpeed;

        public OneEuroPoseFilter(float posMinCutoff = 2.0f, float posBeta = 25.0f,
            float rotMinCutoff = 3.5f, float rotBeta = 35.0f, float dCutoff = 1.0f)
        {
            m_PosMinCutoff = posMinCutoff;
            m_PosBeta = posBeta;
            m_RotMinCutoff = rotMinCutoff;
            m_RotBeta = rotBeta;
            m_DCutoff = dCutoff;
        }

        public void Reset()
        {
            m_Initialized = false;
            m_PosDeriv = Vector3.zero;
            m_RotSpeed = 0f;
        }

        public void Filter(Vector3 rawPos, Quaternion rawRot, double timeSec, out Vector3 outPos, out Quaternion outRot)
        {
            rawRot = PcVrProtocol.NormalizeOrIdentity(rawRot);
            if (!m_Initialized)
            {
                m_Initialized = true;
                m_LastTime = timeSec;
                m_Pos = rawPos;
                m_PosDeriv = Vector3.zero;
                m_Rot = rawRot;
                m_RotSpeed = 0f;
                outPos = rawPos;
                outRot = rawRot;
                return;
            }

            double dtD = timeSec - m_LastTime;
            if (dtD <= 1e-5)
            {
                outPos = m_Pos;
                outRot = m_Rot;
                return;
            }
            float dt = Mathf.Clamp((float)dtD, 1e-4f, 0.1f);
            m_LastTime = timeSec;

            // Position One-Euro
            Vector3 dPos = (rawPos - m_Pos) / dt;
            m_PosDeriv = Vector3.Lerp(m_PosDeriv, dPos, Alpha(m_DCutoff, dt));
            float posCutoff = m_PosMinCutoff + m_PosBeta * m_PosDeriv.magnitude;
            m_Pos = Vector3.Lerp(m_Pos, rawPos, Alpha(posCutoff, dt));

            // Rotation One-Euro (shortest-arc SLERP)
            if (Quaternion.Dot(m_Rot, rawRot) < 0f)
                rawRot = new Quaternion(-rawRot.x, -rawRot.y, -rawRot.z, -rawRot.w);
            float angRad = Quaternion.Angle(m_Rot, rawRot) * Mathf.Deg2Rad;
            float dRot = angRad / dt;
            m_RotSpeed = Mathf.Lerp(m_RotSpeed, dRot, Alpha(m_DCutoff, dt));
            float rotCutoff = m_RotMinCutoff + m_RotBeta * m_RotSpeed;
            m_Rot = Quaternion.Slerp(m_Rot, rawRot, Alpha(rotCutoff, dt));

            outPos = m_Pos;
            outRot = m_Rot;
        }

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(cutoff, 0.01f));
            return 1f / (1f + tau / dt);
        }
    }
}
