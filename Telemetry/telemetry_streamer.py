"""EOSAT-1 full-CSV server controlled from Unity.

Run from any folder: py telemetry_streamer.py --speed 1

The server loads sample_vr_frames.csv once, interpolates between its 5-second
rows, and transmits ~40 pose updates/second. Unity controls pause, 1x, 20x,
40x, and arbitrary seeking through newline-delimited JSON commands.
"""
import argparse
import bisect
import csv
import json
import math
import select
import socket
import time
from pathlib import Path

HOST = '127.0.0.1'
PORT = 8100
SEND_INTERVAL = 1.0 / 40.0


def boolean(value):
    if isinstance(value, (int, float, bool)):
        return bool(value)
    return str(value).strip().lower() in ('1', '1.0', 'true', 'yes', 'on')


def load_csv(filename):
    with filename.open('r', newline='', encoding='utf-8-sig') as file:
        rows = list(csv.DictReader(file))
    if len(rows) < 2:
        raise ValueError('CSV must contain at least two rows')

    output = []
    for row in rows:
        ux = float(row['orbit_vel_eci_km_s_x'])
        uy = float(row['orbit_vel_eci_km_s_y'])
        uz = float(row['orbit_vel_eci_km_s_z'])
        scale = 5.0 / float(row['earth_radius_km'])
        output.append({
            'met': float(row['met_s']),
            'posX': float(row['orbit_pos_eci_km_x']) * scale,
            'posY': float(row['orbit_pos_eci_km_z']) * scale,
            'posZ': float(row['orbit_pos_eci_km_y']) * scale,
            # Preserve the project's existing spacecraft rotation conversion.
            'rotX': -float(row['attitude_q_body_to_eci_x']),
            'rotY': -float(row['attitude_q_body_to_eci_z']),
            'rotZ': -float(row['attitude_q_body_to_eci_y']),
            'rotW': float(row['attitude_q_body_to_eci_w']),
            'altitude': float(row['orbit_alt_km']),
            'velocity': math.sqrt(ux * ux + uy * uy + uz * uz),
            'inEclipse': boolean(row['sun_in_eclipse']),
            'sunX': float(row['sun_dir_eci_x']),
            'sunY': float(row['sun_dir_eci_z']),
            'sunZ': float(row['sun_dir_eci_y']),
            'groundContact': boolean(row.get('mission_in_contact', 'false'))
        })

    if any(output[i]['met'] >= output[i + 1]['met'] for i in range(len(output) - 1)):
        raise ValueError('CSV mission elapsed time must be strictly increasing')
    return output


def interpolate(frames, timeline, met):
    index = min(len(frames) - 2, max(0, bisect.bisect_right(timeline, met) - 1))
    a, b = frames[index], frames[index + 1]
    portion = max(0., min(1., (met - a['met']) / (b['met'] - a['met'])))
    p = {'met': met,
         'inEclipse': a['inEclipse'] if portion < .5 else b['inEclipse'],
         'groundContact': a['groundContact'] if portion < .5 else b['groundContact']}
    for k in ('posX', 'posY', 'posZ', 'altitude', 'velocity', 'sunX', 'sunY', 'sunZ'):
        p[k] = a[k] + (b[k] - a[k]) * portion

    # Unit quaternion shortest-path spherical interpolation.
    keys = ('rotX', 'rotY', 'rotZ', 'rotW')
    q0 = [a[k] for k in keys]
    q1 = [b[k] for k in keys]
    norm0 = math.sqrt(sum(z*z for z in q0))
    norm1 = math.sqrt(sum(z*z for z in q1))
    q0 = [z/norm0 for z in q0] if norm0 > 1e-10 else [0., 0., 0., 1.]
    q1 = [z/norm1 for z in q1] if norm1 > 1e-10 else [0., 0., 0., 1.]
    dot = sum(x*y for x, y in zip(q0, q1))
    if dot < 0.:
        q1 = [-z for z in q1]
        dot = -dot
    dot = min(1.0, max(-1.0, dot))
    if dot > .9995:
        q = [x + (y-x)*portion for x, y in zip(q0, q1)]
    else:
        theta = math.acos(dot)
        sine = math.sin(theta)
        wa = math.sin((1. - portion)*theta) / sine
        wb = math.sin(portion*theta) / sine
        q = [wa*x + wb*y for x, y in zip(q0, q1)]
    normq = math.sqrt(sum(x*x for x in q))
    q = [x/normq for x in q] if normq > 1e-10 else [0., 0., 0., 1.]
    p.update(zip(keys, q))
    return p


