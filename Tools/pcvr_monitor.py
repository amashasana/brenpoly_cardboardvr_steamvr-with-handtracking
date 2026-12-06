#!/usr/bin/env python3
"""CardboardXR PCVR UDP Monitor (Head 6DoF + Dual-Hand 21-Joint Tracking).

Zero-dependency Python 3 diagnostic tool styled after Apple visionOS / iOS dark glass,
listening on UDP port 9946 (by default) over IPv4 or IPv6 to display live 6DoF head
tracking (28B raw or 40B framed) alongside Left/Right 21-joint hand tracking (276B framed).

Usage:
    python Tools/pcvr_monitor.py                    # Launch visionOS-style GUI
    python Tools/pcvr_monitor.py --cli              # Terminal-only readout
    python Tools/pcvr_monitor.py --allow-ip 192.168.1.50
    python Tools/pcvr_monitor.py --font-scale 1.25  # Larger accessible fonts
    python Tools/pcvr_monitor.py --self-test        # Run built-in protocol & loopback tests
"""

from __future__ import annotations

import argparse
import dataclasses
import ipaddress
import math
import platform
import socket
import struct
import sys
import threading
import time
from typing import Dict, List, Optional, Tuple

MAGIC = 0x50435652  # "PCVR"
PROTOCOL_VERSION = 1
PACKET_HEAD_POSE = 1
PACKET_HAND_POSE = 2

RAW_HEAD_BYTES = 28
FRAMED_HEAD_BYTES = 40
HAND_JOINT_COUNT = 21
HAND_BYTES = 276

HAND_BONES: Tuple[Tuple[int, int], ...] = (
    (0, 1), (1, 2), (2, 3), (3, 4),        # Thumb
    (0, 5), (5, 6), (6, 7), (7, 8),        # Index
    (0, 9), (9, 10), (10, 11), (11, 12),   # Middle
    (0, 13), (13, 14), (14, 15), (15, 16), # Ring
    (0, 17), (17, 18), (18, 19), (19, 20), # Pinky
    (5, 9), (9, 13), (13, 17),             # Palm arch
)


@dataclasses.dataclass
class HeadState:
    pos: Tuple[float, float, float] = (0.0, 0.0, 0.0)
    quat: Tuple[float, float, float, float] = (0.0, 0.0, 0.0, 1.0)
    sequence: int = 0
    packet_format: str = "None"
    packets: int = 0
    dropped_seq: int = 0
    last_seen: float = 0.0


@dataclasses.dataclass
class HandState:
    tracked: bool = False
    is_right: bool = True
    pinch_distance: float = 0.0
    pinch_ratio: float = 1.0
    joints: List[Tuple[float, float, float]] = dataclasses.field(
        default_factory=lambda: [(0.0, 0.0, 0.0)] * HAND_JOINT_COUNT
    )
    sequence: int = 0
    packets: int = 0
    last_seen: float = 0.0


def normalize_ip(ip_text: str) -> ipaddress._BaseAddress:
    addr = ipaddress.ip_address(ip_text.split("%", 1)[0].strip())
    if isinstance(addr, ipaddress.IPv6Address) and addr.ipv4_mapped is not None:
        return addr.ipv4_mapped
    return addr


def _all_finite(values: Tuple[float, ...]) -> bool:
    return all(math.isfinite(v) for v in values)


def decode_head_raw(data: bytes) -> Optional[Tuple[Tuple[float, float, float], Tuple[float, float, float, float]]]:
    if len(data) != RAW_HEAD_BYTES:
        return None
    vals = struct.unpack("<7f", data)
    if not _all_finite(vals):
        return None
    return (vals[0], vals[1], vals[2]), (vals[3], vals[4], vals[5], vals[6])


def decode_head_framed(
    data: bytes,
) -> Optional[Tuple[int, Tuple[float, float, float], Tuple[float, float, float, float]]]:
    if len(data) != FRAMED_HEAD_BYTES:
        return None
    magic, ver, ptype, seq = struct.unpack("<IHHI", data[:12])
    if magic != MAGIC or ver != PROTOCOL_VERSION or ptype != PACKET_HEAD_POSE:
        return None
    vals = struct.unpack("<7f", data[12:])
    if not _all_finite(vals):
        return None
    return seq, (vals[0], vals[1], vals[2]), (vals[3], vals[4], vals[5], vals[6])


