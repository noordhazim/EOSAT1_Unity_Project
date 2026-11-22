"""Replay EOSAT-1 sample_vr_frames.csv to the Unity telemetry receiver.

Includes position, attitude, and geographic coordinates for the satellite.

Usage: py telemetry_streamer.py --speed 20
TCP server: localhost:8100; sends one JSON object per line.
"""

import argparse
import csv
import json
import math
import socket
import time
from pathlib import Path


def read_frames(path):
    with path.open(newline="", encoding="utf-8-sig") as csv_file:
        frames = list(csv.DictReader(csv_file))

    if not frames:
        raise ValueError(f"CSV contains no telemetry frames: {path}")

    return frames


def make_packet(frame):
    vx = float(frame["orbit_vel_eci_km_s_x"])
    vy = float(frame["orbit_vel_eci_km_s_y"])
    vz = float(frame["orbit_vel_eci_km_s_z"])

    # Earth is a Unity sphere scaled to 10, so its radius is 5 Unity units.
    unity_units_per_km = 5.0 / float(frame["earth_radius_km"])

    # Convert simulator ECI axes (X, Y, Z) into Unity coordinates (X, Z, Y).
    qx = float(frame["attitude_q_body_to_eci_x"])
    qy = float(frame["attitude_q_body_to_eci_y"])
    qz = float(frame["attitude_q_body_to_eci_z"])
    qw = float(frame["attitude_q_body_to_eci_w"])

    return {
        "met": float(frame["met_s"]),
        "latitude": float(frame["orbit_lat_deg"]),
        "longitude": float(frame["orbit_lon_deg"]),
        "posX": float(frame["orbit_pos_eci_km_x"]) * unity_units_per_km,
        "posY": float(frame["orbit_pos_eci_km_z"]) * unity_units_per_km,
        "posZ": float(frame["orbit_pos_eci_km_y"]) * unity_units_per_km,
        "rotX": -qx,
        "rotY": -qz,
        "rotZ": -qy,
        "rotW": qw,
        "altitude": float(frame["orbit_alt_km"]),
        "velocity": math.sqrt(vx * vx + vy * vy + vz * vz),
        "inEclipse": frame["sun_in_eclipse"].strip().lower()
        in ("1", "true", "yes"),
        "sunX": float(frame["sun_dir_eci_x"]),
        "sunY": float(frame["sun_dir_eci_z"]),
        "sunZ": float(frame["sun_dir_eci_y"]),
    }


def stream(connection, frames, speed):
    start_met = float(frames[0]["met_s"])
    start_wall = time.monotonic()

    with connection.makefile("w", encoding="utf-8", newline="\n") as output:
        for frame in frames:
            elapsed = (float(frame["met_s"]) - start_met) / speed
            remaining = start_wall + elapsed - time.monotonic()

            if remaining > 0:
                time.sleep(remaining)

            packet = make_packet(frame)
            output.write(json.dumps(packet, separators=(",", ":")) + "\n")
            output.flush()

            print(
                f"MET {float(frame['met_s']):7.1f}s | "
                f"Altitude {packet['altitude']:.1f} km | "
                f"Velocity {packet['velocity']:.2f} km/s | "
                f"{'ECLIPSE' if packet['inEclipse'] else 'SUNLIGHT'}",
                flush=True,
            )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--csv",
        type=Path,
        default=Path(__file__).with_name("sample_vr_frames.csv"),
    )
    parser.add_argument(
        "--speed",
        type=float,
        default=20.0,
        help="Replay speed; 20 = 20x faster",
    )
    args = parser.parse_args()

    if args.speed <= 0:
        parser.error("--speed must be greater than zero")

    frames = read_frames(args.csv)
    print(f"Loaded {len(frames)} frames from {args.csv}")

    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as server:
        server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        server.bind(("127.0.0.1", 8100))
        server.listen(1)
        print("Listening on 127.0.0.1:8100. Press Play in Unity.", flush=True)

        while True:
            connection, address = server.accept()

            with connection:
                print(
                    f"Unity connected from {address[0]}. "
                    f"Replaying at {args.speed:g}x.",
                    flush=True,
                )

                try:
                    stream(connection, frames, args.speed)
                    print(
                        "Replay finished. Stop and restart Unity Play mode to replay.",
                        flush=True,
                    )
                except (BrokenPipeError, ConnectionResetError, OSError):
                    print("Unity disconnected; waiting for it to reconnect.", flush=True)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        print("\nTelemetry server stopped.")
