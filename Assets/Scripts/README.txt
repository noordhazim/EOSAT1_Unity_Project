EOSAT-1: FULL CSV PLAYBACK + CAMERA + DARK NAVY DASHBOARD
=========================================================

1. Stop Unity Play Mode and stop the old Python server (Ctrl+C).
2. Replace these existing Unity scripts:
   Assets/Scripts/TelemetryReceiver.cs
   Assets/Scripts/FourViewCameraController.cs
   Assets/Scripts/EOSATDashboardBuilder.cs
3. Replace the existing Python server:
   Telemetry/telemetry_streamer.py
4. KEEP your existing sample_vr_frames.csv in the Telemetry folder.
5. From CMD opened in the Telemetry folder:
   py telemetry_streamer.py --speed 1
6. Press Play in Unity. The dashboard buttons now send playback commands
   to Python: PAUSE/PLAY, 1x, 20x, 40x, and draggable full-CSV timeline.

WHAT CHANGED
- Streaming at 20 frames/sec using interpolation of the original CSV rows.
- CSV position and attitude remain authoritative; speed only changes mission time.
- Sun object follows CSV Sun direction, so Sun view points to the visual Sun.
- Earth is 90% transparent only if it blocks Sun view.
- The legacy NASA_Earth_Glow object is disabled during Play Mode to reduce the
  gigantic glow in the screenshot; it is not deleted from your scene.
- Solar panel POV defaults to the satellite's +Y axis (local up). If your actual
  panel face uses another axis, set Panel Facing Axis in Main Camera Inspector,
  or drag the correct hinge/face transform into Solar Panel Face.
- HUD colors changed to dark navy, buttons 1x/20x/40x, missing font symbols removed.
- Displayed GROUND CONTACT uses mission_in_contact from the CSV.

IMPORTANT
- `--speed 1` is an INITIAL speed; the dashboard changes it live. Do not edit
  the source CSV's `speed` column; that column is not used for rate control.
- Existing Inspector references should stay assigned. The Python script must
  be replaced too; the older server cannot respond to Unity's commands.
- No Unity compile was available here. If Unity shows any error, provide the
  Console error and the whole affected file will be revised.