def decode_hand_framed(
    data: bytes,
) -> Optional[Tuple[int, bool, bool, float, float, List[Tuple[float, float, float]]]]:
    if len(data) != HAND_BYTES:
        return None
    magic, ver, ptype, seq, tracked, is_right, count, pinch_dist, pinch_ratio = struct.unpack(
        "<IHHIBBHff", data[:24]
    )
    if magic != MAGIC or ver != PROTOCOL_VERSION or ptype != PACKET_HAND_POSE or count != HAND_JOINT_COUNT:
        return None
    if not math.isfinite(pinch_dist) or not math.isfinite(pinch_ratio):
        return None
    flat = struct.unpack(f"<{HAND_JOINT_COUNT * 3}f", data[24:])
    if not _all_finite(flat):
        return None
    joints = [(flat[i * 3], flat[i * 3 + 1], flat[i * 3 + 2]) for i in range(HAND_JOINT_COUNT)]
    return seq, bool(tracked), bool(is_right), pinch_dist, pinch_ratio, joints


def quat_to_euler_deg(q: Tuple[float, float, float, float]) -> Tuple[float, float, float]:
    """Convert OpenVR (qx, qy, qz, qw) quaternion to (pitch, yaw, roll) in degrees."""
    qx, qy, qz, qw = q
    sinr_cosp = 2.0 * (qw * qx + qy * qz)
    cosr_cosp = 1.0 - 2.0 * (qx * qx + qy * qy)
    pitch = math.degrees(math.atan2(sinr_cosp, cosr_cosp))

    sinp = max(-1.0, min(1.0, 2.0 * (qw * qy - qz * qx)))
    yaw = math.degrees(math.asin(sinp))

    siny_cosp = 2.0 * (qw * qz + qx * qy)
    cosy_cosp = 1.0 - 2.0 * (qy * qy + qz * qz)
    roll = math.degrees(math.atan2(siny_cosp, cosy_cosp))
    return pitch, yaw, roll


class UdpReceiver:
    def __init__(self, bind_ip: str, port: int, allow_ip: Optional[str] = None) -> None:
        self.bind_ip = bind_ip
        self.port = port
        self.allow_ip = normalize_ip(allow_ip) if allow_ip else None
        self.lock = threading.Lock()
        self.head = HeadState()
        self.hands: Dict[str, HandState] = {"L": HandState(is_right=False), "R": HandState(is_right=True)}
        self.senders: Dict[str, float] = {}
        self.unknown_packets = 0
        self.rejected_packets = 0
        self.last_sender = ""
        self._stop = threading.Event()
        self._sock: Optional[socket.socket] = None
        self._thread: Optional[threading.Thread] = None

    def start(self) -> None:
        family = socket.AF_INET6 if ":" in self.bind_ip else socket.AF_INET
        self._sock = socket.socket(family, socket.SOCK_DGRAM)
        self._sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self._sock.bind((self.bind_ip, self.port))
        self._sock.settimeout(0.25)
        self._thread = threading.Thread(target=self._loop, daemon=True)
        self._thread.start()

    def stop(self) -> None:
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=1.0)
        if self._sock is not None:
            try:
                self._sock.close()
            except OSError:
                pass

    def reset_counters(self) -> None:
        with self.lock:
            self.head.packets = 0
            self.head.dropped_seq = 0
            for h in self.hands.values():
                h.packets = 0
            self.unknown_packets = 0
            self.rejected_packets = 0

    def _loop(self) -> None:
        assert self._sock is not None
        while not self._stop.is_set():
            try:
                data, addr = self._sock.recvfrom(1024)
            except socket.timeout:
                continue
            except OSError:
                break

            sender_ip = addr[0]
            if self.allow_ip is not None:
                try:
                    if normalize_ip(sender_ip) != self.allow_ip:
                        with self.lock:
                            self.rejected_packets += 1
                        continue
                except ValueError:
                    with self.lock:
                        self.rejected_packets += 1
                    continue

            now = time.monotonic()
            with self.lock:
                self.last_sender = f"{sender_ip}:{addr[1]}"
                self.senders[sender_ip] = now

                head_raw = decode_head_raw(data)
                if head_raw is not None:
                    self.head.pos, self.head.quat = head_raw
                    self.head.packet_format = "28B Raw"
                    self.head.packets += 1
                    self.head.last_seen = now
                    continue

                head_framed = decode_head_framed(data)
                if head_framed is not None:
                    seq, pos, quat = head_framed
                    if self.head.sequence > 0 and seq > self.head.sequence + 1:
                        self.head.dropped_seq += seq - self.head.sequence - 1
                    self.head.sequence = seq
                    self.head.pos, self.head.quat = pos, quat
                    self.head.packet_format = "40B Framed"
                    self.head.packets += 1
                    self.head.last_seen = now
                    continue

                hand_framed = decode_hand_framed(data)
                if hand_framed is not None:
                    seq, tracked, is_right, dist, ratio, joints = hand_framed
                    key = "R" if is_right else "L"
                    target = self.hands[key]
                    target.sequence = seq
                    target.tracked = tracked
                    target.is_right = is_right
                    target.pinch_distance = dist
                    target.pinch_ratio = ratio
                    target.joints = joints
                    target.packets += 1
                    target.last_seen = now
                    continue

                self.unknown_packets += 1

    def snapshot(self) -> Tuple[HeadState, Dict[str, HandState], str, int, int]:
        with self.lock:
            hands_copy = {
                k: dataclasses.replace(v, joints=list(v.joints)) for k, v in self.hands.items()
            }
            return (
                dataclasses.replace(self.head),
                hands_copy,
                self.last_sender,
                self.unknown_packets,
                self.rejected_packets,
            )


