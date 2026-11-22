#!/usr/bin/env python3
"""Reference smo-vr/1 client — what a headset has to do, minus the graphics.

Standard library only. Connects to the simulator (or vr_stub.py) over TCP,
reads one JSON object per line, prints a one-line summary per frame, and
sends the optional status line back once a second.

Use it to:
  * check a server is reachable before blaming your headset code
  * see exactly which messages arrive, and how often
  * RECORD a real simulator session to a flat file your team can replay:
        python3 vr_client_example.py --host 192.168.1.20 --record pass1.ndjson --csv pass1.csv
        python3 vr_stub.py --replay pass1.ndjson

Examples
  python3 vr_client_example.py                     # localhost:8100
  python3 vr_client_example.py --team T07 --host 10.0.0.5
  python3 vr_client_example.py --no-reply          # never send status
  python3 vr_client_example.py --word 0x0003       # pretend to be unhappy
"""
from __future__ import annotations

import argparse
import csv
import json
import socket
import sys
import time

STATUS_RX_OK, STATUS_PARSE_OK, STATUS_RENDERING, STATUS_DATA_FRESH = 1, 2, 4, 8


def flatten(d, prefix=""):
    out = {}
    for k, v in d.items():
        key = prefix + k
        if isinstance(v, dict):
            out.update(flatten(v, key + "_"))
        elif isinstance(v, list):
            for n, x in zip("xyzw", v):
                out["%s_%s" % (key, n)] = x
        elif isinstance(v, bool):
            out[key] = int(v)
        else:
            out[key] = v
    return out


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=8100)
    p.add_argument("--team", default="example")
    p.add_argument("--no-reply", action="store_true",
                   help="do not send the optional status line")
    p.add_argument("--word", type=lambda s: int(s, 0), default=None,
                   help="force a status word (e.g. 0x0003) instead of the "
                        "honest one")
    p.add_argument("--record", metavar="FILE.ndjson",
                   help="save every received line (replayable by vr_stub.py)")
    p.add_argument("--csv", metavar="FILE.csv",
                   help="save state frames as a flat CSV")
    p.add_argument("--quiet", action="store_true")
    a = p.parse_args(argv)

    sock = socket.create_connection((a.host, a.port), timeout=10)
    sock.settimeout(0.2)
    print("connected to %s:%d" % (a.host, a.port))
    rec = open(a.record, "w", encoding="utf-8") if a.record else None
    csv_f, csv_w = (open(a.csv, "w", newline="", encoding="utf-8"), None) \
        if a.csv else (None, None)

    buf = b""
    last_frame_wall = None
    last_parse_ok = False
    last_seq = None
    frames = bad = 0
    next_reply = time.monotonic() + 1.0
    try:
        while True:
            try:
                chunk = sock.recv(65536)
                if not chunk:
                    print("server closed the connection")
                    break
                buf += chunk
            except socket.timeout:
                pass
            while b"\n" in buf:
                raw, buf = buf.split(b"\n", 1)
                if not raw.strip():
                    continue
                try:
                    msg = json.loads(raw)
                    last_parse_ok = True
                except ValueError:
                    bad += 1
                    last_parse_ok = False
                    print("!! unparseable line (%d so far) — ignored" % bad)
                    continue
                if rec:
                    rec.write(raw.decode("utf-8") + "\n")
                mtype = msg.get("type")
                if mtype == "hello":
                    print("hello from %s, schema %s, max %.1f Hz"
                          % (msg.get("source"), msg.get("schema"),
                             msg.get("max_rate_hz", 0)))
                    continue
                if mtype != "state":
                    continue            # ignore anything we don't know
                frames += 1
                last_frame_wall = time.monotonic()
                last_seq = msg.get("seq")
                if csv_f is not None:
                    row = flatten({k: v for k, v in msg.items()
                                   if k not in ("type", "schema")})
                    if csv_w is None:
                        csv_w = csv.DictWriter(csv_f, fieldnames=list(row),
                                               extrasaction="ignore")
                        csv_w.writeheader()
                    csv_w.writerow(row)
                if not a.quiet:
                    o, at, s, d = (msg["orbit"], msg["attitude"], msg["sun"],
                                   msg["deploy"])
                    print("#%-5s %s  alt %6.1f km  lat %7.2f lon %8.2f  q=[%s]  "
                          "%s%s  wings %s/%s  ant %s" % (
                              last_seq, msg["sim_time"][11:19], o["alt_km"],
                              o["lat_deg"], o["lon_deg"],
                              ",".join("%.3f" % c for c in at["q_body_to_eci"]),
                              at["aocs_mode"],
                              " ECLIPSE" if s["in_eclipse"] else "",
                              d["wing_py"]["state"], d["wing_my"]["state"],
                              d["antenna"]["state"]))
            now = time.monotonic()
            if not a.no_reply and now >= next_reply:
                next_reply = now + 1.0
                fresh = last_frame_wall is not None and now - last_frame_wall < 2.0
                word = 0
                if last_frame_wall is not None:
                    word |= STATUS_RX_OK
                if last_parse_ok:
                    word |= STATUS_PARSE_OK
                word |= STATUS_RENDERING        # a console "renders" text
                if fresh:
                    word |= STATUS_DATA_FRESH
                if a.word is not None:
                    word = a.word
                reply = {"type": "status", "team": a.team, "status_word": word,
                         "state": "OK" if word & 0xF == 0xF else "WARN",
                         "seq_ack": last_seq, "fps": 1.0,
                         "text": "reference client"}
                sock.sendall((json.dumps(reply) + "\n").encode("utf-8"))
    except KeyboardInterrupt:
        pass
    finally:
        print("\n%d frames, %d bad lines" % (frames, bad))
        for f in (rec, csv_f):
            if f:
                f.close()
        sock.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