def send_json(conn, obj):
    conn.sendall((json.dumps(obj, separators=(',', ':')) + '\n').encode('utf-8'))


def serve(conn, frames, first_speed):
    start = frames[0]['met']
    end = frames[-1]['met']
    timeline = [f['met'] for f in frames]
    met = start
    speed = first_speed
    paused = False
    incoming = b''
    last_clock = time.monotonic()
    next_packet = last_clock
    next_report = start + 5
    conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    print(f'Unity connected. CSV duration {(end - start):.1f}s. Speed {speed:g}x.', flush=True)

    while True:
        readables, _, _ = select.select([conn], [], [], .005)
        now = time.monotonic()
        dt = max(0., min(.2, now - last_clock))
        last_clock = now
        if not paused:
            met = min(end, met + dt * speed)

        send_now = False
        if readables:
            try:
                raw = conn.recv(8192)
            except BlockingIOError:
                raw = None
            if raw == b'':
                break
            if raw:
                incoming += raw
                if len(incoming) > 65536:
                    raise ValueError('Too many bytes in Unity control input')
                while b'\n' in incoming:
                    command_line, incoming = incoming.split(b'\n', 1)
                    try:
                        message = json.loads(command_line)
                        action = message.get('cmd')
                        if action == 'speed':
                            speed = max(.1, min(200., float(message['value'])))
                            print(f'SPEED SET TO {speed:g}x', flush=True)
                        elif action == 'pause':
                            paused = boolean(message['value'])
                            print('PAUSED' if paused else 'RESUMED', flush=True)
                        elif action == 'seek':
                            met = min(end, max(start, float(message['value'])))
                            print(f'SEEK TO MET {met:.1f}s', flush=True)
                        elif action == 'restart':
                            met = start
                            paused = False
                            print('RESTART', flush=True)
                        else:
                            continue
                        send_now = True
                        next_report = met + 5
                    except (ValueError, TypeError, KeyError, json.JSONDecodeError):
                        print('Ignored malformed playback command', flush=True)

        if now >= next_packet or send_now:
            payload = interpolate(frames, timeline, met)
            # State is repeated in EVERY packet; no dependence on a one-time meta message.
            payload.update(type='telemetry', startMET=start, endMET=end,
                           frameCount=len(frames), playbackSpeed=speed,
                           paused=paused, atEnd=(met >= end))
            send_json(conn, payload)
            next_packet = now + SEND_INTERVAL
            if met >= next_report and met < end:
                print(f'MET {met:8.1f}s | ALT {payload["altitude"]:.1f} km | '
                      f'VEL {payload["velocity"]:.2f} km/s | {speed:g}x', flush=True)
                next_report = met + 5


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--csv', type=Path, default=Path(__file__).with_name('sample_vr_frames.csv'))
    parser.add_argument('--speed', type=float, default=1.0, help='Initial speed; use 1 and adjust in Unity')
    args = parser.parse_args()
    if not .1 <= args.speed <= 200:
        parser.error('Speed must be between 0.1x and 200x')
    frames = load_csv(args.csv)
    print(f'Loaded {len(frames)} rows; MET {frames[0]["met"]:.1f} to {frames[-1]["met"]:.1f}s')
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        listener.bind((HOST, PORT))
        listener.listen(1)
        print(f'Listening at {HOST}:{PORT}. Start Unity Play Mode.', flush=True)
        while True:
            conn, _ = listener.accept()
            with conn:
                try:
                    serve(conn, frames, args.speed)
                except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError, OSError):
                    pass
                print('Unity disconnected; ready for another session.', flush=True)


if __name__ == '__main__':
    try:
        main()
    except KeyboardInterrupt:
        print('\nTelemetry server stopped.')