def run_cli(receiver: UdpReceiver) -> int:
    print(f"Listening for CardboardXR UDP on {receiver.bind_ip}:{receiver.port} (Ctrl+C to quit)")
    prev_head_pkts = 0
    prev_hand_pkts = 0
    last_t = time.monotonic()
    try:
        while True:
            time.sleep(0.25)
            now = time.monotonic()
            dt = max(1e-3, now - last_t)
            head, hands, sender, unknown, rejected = receiver.snapshot()
            total_hand_pkts = hands["L"].packets + hands["R"].packets
            head_hz = (head.packets - prev_head_pkts) / dt
            hand_hz = (total_hand_pkts - prev_hand_pkts) / dt
            prev_head_pkts = head.packets
            prev_hand_pkts = total_hand_pkts
            last_t = now

            pitch, yaw, roll = quat_to_euler_deg(head.quat)
            active_parts = []
            for side, h in hands.items():
                if h.tracked and (now - h.last_seen) < 1.0:
                    pinched = "PINCH" if h.pinch_ratio < 0.4 else "OPEN"
                    active_parts.append(f"{side}:{pinched} {h.pinch_distance*100:.1f}cm")

            sys.stdout.write(
                f"\r[{sender or 'waiting'}] "
                f"HEAD({head.packet_format} {head_hz:5.1f}Hz): "
                f"pos=({head.pos[0]:+.2f},{head.pos[1]:+.2f},{head.pos[2]:+.2f}) "
                f"pyr=({pitch:+.0f},{yaw:+.0f},{roll:+.0f}) | "
                f"HANDS({hand_hz:4.1f}Hz): "
                + (", ".join(active_parts) if active_parts else "idle/off")
                + (f" | unk={unknown}" if unknown else "")
                + (f" | rej={rejected}" if rejected else "")
                + "   "
            )
            sys.stdout.flush()
    except KeyboardInterrupt:
        print("\nStopped.")
        return 0


def _draw_rounded_rect(canvas, x1: float, y1: float, x2: float, y2: float, r: float, **kwargs) -> int:
    pts = [
        x1 + r, y1,
        x2 - r, y1,
        x2, y1,
        x2, y1 + r,
        x2, y2 - r,
        x2, y2,
        x2 - r, y2,
        x1 + r, y2,
        x1, y2,
        x1, y2 - r,
        x1, y1 + r,
        x1, y1,
    ]
    return canvas.create_polygon(pts, smooth=True, **kwargs)


