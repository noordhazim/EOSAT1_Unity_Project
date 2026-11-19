
"""
EOSAT-1 Telemetry Streamer
Unity 6 + Cesium for Unity

Reads sample_vr_frames.csv and streams satellite
telemetry to Unity through TCP port 8100.

Run:
    py telemetry_streamer.py --speed 20
"""

import argparse
import csv
import json
import math
import socket
import time

from pathlib import Path


HOST = "127.0.0.1"
PORT = 8100


def read_frames(csv_path):
    """Load telemetry frames from CSV."""

    with csv_path.open(
        "r",
        newline="",
        encoding="utf-8-sig"
    ) as file:

        frames = list(csv.DictReader(file))

    if not frames:
        raise ValueError(
            f"No telemetry frames found: {csv_path}"
        )

    required_columns = [
        "met_s",
        "orbit_lat_deg",
        "orbit_lon_deg",
        "orbit_alt_km",
        "earth_radius_km",
        "orbit_pos_eci_km_x",
        "orbit_pos_eci_km_y",
        "orbit_pos_eci_km_z",
        "orbit_vel_eci_km_s_x",
        "orbit_vel_eci_km_s_y",
        "orbit_vel_eci_km_s_z",
        "attitude_q_body_to_eci_x",
        "attitude_q_body_to_eci_y",
        "attitude_q_body_to_eci_z",
        "attitude_q_body_to_eci_w",
        "sun_in_eclipse",
        "sun_dir_eci_x",
        "sun_dir_eci_y",
        "sun_dir_eci_z",
    ]

    missing = [
        column
        for column in required_columns
        if column not in frames[0]
    ]

    if missing:
        raise ValueError(
            "Missing CSV columns: "
            + ", ".join(missing)
        )

    return frames


def make_packet(frame):
    """Convert one CSV row into Unity telemetry."""

    # Simulation time
    met = float(frame["met_s"])

    # Geographic coordinates
    latitude = float(frame["orbit_lat_deg"])
    longitude = float(frame["orbit_lon_deg"])

    # Convert kilometres to metres for Cesium.
    altitude_km = float(frame["orbit_alt_km"])
    height_m = altitude_km * 1000.0

    # Normalize longitude to [-180, 180).
    longitude = (longitude + 180.0) % 360.0 - 180.0

    # ECI satellite position
    px = float(frame["orbit_pos_eci_km_x"])
    py = float(frame["orbit_pos_eci_km_y"])
    pz = float(frame["orbit_pos_eci_km_z"])

    # Preserve original Unity coordinates for
    # compatibility with other existing scripts.
    earth_radius_km = float(
        frame["earth_radius_km"]
    )

    unity_scale = 5.0 / earth_radius_km

    # ECI velocity
    vx = float(frame["orbit_vel_eci_km_s_x"])
    vy = float(frame["orbit_vel_eci_km_s_y"])
    vz = float(frame["orbit_vel_eci_km_s_z"])

    velocity = math.sqrt(
        vx * vx + vy * vy + vz * vz
    )

    # Satellite attitude quaternion
    qx = float(
        frame["attitude_q_body_to_eci_x"]
    )
    qy = float(
        frame["attitude_q_body_to_eci_y"]
    )
    qz = float(
        frame["attitude_q_body_to_eci_z"]
    )
    qw = float(
        frame["attitude_q_body_to_eci_w"]
    )

    # Sun direction
    sun_x = float(frame["sun_dir_eci_x"])
    sun_y = float(frame["sun_dir_eci_y"])
    sun_z = float(frame["sun_dir_eci_z"])

    eclipse = (
        frame["sun_in_eclipse"]
        .strip()
        .lower()
        in ("1", "true", "yes")
    )

    packet = {
        "met": met,

        # Cesium geographic position
        "latitude": latitude,
        "longitude": longitude,
        "height": height_m,

        # Original Unity-scaled position
        "posX": px * unity_scale,
        "posY": pz * unity_scale,
        "posZ": py * unity_scale,

        # Original quaternion axis conversion
        "rotX": -qx,
        "rotY": -qz,
        "rotZ": -qy,
        "rotW": qw,

        # Telemetry dashboard
        "altitude": altitude_km,
        "velocity": velocity,
        "inEclipse": eclipse,

        # Sun direction in original Unity axes
        "sunX": sun_x,
        "sunY": sun_z,
        "sunZ": sun_y,
    }

    return packet


def stream_telemetry(connection, frames, speed):
    """Send telemetry at the requested replay speed."""

    first_met = float(frames[0]["met_s"])
    start_time = time.monotonic()

    with connection.makefile(
        "w",
        encoding="utf-8",
        newline="\n"
    ) as output:

        for frame in frames:

            current_met = float(frame["met_s"])

            simulation_elapsed = (
                current_met - first_met
            ) / speed

            scheduled_time = (
                start_time + simulation_elapsed
            )

            remaining = (
                scheduled_time - time.monotonic()
            )

            if remaining > 0:
                time.sleep(remaining)

            packet = make_packet(frame)

            output.write(
                json.dumps(
                    packet,
                    separators=(",", ":")
                ) + "\n"
            )

            output.flush()

            print(
                f"MET: {packet['met']:.1f}s | "
                f"Lat: {packet['latitude']:.3f} | "
                f"Lon: {packet['longitude']:.3f} | "
                f"Altitude: {packet['altitude']:.1f} km | "
                f"Velocity: {packet['velocity']:.2f} km/s | "
                f"{'ECLIPSE' if packet['inEclipse'] else 'SUNLIGHT'}",
                flush=True
            )


def main():
    parser = argparse.ArgumentParser(
        description="EOSAT-1 Cesium telemetry streamer"
    )

    parser.add_argument(
        "--csv",
        type=Path,
        default=Path(__file__).with_name(
            "sample_vr_frames.csv"
        )
    )

    parser.add_argument(
        "--speed",
        type=float,
        default=20.0,
        help="Simulation replay speed"
    )

    args = parser.parse_args()

    if args.speed <= 0:
        parser.error(
            "Replay speed must be greater than zero."
        )

    frames = read_frames(args.csv)

    print(
        f"Loaded {len(frames)} frames "
        f"from {args.csv}"
    )

    print(
        "Cesium geographic telemetry enabled."
    )

    with socket.socket(
        socket.AF_INET,
        socket.SOCK_STREAM
    ) as server:

        server.setsockopt(
            socket.SOL_SOCKET,
            socket.SO_REUSEADDR,
            1
        )

        server.bind((HOST, PORT))
        server.listen(1)

        print(
            f"Listening on {HOST}:{PORT}"
        )

        print(
            "Waiting for Unity to connect..."
        )

        while True:

            connection, address = server.accept()

            with connection:

                print(
                    f"Unity connected: {address}"
                )

                print(
                    f"Replaying telemetry at "
                    f"{args.speed:g}x speed."
                )

                try:
                    stream_telemetry(
                        connection,
                        frames,
                        args.speed
                    )

                    print(
                        "Telemetry replay completed."
                    )

                    print(
                        "Restart Unity Play mode "
                        "to replay."
                    )

                except (
                    BrokenPipeError,
                    ConnectionResetError,
                    OSError
                ):
                    print(
                        "Unity disconnected. "
                        "Waiting for reconnection..."
                    )


if __name__ == "__main__":

    try:
        main()

    except KeyboardInterrupt:
        print(
            "\nTelemetry streamer stopped."
        )
