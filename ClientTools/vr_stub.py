#!/usr/bin/env python3
"""EOSAT-1 VR test stub — serves the smo-vr/1 interface without the simulator.

Stand-alone, standard library only (Python 3.8+). Copy this one file to any
laptop and every VR team can develop against the SAME data the real
simulator produces (docs/VR_INTERFACE_ICD.md).

What it does
  * serves smo-vr/1 over TCP (newline-delimited JSON, default port 8100) and
    WebSocket (default port 8101, path /vr) — the simulator's two transports
  * generates a scripted, physically consistent one-orbit story: tumbling
    after separation -> detumble -> antenna deployment -> nadir acquisition
    -> both solar wings deploy -> eclipse -> an off-nadir imaging slew
  * or replays a recorded file (--replay FILE.ndjson), e.g. the sample file
    or a recording made from the real simulator with vr_client_example.py
  * records every reply a headset sends back (the optional status line) to a
    .jsonl log, and prints a live link table
  * --chaos deliberately misbehaves (bad lines, unknown fields, stalls,
    duplicate frames) so you can prove your client is robust
  * --write-sample DIR writes the flat sample files (NDJSON + CSV)

Examples
  python3 vr_stub.py                       # story, real time, 1 Hz (like the sim)
  python3 vr_stub.py --speed 10 --rate 10  # 10x faster, smooth 10 Hz frames
  python3 vr_stub.py --story nominal       # skip LEOP, start deployed + nadir
  python3 vr_stub.py --replay sample_vr_frames.ndjson
  python3 vr_stub.py --chaos
  python3 vr_stub.py --write-sample .

The synthetic orbit is a circular orbit with EOSAT-1's TLE elements (98 deg,
RAAN 120 deg, 15.24 rev/day, epoch 2026-08-20T12:00Z), the simulator's own
sun and sidereal-time formulas, and a cylindrical Earth shadow. The LEOP
timeline is COMPRESSED (the real separation timer alone is 30 min).
"""
from __future__ import annotations

import argparse
import asyncio
import base64
import csv
import hashlib
import json
import math
import os
import random
import struct
import sys
import time
from datetime import datetime, timedelta, timezone
from typing import Callable, Dict, List, Optional, Tuple

SCHEMA = "smo-vr/1"
DEFAULT_TCP_PORT = 8100
DEFAULT_WS_PORT = 8101
KEEPALIVE_S = 1.0
SILENT_AFTER_S = 5.0
MAX_LINE_BYTES = 4096

STATUS_BITS = {0: "RX_OK", 1: "PARSE_OK", 2: "RENDERING", 3: "DATA_FRESH",
               4: "DEPLOY_SHOWN", 5: "FRAMERATE_OK"}
HEALTHY_MASK = 0x000F
CLIENT_STATES = ("OK", "WARN", "ERROR")
HEALTH_ORDER = ("OK", "NO_REPLY", "DEGRADED", "SILENT", "ERROR")

# ── EOSAT-1 orbit (configs/eosat1/orbit.yaml TLE) ────────────────────────
MU = 398600.4418                 # km^3/s^2
EARTH_R_KM = 6371.0              # the simulator's configured radius
EPOCH = datetime(2026, 8, 20, 12, 0, 0, tzinfo=timezone.utc)
INC_DEG = 98.0
RAAN_DEG = 120.0
ARGLAT0_DEG = 0.0                # argp 90 + M 270 = at the ascending node
REV_PER_DAY = 15.24
N_RAD_S = REV_PER_DAY * 2.0 * math.pi / 86400.0
SMA_KM = (MU / N_RAD_S ** 2) ** (1.0 / 3.0)
PERIOD_S = 2.0 * math.pi / N_RAD_S
AU_KM = 149597870.7

GROUND_STATIONS = [  # name, lat, lon (deg); 5 deg mask
    ("Iqaluit", 63.747, -68.518), ("Troll", -72.012, 2.535),
    ("Svalbard", 78.2297, 15.3975), ("Inuvik", 68.3195, -133.5495),
    ("O'Higgins", -63.3211, -57.9008),
]

SPACECRAFT_GEOMETRY = {
    "name": "EOSAT-1",
    "bus_size_m": [0.100, 0.226, 0.366],
    "body_axes": {
        "+X": "along-track (velocity) in nominal nadir pointing",
        "+Y": "cross-track; +Y solar wing; solar-array-drive rotation axis",
        "+Z": "nadir (points at Earth in nominal attitude); imager boresight",
        "-Z": "zenith; zenith star camera and GPS antenna",
    },
    "solar_wings": {
        "mount_faces": ["+Y", "-Y"],
        "deployed_size_m": [0.418, 0.342],
        "note": "each wing = 2 folding 209x342 mm panels; hinged at the "
                "+/-Y face, folded flat against it when STOWED",
    },
    "sada": {
        "axis_body": "+Y",
        "cell_normal_body": "(cos a, 0, sin a) with a = "
                            "deploy.sada_angle_deg; when tracking, "
                            "a = atan2(sun_z, sun_x) in body axes",
    },
    "antenna": {
        "suggested_model": "4 tape-spring UHF elements ~0.5 m, on the -Z "
                           "(zenith) face corners, flush when STOWED",
        "note": "suggestion only; the simulator models deployment state, "
                "not element geometry",
    },
}