def run_gui(receiver: UdpReceiver, font_scale: float = 1.0) -> int:
    import tkinter as tk

    sys_name = platform.system()
    sans = "Segoe UI" if sys_name == "Windows" else ("SF Pro Display" if sys_name == "Darwin" else "DejaVu Sans")
    mono = "Consolas" if sys_name == "Windows" else ("SF Mono" if sys_name == "Darwin" else "DejaVu Sans Mono")

    def sz(base: int) -> int:
        return max(8, int(round(base * font_scale)))

    # Apple visionOS / iOS frosted dark palette
    bg_root = "#090B10"
    bg_card = "#151923"
    bg_inner = "#0F121A"
    border_glass = "#272D3D"
    text_primary = "#F5F7FA"
    text_muted = "#8E96A8"
    accent_blue = "#0A84FF"
    accent_cyan = "#64D2FF"
    accent_mint = "#30D158"
    accent_amber = "#FF9F0A"
    accent_gold = "#FFD60A"

    root = tk.Tk()
    root.title(f"CardboardXR Spatial Monitor — UDP :{receiver.port}")
    root.configure(bg=bg_root)
    root.geometry("980x580")
    root.minsize(780, 460)

    # Top visionOS-style floating header bar
    top = tk.Frame(root, bg=bg_root)
    top.pack(fill="x", padx=20, pady=(16, 8))

    title_col = tk.Frame(top, bg=bg_root)
    title_col.pack(side="left")
    tk.Label(title_col, text="CardboardXR  ·  PCVR Spatial Monitor", fg=text_primary, bg=bg_root,
             font=(sans, sz(15), "bold")).pack(anchor="w")
    sub_var = tk.StringVar(value=f"Listening on {receiver.bind_ip}:{receiver.port}  •  Waiting for iPhone/Android...")
    tk.Label(title_col, textvariable=sub_var, fg=text_muted, bg=bg_root, font=(sans, sz(10))).pack(anchor="w")

    btn_row = tk.Frame(top, bg=bg_root)
    btn_row.pack(side="right")

    status_pill = tk.Label(btn_row, text="  ● IDLE  ", fg=accent_amber, bg="#1F2430",
                           font=(sans, sz(9), "bold"), padx=10, pady=5)
    status_pill.pack(side="left", padx=(0, 8))

    tk.Button(btn_row, text="Reset", command=receiver.reset_counters, bg="#1F2430", fg=text_primary,
              activebackground="#2B3242", activeforeground=text_primary, relief="flat", bd=0,
              font=(sans, sz(9), "bold"), padx=12, pady=5, cursor="hand2").pack(side="left", padx=(0, 6))

    tk.Button(btn_row, text="Quit", command=root.destroy, bg="#1F2430", fg=text_muted,
              activebackground="#2B3242", activeforeground=text_primary, relief="flat", bd=0,
              font=(sans, sz(9), "bold"), padx=12, pady=5, cursor="hand2").pack(side="left")

    # Main dual glass-card area
    cards = tk.Frame(root, bg=bg_root)
    cards.pack(fill="both", expand=True, padx=20, pady=(4, 18))

    # Left Card: 6DoF Head
    left_card = tk.Frame(cards, bg=bg_card, highlightbackground=border_glass, highlightthickness=1)
    left_card.pack(side="left", fill="both", expand=True, padx=(0, 10))

    left_hdr = tk.Frame(left_card, bg=bg_card)
    left_hdr.pack(fill="x", padx=16, pady=(14, 4))
    tk.Label(left_hdr, text="6DoF Head Tracking", fg=text_primary, bg=bg_card,
             font=(sans, sz(12), "bold")).pack(side="left")
    head_badge = tk.Label(left_hdr, text="0.0 Hz", fg=accent_cyan, bg="#1B2638",
                          font=(mono, sz(9), "bold"), padx=8, pady=2)
    head_badge.pack(side="right")

    head_pos_var = tk.StringVar(value="Pos   X +0.000   Y +0.000   Z +0.000 m")
    head_rot_var = tk.StringVar(value="Rot   P  +0.0°   Y  +0.0°   R  +0.0°")
    tk.Label(left_card, textvariable=head_pos_var, fg=text_muted, bg=bg_card, font=(mono, sz(10))).pack(
        anchor="w", padx=16
    )
    tk.Label(left_card, textvariable=head_rot_var, fg=text_muted, bg=bg_card, font=(mono, sz(10))).pack(
        anchor="w", padx=16, pady=(0, 8)
    )
    head_canvas = tk.Canvas(left_card, bg=bg_inner, highlightthickness=0)
    head_canvas.pack(fill="both", expand=True, padx=14, pady=(0, 14))

    # Right Card: 21-Joint Hand
    right_card = tk.Frame(cards, bg=bg_card, highlightbackground=border_glass, highlightthickness=1)
    right_card.pack(side="left", fill="both", expand=True, padx=(10, 0))

    right_hdr = tk.Frame(right_card, bg=bg_card)
    right_hdr.pack(fill="x", padx=16, pady=(14, 4))
    tk.Label(right_hdr, text="21-Joint Hand Tracking", fg=text_primary, bg=bg_card,
             font=(sans, sz(12), "bold")).pack(side="left")
    hand_badge = tk.Label(right_hdr, text="OFF / IDLE", fg=text_muted, bg="#1E222E",
                          font=(mono, sz(9), "bold"), padx=8, pady=2)
    hand_badge.pack(side="right")

    hand_meta_var = tk.StringVar(value="Enable Hands: On in CardboardXR to stream 21 joints")
    hand_wrist_var = tk.StringVar(value="Pinch  —   Dist  —   Ratio  —")
    tk.Label(right_card, textvariable=hand_meta_var, fg=text_muted, bg=bg_card, font=(sans, sz(10))).pack(
        anchor="w", padx=16
    )
    tk.Label(right_card, textvariable=hand_wrist_var, fg=text_muted, bg=bg_card, font=(mono, sz(10))).pack(
        anchor="w", padx=16, pady=(0, 8)
    )
    hand_canvas = tk.Canvas(right_card, bg=bg_inner, highlightthickness=0)
    hand_canvas.pack(fill="both", expand=True, padx=14, pady=(0, 14))

    root.bind("<Key-q>", lambda _e: root.destroy())
    root.bind("<Key-c>", lambda _e: receiver.reset_counters())

    state = {"prev_head": 0, "prev_hand": 0, "last_t": time.monotonic()}

    def refresh() -> None:
        now = time.monotonic()
        dt = max(1e-3, now - state["last_t"])
        head, hands, sender, unknown, rejected = receiver.snapshot()
        total_hand_pkts = hands["L"].packets + hands["R"].packets
        if dt >= 0.20:
            head_hz = (head.packets - state["prev_head"]) / dt
            hand_hz = (total_hand_pkts - state["prev_hand"]) / dt
            state["prev_head"] = head.packets
            state["prev_hand"] = total_hand_pkts
            state["last_t"] = now

            head_live = (now - head.last_seen) < 1.0
            active_hands = [(side, h) for side, h in hands.items() if h.tracked and (now - h.last_seen) < 1.0]

            if head_live:
                status_pill.configure(text="  ● LIVE  ", fg=accent_mint, bg="#14291E")
            else:
                status_pill.configure(text="  ● IDLE  ", fg=accent_amber, bg="#2B2112")

            sub_var.set(
                f"UDP :{receiver.port}  •  Sender: {sender or 'waiting'}  •  "
                f"Format: {head.packet_format}  •  Drops: {head.dropped_seq}"
                + (f"  •  Unk: {unknown}" if unknown else "")
                + (f"  •  Rej: {rejected}" if rejected else "")
            )
            head_badge.configure(
                text=f"{head_hz:5.1f} Hz" if head_live else "IDLE",
                fg=accent_cyan if head_live else text_muted,
            )
            pitch, yaw, roll = quat_to_euler_deg(head.quat)
            head_pos_var.set(f"Pos   X {head.pos[0]:+.3f}   Y {head.pos[1]:+.3f}   Z {head.pos[2]:+.3f} m")
            head_rot_var.set(f"Rot   P {pitch:+5.1f}°   Y {yaw:+5.1f}°   R {roll:+5.1f}°")

            if active_hands:
                hand_badge.configure(text=f"{hand_hz:4.1f} Hz", fg=accent_mint, bg="#14291E")
                side_str = " + ".join("Right" if s == "R" else "Left" for s, _ in active_hands)
                primary = active_hands[0][1]
                pinch_str = "PINCHED" if primary.pinch_ratio < 0.4 else "Open"
                hand_meta_var.set(f"Active: {side_str} Hand  •  Packets: {total_hand_pkts}")
                hand_wrist_var.set(
                    f"Pinch  {pinch_str}   Dist {primary.pinch_distance*100:4.1f} cm   Ratio {primary.pinch_ratio:.2f}"
                )
            else:
                hand_badge.configure(text="OFF / IDLE", fg=text_muted, bg="#1E222E")
                hand_meta_var.set("Enable Hands: On in CardboardXR to stream 21 joints")
                hand_wrist_var.set("Pinch  —   Dist  —   Ratio  —")

            # Draw sleek radar view for Head XZ
            head_canvas.delete("all")
            w = max(120, head_canvas.winfo_width())
            h = max(120, head_canvas.winfo_height())
            cx, cy = w / 2, h / 2
            _draw_rounded_rect(head_canvas, 2, 2, w - 2, h - 2, 16, fill=bg_inner, outline="#1F2430")
            for rad in (40, 80, 120):
                head_canvas.create_oval(cx - rad, cy - rad, cx + rad, cy + rad, outline="#1E2433", width=1)
            head_canvas.create_line(cx, 16, cx, h - 16, fill="#1B202C", dash=(2, 4))
            head_canvas.create_line(16, cy, w - 16, cy, fill="#1B202C", dash=(2, 4))

            hx = max(20, min(w - 20, cx + head.pos[0] * 80.0))
            hy = max(20, min(h - 20, cy + head.pos[2] * 80.0))
            yaw_rad = math.radians(yaw)
            # Subtle FOV cone
            cone_len = 46.0
            a1 = yaw_rad - 0.45
            a2 = yaw_rad + 0.45
            head_canvas.create_polygon(
                hx, hy,
                hx - math.sin(a1) * cone_len, hy - math.cos(a1) * cone_len,
                hx - math.sin(a2) * cone_len, hy - math.cos(a2) * cone_len,
                fill="#142942", outline=""
            )
            fx = hx - math.sin(yaw_rad) * 32.0
            fy = hy - math.cos(yaw_rad) * 32.0
            head_canvas.create_line(hx, hy, fx, fy, fill=accent_cyan, width=2.5, arrow=tk.LAST)
            head_canvas.create_oval(hx - 9, hy - 9, hx + 9, hy + 9, fill=accent_blue, outline="#CFE8FF", width=2)

            # Draw 21-joint hand skeleton(s)
            hand_canvas.delete("all")
            hw = max(120, hand_canvas.winfo_width())
            hh = max(120, hand_canvas.winfo_height())
            _draw_rounded_rect(hand_canvas, 2, 2, hw - 2, hh - 2, 16, fill=bg_inner, outline="#1F2430")
            if active_hands:
                for side, h_state in active_hands:
                    xs = [j[0] for j in h_state.joints]
                    ys = [j[1] for j in h_state.joints]
                    span = max(0.15, max(max(xs) - min(xs), max(ys) - min(ys)))
                    scale = min(hw, hh) * 0.68 / span
                    mx = (max(xs) + min(xs)) / 2.0
                    my = (max(ys) + min(ys)) / 2.0
                    pts = [(hw / 2 + (j[0] - mx) * scale, hh / 2 - (j[1] - my) * scale) for j in h_state.joints]
                    bone_col = accent_mint if side == "R" else accent_cyan
                    for a, b in HAND_BONES:
                        hand_canvas.create_line(pts[a][0], pts[a][1], pts[b][0], pts[b][1], fill=bone_col, width=2.2)
                    for idx, (px, py) in enumerate(pts):
                        is_tip = idx in (4, 8)
                        r = 5.5 if is_tip else 3.2
                        col = accent_gold if is_tip and h_state.pinch_ratio < 0.4 else "#E6F4EA"
                        hand_canvas.create_oval(px - r, py - r, px + r, py + r, fill=col, outline="")
                    if h_state.pinch_ratio < 0.4:
                        px4, py4 = pts[4]
                        px8, py8 = pts[8]
                        mx_p, my_p = (px4 + px8) / 2.0, (py4 + py8) / 2.0
                        hand_canvas.create_oval(mx_p - 12, my_p - 12, mx_p + 12, my_p + 12, outline=accent_amber, width=2)
            else:
                hand_canvas.create_text(hw / 2, hh / 2, text="No active hand stream", fill=text_muted, font=(sans, sz(11)))

        root.after(40, refresh)

    root.after(40, refresh)
    root.mainloop()
    return 0


def run_self_test() -> int:
    raw = struct.pack("<7f", 0.1, 1.6, -0.4, -0.1, 0.2, 0.3, 0.9)
    res_raw = decode_head_raw(raw)
    assert res_raw is not None and math.isclose(res_raw[0][1], 1.6, rel_tol=1e-5)

    framed = struct.pack("<IHHI7f", MAGIC, PROTOCOL_VERSION, PACKET_HEAD_POSE, 7, 0.2, 1.5, -0.3, 0.0, 0.0, 0.0, 1.0)
    res_framed = decode_head_framed(framed)
    assert res_framed is not None and res_framed[0] == 7

    joints = [v for i in range(HAND_JOINT_COUNT) for v in (0.01 * i, 1.2 + 0.005 * i, -0.35)]
    hand_r = struct.pack(f"<IHHIBBHff{HAND_JOINT_COUNT * 3}f", MAGIC, PROTOCOL_VERSION, PACKET_HAND_POSE, 12, 1, 1, HAND_JOINT_COUNT, 0.018, 0.25, *joints)
    hand_l = struct.pack(f"<IHHIBBHff{HAND_JOINT_COUNT * 3}f", MAGIC, PROTOCOL_VERSION, PACKET_HAND_POSE, 13, 1, 0, HAND_JOINT_COUNT, 0.032, 0.65, *joints)
    assert len(hand_r) == HAND_BYTES and len(hand_l) == HAND_BYTES
    res_hand = decode_hand_framed(hand_r)
    assert res_hand is not None and res_hand[0] == 12 and res_hand[1] and res_hand[2] and len(res_hand[5]) == 21

    nan_raw = struct.pack("<7f", float("nan"), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0)
    assert decode_head_raw(nan_raw) is None

    rx = UdpReceiver("127.0.0.1", 0, allow_ip="127.0.0.1")
    rx.start()
    try:
        assert rx._sock is not None
        port = rx._sock.getsockname()[1]
        tx = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        tx.sendto(framed, ("127.0.0.1", port))
        tx.sendto(hand_r, ("127.0.0.1", port))
        tx.sendto(hand_l, ("127.0.0.1", port))
        tx.close()
        time.sleep(0.15)
        h_state, hands, _, unk, rej = rx.snapshot()
        assert h_state.packets == 1 and h_state.sequence == 7
        assert hands["R"].packets == 1 and hands["R"].tracked and len(hands["R"].joints) == 21
        assert hands["L"].packets == 1 and hands["L"].tracked and not hands["L"].is_right
        assert unk == 0 and rej == 0
        # Verify normalized IPv4-mapped IPv6 matching and reset_counters
        assert normalize_ip("::ffff:127.0.0.1") == normalize_ip("127.0.0.1")
        rx.reset_counters()
        h2, hands2, _, u2, r2 = rx.snapshot()
        assert h2.packets == 0 and hands2["R"].packets == 0 and u2 == 0 and r2 == 0
        p, y, r = quat_to_euler_deg((0.0, 0.0, 0.0, 1.0))
        assert abs(p) < 1e-6 and abs(y) < 1e-6 and abs(r) < 1e-6
    finally:
        rx.stop()

    print("pcvr_monitor.py self-test PASSED (7/7 checks).")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="CardboardXR PCVR UDP Monitor (Head + Dual-Hand Tracking)")
    parser.add_argument("--bind", default="0.0.0.0", help="Local IPv4/IPv6 to bind (default: 0.0.0.0)")
    parser.add_argument("--port", type=int, default=9946, help="UDP port to listen on (default: 9946)")
    parser.add_argument("--allow-ip", default=None, help="Optional: only accept packets from this phone IP")
    parser.add_argument("--font-scale", type=float, default=1.0, help="Scale GUI fonts for accessibility (default: 1.0)")
    parser.add_argument("--cli", action="store_true", help="Run in terminal-only mode instead of GUI")
    parser.add_argument("--self-test", action="store_true", help="Run built-in protocol and loopback tests")
    args = parser.parse_args()

    if args.self_test:
        return run_self_test()

    receiver = UdpReceiver(args.bind, args.port, allow_ip=args.allow_ip)
    receiver.start()
    try:
        if args.cli:
            return run_cli(receiver)
        try:
            return run_gui(receiver, font_scale=max(0.75, min(2.5, args.font_scale)))
        except Exception as exc:
            print(f"GUI unavailable ({exc}); falling back to --cli mode.")
            return run_cli(receiver)
    finally:
        receiver.stop()


if __name__ == "__main__":
    raise SystemExit(main())