# ─────────────────────────────────────────────────────────────────────────
#  Small vector / quaternion helpers (scalar-LAST [x, y, z, w], Hamilton)
# ─────────────────────────────────────────────────────────────────────────

def v_add(a, b): return [a[0] + b[0], a[1] + b[1], a[2] + b[2]]
def v_sub(a, b): return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]
def v_scale(a, k): return [a[0] * k, a[1] * k, a[2] * k]
def v_dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def v_norm(a): return math.sqrt(v_dot(a, a))


def v_cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0]]


def v_unit(a):
    n = v_norm(a)
    return [x / n for x in a] if n > 0 else [0.0, 0.0, 0.0]


def q_mult(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return [aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz]


def q_conj(q): return [-q[0], -q[1], -q[2], q[3]]


def q_norm(q):
    n = math.sqrt(sum(x * x for x in q))
    return [x / n for x in q]


def q_axis_angle(axis, angle_rad):
    u = v_unit(axis)
    s = math.sin(angle_rad / 2.0)
    return [u[0] * s, u[1] * s, u[2] * s, math.cos(angle_rad / 2.0)]


def q_rotate(q, v):
    """Rotate body vector v into ECI with q_body_to_eci."""
    p = q_mult(q_mult(q, [v[0], v[1], v[2], 0.0]), q_conj(q))
    return p[:3]


def q_inv_rotate(q, v):
    """ECI vector -> body."""
    return q_rotate(q_conj(q), v)


def q_from_rows(x, y, z):
    """Quaternion (body->ECI) from body axes expressed in ECI (the rows of
    the ECI->body DCM), same algorithm as smo_common.attitude.dcm_to_quat."""
    C = [x, y, z]
    tr = C[0][0] + C[1][1] + C[2][2]
    if tr > 0:
        S = math.sqrt(tr + 1.0) * 2
        q = [(C[1][2] - C[2][1]) / S, (C[2][0] - C[0][2]) / S,
             (C[0][1] - C[1][0]) / S, 0.25 * S]
    elif C[0][0] > C[1][1] and C[0][0] > C[2][2]:
        S = math.sqrt(1.0 + C[0][0] - C[1][1] - C[2][2]) * 2
        q = [0.25 * S, (C[1][0] + C[0][1]) / S, (C[2][0] + C[0][2]) / S,
             (C[1][2] - C[2][1]) / S]
    elif C[1][1] > C[2][2]:
        S = math.sqrt(1.0 + C[1][1] - C[0][0] - C[2][2]) * 2
        q = [(C[1][0] + C[0][1]) / S, 0.25 * S, (C[2][1] + C[1][2]) / S,
             (C[2][0] - C[0][2]) / S]
    else:
        S = math.sqrt(1.0 + C[2][2] - C[0][0] - C[1][1]) * 2
        q = [(C[2][0] + C[0][2]) / S, (C[2][1] + C[1][2]) / S, 0.25 * S,
             (C[0][1] - C[1][0]) / S]
    q = q_norm(q)
    return q if q[3] >= 0 else [-c for c in q]


def q_slerp(a, b, t):
    d = sum(x * y for x, y in zip(a, b))
    if d < 0:
        b, d = [-x for x in b], -d
    if d > 0.9995:
        return q_norm([x + t * (y - x) for x, y in zip(a, b)])
    th = math.acos(max(-1.0, min(1.0, d)))
    s = math.sin(th)
    wa, wb = math.sin((1 - t) * th) / s, math.sin(t * th) / s
    return [wa * x + wb * y for x, y in zip(a, b)]


def smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


# ─────────────────────────────────────────────────────────────────────────
#  Geometry (the simulator's own formulas)
# ─────────────────────────────────────────────────────────────────────────

def julian_date(utc: datetime) -> float:
    return 2440587.5 + utc.timestamp() / 86400.0


def gmst_rad(jd: float) -> float:
    T = (jd - 2451545.0) / 36525.0
    g = (280.46061837 + 360.98564736629 * (jd - 2451545.0)
         + 0.000387933 * T * T - T * T * T / 38710000.0) % 360.0
    return math.radians(g)


def sun_eci_km(jd: float):
    n = jd - 2451545.0
    L = (280.460 + 0.9856474 * n) % 360.0
    g = math.radians((357.528 + 0.9856003 * n) % 360.0)
    lam = math.radians(L + 1.915 * math.sin(g) + 0.020 * math.sin(2 * g))
    eps = math.radians(23.439 - 0.0000004 * n)
    return [AU_KM * math.cos(lam), AU_KM * math.sin(lam) * math.cos(eps),
            AU_KM * math.sin(lam) * math.sin(eps)]


def orbit_rv(t_s: float):
    """Circular-orbit position (km) and velocity (km/s) in ECI."""
    i, O = math.radians(INC_DEG), math.radians(RAAN_DEG)
    u = math.radians(ARGLAT0_DEG) + N_RAD_S * t_s
    P = [math.cos(O), math.sin(O), 0.0]
    Q = [-math.cos(i) * math.sin(O), math.cos(i) * math.cos(O), math.sin(i)]
    r = v_add(v_scale(P, SMA_KM * math.cos(u)), v_scale(Q, SMA_KM * math.sin(u)))
    vmag = SMA_KM * N_RAD_S
    v = v_add(v_scale(P, -vmag * math.sin(u)), v_scale(Q, vmag * math.cos(u)))
    return r, v


def eci_to_ecef(r, g):
    c, s = math.cos(g), math.sin(g)
    return [c * r[0] + s * r[1], -s * r[0] + c * r[1], r[2]]


def ecef_to_latlon(r):
    lon = math.degrees(math.atan2(r[1], r[0]))
    lat = math.degrees(math.atan2(r[2], math.hypot(r[0], r[1])))
    return lat, lon


def station_elevation(sc_ecef, lat, lon):
    la, lo = math.radians(lat), math.radians(lon)
    gs = [EARTH_R_KM * math.cos(la) * math.cos(lo),
          EARTH_R_KM * math.cos(la) * math.sin(lo), EARTH_R_KM * math.sin(la)]
    rho = v_unit(v_sub(sc_ecef, gs))
    up = v_unit(gs)
    return math.degrees(math.asin(max(-1.0, min(1.0, v_dot(rho, up)))))


def nadir_quat(r, v):
    """LVLH nadir attitude: +Z to Earth, -Y along orbit normal, +X ~ velocity
    (smo_common.attitude.lvlh_dcm)."""
    z = v_unit(v_scale(r, -1.0))
    h = v_cross(r, v)
    y = v_unit(v_scale(h, -1.0))
    x = v_unit(v_cross(y, z))
    return q_from_rows(x, y, z)


# ─────────────────────────────────────────────────────────────────────────
#  The scripted story
# ─────────────────────────────────────────────────────────────────────────

W0_DEG_S = [2.0, -1.5, 1.0]      # separation tumble (body, deg/s)
TUMBLE_END, DETUMBLE_TAU, DETUMBLE_END = 300.0, 150.0, 900.0
ACQ_START, ACQ_END = 900.0, 1200.0
ANTENNA_AT = 600.0
WING_PY = (1300.0, 1330.0)
WING_MY = (1400.0, 1430.0)
SADA_BLEND = (1440.0, 1620.0)
SLEW_OUT = (4300.0, 4400.0)
SLEW_BACK = (4700.0, 4800.0)
SLEW_ROLL_DEG = 25.0
PHASES = [(0.0, "SEPARATION_TIMER"), (300.0, "BOOTLOADER_OPS"),
          (600.0, "LEOP"), (1500.0, "COMMISSIONING"), (2700.0, "NOMINAL")]
Q0 = q_norm([0.3, -0.2, 0.5, 0.78])    # arbitrary attitude at separation


class Story:
    """Pure function of time: body(t) -> one smo-vr/1 state body.

    ``mode``: 'loop' replays the LEOP story every orbit (sim time keeps
    running); 'once' plays it once then stays nominal; 'nominal' starts
    deployed and nadir-pointing.
    """

    def __init__(self, mode: str = "loop", speed: float = 1.0):
        self.mode = mode
        self.speed = speed
        wn = math.radians(v_norm(W0_DEG_S))
        self._axis = v_unit(W0_DEG_S)
        self._wmag = wn

    # story clock
    def _st(self, t: float) -> float:
        if self.mode == "nominal":
            # deployed and nadir from the start; the imaging slew still
            # happens once per orbit
            return max(PHASES[-1][0], t % PERIOD_S)
        if self.mode == "loop":
            return t % PERIOD_S
        return t

    def _tumble_angle(self, st: float) -> float:
        w = self._wmag
        if st <= TUMBLE_END:
            return w * st
        k = min(st, DETUMBLE_END) - TUMBLE_END
        return w * TUMBLE_END + w * DETUMBLE_TAU * (1 - math.exp(-k / DETUMBLE_TAU))

    def _free_q(self, st):
        return q_mult(Q0, q_axis_angle(self._axis, self._tumble_angle(st)))

    def attitude(self, t: float, st: float, r, v):
        """Returns (q_body_to_eci, aocs_mode, pointing)."""
        qn = nadir_quat(r, v)
        if st < ACQ_START:
            mode = "OFF" if st < TUMBLE_END else "DETUMBLE"
            return self._free_q(st), mode, "NADIR"
        if st < ACQ_END:
            s = smoothstep((st - ACQ_START) / (ACQ_END - ACQ_START))
            return q_slerp(self._free_q(ACQ_START), qn, s), "NOMINAL", "NADIR"
        roll = 0.0
        mode, pointing = "NOMINAL", "NADIR"
        if SLEW_OUT[0] <= st < SLEW_BACK[1]:
            if st < SLEW_OUT[1]:
                roll = SLEW_ROLL_DEG * smoothstep(
                    (st - SLEW_OUT[0]) / (SLEW_OUT[1] - SLEW_OUT[0]))
                mode = "SLEW"
            elif st < SLEW_BACK[0]:
                roll, pointing = SLEW_ROLL_DEG, "TARGET_TRACK"
            else:
                roll = SLEW_ROLL_DEG * (1 - smoothstep(
                    (st - SLEW_BACK[0]) / (SLEW_BACK[1] - SLEW_BACK[0])))
                mode = "SLEW"
        q = q_mult(qn, q_axis_angle([1, 0, 0], math.radians(roll)))
        return q, mode, pointing

    @staticmethod
    def _wing(st, window):
        a, b = window
        if st < a:
            return {"state": "STOWED", "fraction": 0.0}
        if st < b:
            return {"state": "DEPLOYING", "fraction": round((st - a) / (b - a), 3)}
        return {"state": "DEPLOYED", "fraction": 1.0}

    def body(self, t: float, tick: int) -> dict:
        st = self._st(t)
        utc = EPOCH + timedelta(seconds=t)
        jd = julian_date(utc)
        g = gmst_rad(jd)
        r, v = orbit_rv(t)
        sun = sun_eci_km(jd)
        s_hat, n_hat = v_unit(sun), v_unit(v_scale(r, -1.0))

        q, aocs_mode, pointing = self.attitude(t, st, r, v)
        # body rates by central difference of the attitude
        dt = 0.25
        qa = self.attitude(t - dt, self._st(t - dt), *orbit_rv(t - dt))[0]
        qb = self.attitude(t + dt, self._st(t + dt), *orbit_rv(t + dt))[0]
        dq = q_mult(q_conj(qa), qb)
        if dq[3] < 0:
            dq = [-x for x in dq]
        rate = [math.degrees(2 * c / (2 * dt)) for c in dq[:3]]

        # shadow (cylindrical)
        along = v_dot(r, s_hat)
        perp = v_norm(v_sub(r, v_scale(s_hat, along)))
        in_ecl = along < 0 and perp < EARTH_R_KM
        ecef = eci_to_ecef(r, g)
        lat, lon = ecef_to_latlon(ecef)
        best = max(((station_elevation(ecef, la, lo), n)
                    for n, la, lo in GROUND_STATIONS))
        in_contact = best[0] >= 5.0

        sun_body = q_inv_rotate(q, s_hat)
        wpy, wmy = self._wing(st, WING_PY), self._wing(st, WING_MY)
        bearing = math.degrees(math.atan2(sun_body[2], sun_body[0]))
        if st < SADA_BLEND[0]:
            sada = 0.0
        else:
            k = smoothstep((st - SADA_BLEND[0]) / (SADA_BLEND[1] - SADA_BLEND[0]))
            sada = bearing * k
        ant = st >= ANTENNA_AT
        phase = [name for start, name in PHASES if st >= start][-1]
        if phase != "NOMINAL":
            sc_mode = "SAFE"
        elif pointing == "TARGET_TRACK":
            sc_mode = "SCIENCE"
        else:
            sc_mode = "NOMINAL"

        rl = lambda vec, nd: [round(float(x), nd) for x in vec]  # noqa: E731
        return {
            "sim_time": utc.strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z",
            "met_s": round(t, 3),
            "tick": tick,
            "speed": self.speed,
            "orbit": {
                "pos_eci_km": rl(r, 3),
                "vel_eci_km_s": rl(v, 5),
                "lat_deg": round(lat, 4),
                "lon_deg": round(lon, 4),
                "alt_km": round(v_norm(r) - EARTH_R_KM, 3),
            },
            "attitude": {
                "q_body_to_eci": rl(q, 7),
                "rate_body_deg_s": rl(rate, 4),
                "aocs_mode": aocs_mode,
                "pointing": pointing,
            },
            "sun": {
                "dir_eci": rl(s_hat, 6),
                "dir_body": rl(sun_body, 6),
                "in_eclipse": in_ecl,
                "sun_fraction": 0.0 if in_ecl else 1.0,
            },
            "earth": {
                "dir_body": rl(q_inv_rotate(q, n_hat), 6),
                "gmst_deg": round(math.degrees(g) % 360.0, 4),
                "radius_km": EARTH_R_KM,
            },
            "deploy": {
                "wing_py": wpy,
                "wing_my": wmy,
                "sada_angle_deg": round(sada, 2),
                "antenna": {"state": "DEPLOYED" if ant else "STOWED",
                            "deployed": ant,
                            "sensor": "DEPLOYED" if ant else "STOWED"},
            },
            "mission": {
                "sc_mode": sc_mode,
                "phase": phase,
                "in_contact": in_contact,
                "ground_station": best[1] if in_contact else "",
            },
        }


# ─────────────────────────────────────────────────────────────────────────
#  Messages
# ─────────────────────────────────────────────────────────────────────────

def build_hello(source: str, max_rate_hz: float, tcp_port, ws_port) -> dict:
    return {
        "type": "hello",
        "schema": SCHEMA,
        "source": source,
        "max_rate_hz": max_rate_hz,
        "ports": {"tcp": tcp_port, "ws": ws_port},
        "frames": {
            "eci": "Earth-centred inertial (SGP4 TEME, treat as J2000 for "
                   "display); km; X to vernal equinox, Z to north pole",
            "body": "spacecraft body frame, see spacecraft.body_axes",
            "quaternion": "q_body_to_eci = [x, y, z, w], scalar LAST, "
                          "Hamilton; rotates body vectors into ECI (use as "
                          "the satellite's rotation in an ECI-aligned scene)",
            "ecef_from_eci": "rotate about ECI Z by earth.gmst_deg",
        },
        "status_bits": {str(k): v for k, v in STATUS_BITS.items()},
        "healthy_mask": HEALTHY_MASK,
        "spacecraft": SPACECRAFT_GEOMETRY,
    }


def frame_message(seq: int, body: dict) -> dict:
    msg = {"type": "state", "schema": SCHEMA, "seq": seq}
    msg.update(body)
    return msg


def dumps(obj) -> str:
    return json.dumps(obj, separators=(",", ":"))


def parse_client_message(text):
    """Same rules as smo_simulator.vr_bridge.parse_client_message."""
    if isinstance(text, (bytes, bytearray)):
        try:
            text = text.decode("utf-8")
        except UnicodeDecodeError:
            return None, "not UTF-8"
    text = text.strip()
    if not text:
        return None, "empty line"
    try:
        msg = json.loads(text)
    except json.JSONDecodeError as e:
        return None, "not JSON (%s)" % e.msg
    if not isinstance(msg, dict):
        return None, "not a JSON object"
    mtype = msg.get("type")
    if mtype != "status":
        return None, "unknown type %r (expected 'status')" % (mtype,)
    word = msg.get("status_word")
    if isinstance(word, bool) or not isinstance(word, int):
        return None, "status_word must be an integer"
    if not 0 <= word <= 0xFFFF:
        return None, "status_word out of range 0..65535"
    out = {"type": "status", "status_word": word}
    state = msg.get("state")
    if state is not None:
        if not isinstance(state, str) or state.upper() not in CLIENT_STATES:
            return None, "state must be one of %s" % (CLIENT_STATES,)
        out["state"] = state.upper()
    if msg.get("team") is not None:
        out["team"] = str(msg["team"])[:32]
    if msg.get("text") is not None:
        out["text"] = str(msg["text"])[:200]
    fps = msg.get("fps")
    if isinstance(fps, (int, float)) and not isinstance(fps, bool) \
            and math.isfinite(fps):
        out["fps"] = round(float(fps), 1)
    seq_ack = msg.get("seq_ack")
    if isinstance(seq_ack, int) and not isinstance(seq_ack, bool):
        out["seq_ack"] = seq_ack
    return out, None


def decode_status_word(word: int) -> List[str]:
    return [n for b, n in STATUS_BITS.items() if word & (1 << b)]


# ─────────────────────────────────────────────────────────────────────────
#  Flat files
# ─────────────────────────────────────────────────────────────────────────

def flatten(d: dict, prefix: str = "") -> Dict[str, object]:
    """Nested frame -> flat CSV row. Lists of 3 get _x/_y/_z; the
    quaternion gets _x/_y/_z/_w."""
    out: Dict[str, object] = {}
    for k, v in d.items():
        key = prefix + k
        if isinstance(v, dict):
            out.update(flatten(v, key + "_"))
        elif isinstance(v, list):
            names = "xyzw" if len(v) <= 4 else [str(i) for i in range(len(v))]
            for n, x in zip(names, v):
                out["%s_%s" % (key, n)] = x
        elif isinstance(v, bool):
            out[key] = int(v)
        else:
            out[key] = v
    return out


def write_sample(outdir: str, step_s: float = 5.0,
                 duration_s: float = PERIOD_S) -> Tuple[str, str]:
    os.makedirs(outdir, exist_ok=True)
    story = Story("once")
    nd_path = os.path.join(outdir, "sample_vr_frames.ndjson")
    csv_path = os.path.join(outdir, "sample_vr_frames.csv")
    frames = []
    t, seq = 0.0, 0
    while t <= duration_s + 1e-9:
        seq += 1
        frames.append(frame_message(seq, story.body(t, int(round(t)))))
        t += step_s
    with open(nd_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(dumps(build_hello("vr-stub sample file", 1.0 / step_s,
                                  None, None)) + "\n")
        for m in frames:
            f.write(dumps(m) + "\n")
    rows = [flatten({k: v for k, v in m.items() if k not in ("type", "schema")})
            for m in frames]
    with open(csv_path, "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)
    return nd_path, csv_path


def load_replay(path: str) -> List[dict]:
    bodies = []
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            m = json.loads(line)
            if m.get("type") != "state":
                continue
            for k in ("type", "schema", "seq"):
                m.pop(k, None)
            bodies.append(m)
    if not bodies:
        raise SystemExit("no 'state' lines in %s" % path)
    return bodies


# ─────────────────────────────────────────────────────────────────────────
#  Minimal WebSocket (RFC 6455) over asyncio streams — text frames only
# ─────────────────────────────────────────────────────────────────────────

WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


async def ws_handshake(reader, writer) -> bool:
    raw = await asyncio.wait_for(reader.readuntil(b"\r\n\r\n"), 10)
    headers = {}
    for line in raw.decode("latin-1").split("\r\n")[1:]:
        if ":" in line:
            k, v = line.split(":", 1)
            headers[k.strip().lower()] = v.strip()
    key = headers.get("sec-websocket-key")
    if not key:
        body = b"smo-vr/1 WebSocket endpoint: connect with ws://host:port/vr\n"
        writer.write(b"HTTP/1.1 400 Bad Request\r\nContent-Type: text/plain\r\n"
                     b"Content-Length: %d\r\nConnection: close\r\n\r\n"
                     % len(body) + body)
        await writer.drain()
        return False
    accept = base64.b64encode(hashlib.sha1(
        (key + WS_GUID).encode()).digest()).decode()
    writer.write(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n"
                  "Connection: Upgrade\r\nSec-WebSocket-Accept: %s\r\n\r\n"
                  % accept).encode())
    await writer.drain()
    return True


def ws_frame(payload: bytes, opcode: int = 0x1) -> bytes:
    n = len(payload)
    if n < 126:
        head = struct.pack("!BB", 0x80 | opcode, n)
    elif n < 65536:
        head = struct.pack("!BBH", 0x80 | opcode, 126, n)
    else:
        head = struct.pack("!BBQ", 0x80 | opcode, 127, n)
    return head + payload


async def ws_read_message(reader, writer) -> Optional[bytes]:
    """Next complete text/binary message, or None on close."""
    parts = []
    while True:
        b1, b2 = await reader.readexactly(2)
        fin, opcode = b1 & 0x80, b1 & 0x0F
        masked, n = b2 & 0x80, b2 & 0x7F
        if n == 126:
            n = struct.unpack("!H", await reader.readexactly(2))[0]
        elif n == 127:
            n = struct.unpack("!Q", await reader.readexactly(8))[0]
        if n > 1 << 16:
            return None
        mask = await reader.readexactly(4) if masked else b"\0\0\0\0"
        data = bytearray(await reader.readexactly(n))
        for i in range(n):
            data[i] ^= mask[i % 4]
        if opcode == 0x8:                       # close
            try:
                writer.write(ws_frame(bytes(data[:2]), 0x8))
                await writer.drain()
            except Exception:
                pass
            return None
        if opcode == 0x9:                       # ping -> pong
            writer.write(ws_frame(bytes(data), 0xA))
            await writer.drain()
            continue
        if opcode == 0xA:                       # pong
            continue
        parts.append(bytes(data))
        if fin:
            return b"".join(parts)


# ─────────────────────────────────────────────────────────────────────────
#  The stub server
# ─────────────────────────────────────────────────────────────────────────

class Client:
    def __init__(self, cid, transport, peer, send):
        self.cid, self.transport, self.peer, self.send = cid, transport, peer, send
        self.connected = time.monotonic()
        self.frames = 0
        self.rx = 0
        self.rx_errors = 0
        self.last_error = ""
        self.last_rx = None
        self.team = ""
        self.word = None
        self.state = None
        self.text = ""
        self.fps = None
        self.seq_ack = None
        self.health = "NO_REPLY"

    def evaluate(self):
        if self.last_rx is None:
            return "NO_REPLY"
        if time.monotonic() - self.last_rx > SILENT_AFTER_S:
            return "SILENT"
        if self.state == "ERROR":
            return "ERROR"
        if (self.word or 0) & HEALTHY_MASK == HEALTHY_MASK \
                and self.state in (None, "OK"):
            return "OK"
        return "DEGRADED"


class StubServer:
    def __init__(self, args):
        self.a = args
        self.clients: Dict[int, Client] = {}
        self._next = 1
        self.seq = 0
        self.last_line = None
        self.hello = dumps(build_hello("vr-stub", args.rate, args.port,
                                       args.ws_port))
        self.story = Story(args.story, args.speed)
        self.replay = load_replay(args.replay) if args.replay else None
        self.rng = random.Random(1)
        stamp = datetime.now().strftime("%Y%m%d_%H%M%S")
        self.log_path = os.path.join(args.log_dir, "vr_replies_%s.jsonl" % stamp)
        os.makedirs(args.log_dir, exist_ok=True)
        self.log = open(self.log_path, "a", encoding="utf-8")

    # -- logging ----------------------------------------------------------
    def say(self, *msg):
        print("[vr-stub %s]" % datetime.now().strftime("%H:%M:%S"), *msg,
              flush=True)

    def record(self, c: Client, raw, msg, err):
        entry = {"rx_utc": datetime.now(timezone.utc).isoformat(),
                 "client": c.cid, "transport": c.transport, "peer": c.peer,
                 "server_seq": self.seq,
                 "raw": raw.decode("utf-8", "replace") if isinstance(raw, bytes) else raw,
                 "ok": err is None}
        if err:
            entry["error"] = err
        else:
            entry["msg"] = msg
            entry["status_bits"] = decode_status_word(msg["status_word"])
        self.log.write(json.dumps(entry) + "\n")
        self.log.flush()

    def on_text(self, c: Client, raw):
        msg, err = parse_client_message(raw)
        self.record(c, raw, msg, err)
        if err:
            c.rx_errors += 1
            c.last_error = err
            self.say("client %d sent a bad line: %s" % (c.cid, err))
            return
        c.rx += 1
        c.last_rx = time.monotonic()
        c.word, c.state = msg["status_word"], msg.get("state")
        c.team = msg.get("team", c.team)
        c.text = msg.get("text", "")
        c.fps = msg.get("fps", c.fps)
        c.seq_ack = msg.get("seq_ack", c.seq_ack)
        self.check_health(c)

    def check_health(self, c: Client):
        h = c.evaluate()
        if h != c.health:
            self.say("client %d (%s): %s -> %s  word=%s [%s] %s" % (
                c.cid, c.team or c.peer, c.health, h,
                "0x%04X" % c.word if c.word is not None else "-",
                ",".join(decode_status_word(c.word or 0)), c.text))
            c.health = h

    # -- connections ------------------------------------------------------
    def register(self, transport, peer, send) -> Client:
        c = Client(self._next, transport, peer, send)
        self._next += 1
        self.clients[c.cid] = c
        self.say("client %d connected via %s from %s" % (c.cid, transport, peer))
        return c

    def drop(self, c: Client):
        if self.clients.pop(c.cid, None):
            self.say("client %d (%s) disconnected after %d frames, %d replies"
                     % (c.cid, c.team or c.peer, c.frames, c.rx))

    async def greet(self, c: Client):
        await c.send(self.hello)
        if self.last_line:
            await c.send(self.last_line)
            c.frames += 1

    async def handle_tcp(self, reader, writer):
        peer = writer.get_extra_info("peername")

        async def send(line):
            writer.write((line + "\n").encode("utf-8"))
            await writer.drain()

        c = self.register("tcp", "%s:%s" % peer[:2] if peer else "?", send)
        try:
            await self.greet(c)
            while True:
                try:
                    raw = await reader.readline()
                except ValueError:
                    c.rx_errors += 1
                    c.last_error = "line too long"
                    continue
                if not raw:
                    break
                if raw.strip():
                    self.on_text(c, raw)
        except (ConnectionError, asyncio.IncompleteReadError):
            pass
        finally:
            self.drop(c)
            writer.close()

    async def handle_ws(self, reader, writer):
        peer = writer.get_extra_info("peername")
        try:
            if not await ws_handshake(reader, writer):
                writer.close()
                return
        except Exception:
            writer.close()
            return

        async def send(line):
            writer.write(ws_frame(line.encode("utf-8")))
            await writer.drain()

        c = self.register("ws", "%s:%s" % peer[:2] if peer else "?", send)
        try:
            await self.greet(c)
            while True:
                data = await ws_read_message(reader, writer)
                if data is None:
                    break
                self.on_text(c, data)
        except (ConnectionError, asyncio.IncompleteReadError):
            pass
        finally:
            self.drop(c)
            writer.close()

    # -- output -----------------------------------------------------------
    async def broadcast(self, line: str):
        dead = []
        for c in list(self.clients.values()):
            try:
                await asyncio.wait_for(c.send(line), 2.0)
                c.frames += 1
            except Exception:
                dead.append(c)
        for c in dead:
            self.drop(c)

    def next_body(self, t_sim: float, tick: int) -> dict:
        if self.replay:
            return dict(self.replay[tick % len(self.replay)])
        return self.story.body(t_sim, tick)

    async def run(self):
        a = self.a
        servers = []
        servers.append(await asyncio.start_server(
            self.handle_tcp, a.host, a.port, limit=MAX_LINE_BYTES))
        if a.ws_port:
            servers.append(await asyncio.start_server(
                self.handle_ws, a.host, a.ws_port))
        self.say("smo-vr/1 stub serving %s  TCP %s:%d  WS ws://%s:%s/vr" % (
            "replay of %s (%d frames)" % (a.replay, len(self.replay))
            if self.replay else "story '%s'" % a.story,
            a.host, a.port, a.host, a.ws_port or "-"))
        self.say("rate %.1f Hz, speed x%.1f; replies logged to %s"
                 % (a.rate, a.speed, self.log_path))
        if a.chaos:
            self.say("CHAOS mode: expect bad lines, unknown fields, stalls "
                     "and duplicates")

        period = 1.0 / a.rate
        t_sim = 0.0
        tick = 0
        next_table = time.monotonic() + 5.0
        wall_prev = time.monotonic()
        replay_dt = self._replay_step() if self.replay else None
        while True:
            await asyncio.sleep(period)
            now = time.monotonic()
            if a.chaos and self.rng.random() < 0.02:
                self.say("chaos: stalling 3 s")
                await asyncio.sleep(3.0)
                now = time.monotonic()
            dt_wall = now - wall_prev
            wall_prev = now
            if self.replay:
                t_sim += dt_wall * a.speed
                tick = int(t_sim / replay_dt)
            else:
                t_sim += dt_wall * a.speed
                tick = int(t_sim)
            body = self.next_body(t_sim, tick)
            if self.replay:
                body["tick"] = tick
            self.seq += 1
            msg = frame_message(self.seq, body)
            if a.chaos:
                r = self.rng.random()
                if r < 0.03:
                    await self.broadcast('{"type":"state","seq":' + str(self.seq)
                                         + ',"orbit":{"pos_eci_km":[1,2')
                    self.say("chaos: sent a truncated line")
                    continue
                if r < 0.06:
                    msg["future_field"] = {"note": "clients must ignore "
                                                   "unknown fields"}
                if r < 0.08 and self.last_line:
                    await self.broadcast(self.last_line)
                    self.say("chaos: sent a duplicate frame")
            self.last_line = dumps(msg)
            await self.broadcast(self.last_line)

            for c in list(self.clients.values()):
                self.check_health(c)
            if now >= next_table:
                next_table = now + 5.0
                self.print_table(body)

    def _replay_step(self) -> float:
        try:
            t0 = datetime.fromisoformat(self.replay[0]["sim_time"].replace("Z", "+00:00"))
            t1 = datetime.fromisoformat(self.replay[1]["sim_time"].replace("Z", "+00:00"))
            return max(0.05, (t1 - t0).total_seconds())
        except Exception:
            return 1.0

    def print_table(self, body):
        d = body.get("deploy", {})
        self.say("seq %d  %s  phase=%s aocs=%s eclipse=%s wings=%s/%s ant=%s" % (
            self.seq, body.get("sim_time"),
            body.get("mission", {}).get("phase"),
            body.get("attitude", {}).get("aocs_mode"),
            body.get("sun", {}).get("in_eclipse"),
            d.get("wing_py", {}).get("state"), d.get("wing_my", {}).get("state"),
            d.get("antenna", {}).get("state")))
        if not self.clients:
            self.say("  (no clients connected)")
        for c in self.clients.values():
            self.say("  #%d %-4s %-12s %-8s word=%s fps=%s lag=%s frames=%d "
                     "replies=%d bad=%d %s" % (
                         c.cid, c.transport, (c.team or c.peer)[:12], c.health,
                         "0x%04X" % c.word if c.word is not None else "-",
                         c.fps if c.fps is not None else "-",
                         (self.seq - c.seq_ack) if c.seq_ack is not None else "-",
                         c.frames, c.rx, c.rx_errors, c.text))


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--host", default="0.0.0.0",
                   help="bind address (0.0.0.0 = reachable from headsets on "
                        "the LAN; 127.0.0.1 = this machine only)")
    p.add_argument("--port", type=int, default=DEFAULT_TCP_PORT,
                   help="TCP NDJSON port (default 8100)")
    p.add_argument("--ws-port", type=int, default=DEFAULT_WS_PORT,
                   help="WebSocket port (default 8101, 0 = off)")
    p.add_argument("--rate", type=float, default=1.0,
                   help="frames per second (default 1 = what the simulator "
                        "sends at x1; try 10 for smooth motion)")
    p.add_argument("--speed", type=float, default=1.0,
                   help="time acceleration (default 1)")
    p.add_argument("--story", choices=["loop", "once", "nominal"],
                   default="loop",
                   help="loop: LEOP story every orbit; once: then stay "
                        "nominal; nominal: start deployed and nadir")
    p.add_argument("--replay", metavar="FILE",
                   help="replay a recorded .ndjson file instead of the story")
    p.add_argument("--chaos", action="store_true",
                   help="misbehave on purpose to test client robustness")
    p.add_argument("--log-dir", default="vr_logs",
                   help="where reply logs go (default ./vr_logs)")
    p.add_argument("--write-sample", metavar="DIR",
                   help="write sample_vr_frames.ndjson/.csv (one orbit, 5 s "
                        "steps) into DIR and exit")
    p.add_argument("--sample-step", type=float, default=5.0,
                   help="sample file step in seconds (default 5)")
    a = p.parse_args(argv)
    if a.write_sample:
        nd, cs = write_sample(a.write_sample, a.sample_step)
        print("wrote", nd)
        print("wrote", cs)
        return 0
    if a.rate <= 0:
        p.error("--rate must be > 0")
    try:
        asyncio.run(StubServer(a).run())
    except KeyboardInterrupt:
        print("\nstopped")
    return 0


if __name__ == "__main__":
    sys.exit(main())
