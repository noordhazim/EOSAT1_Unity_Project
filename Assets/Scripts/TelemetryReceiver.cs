using UnityEngine;
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;

// Receives interpolated Python telemetry at ~40 Hz and displays it smoothly
// at Unity's frame rate. Python remains authoritative for mission time.
public class TelemetryReceiver : MonoBehaviour
{
    public TelemetryDisplay telemetryDisplay;

    [Header("Satellite Motion")]
    public Transform satellite;
    public float smoothSpeed = 20f; // Legacy setting; time-based interpolation is now used.

    [Header("Interpolation")]
    [Range(0.02f, 0.20f)] public float interpolationDelaySeconds = 0.07f;

    [Header("Legacy options (retained to preserve Inspector data)")]
    public int maxBufferedFrames = 200000;
    public bool beginAtFirstFrame = true;

    public Vector3 SunDirection { get; private set; }
    public double CurrentMET { get; private set; }
    public double BufferedStartMET { get; private set; }
    public double BufferedEndMET { get; private set; }
    public int BufferedFrames { get; private set; }
    public bool HasTelemetry { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsConnected => socketConnected;
    public float PlaybackSpeed { get; private set; } = 1f;
    public bool GroundContact { get; private set; }
    public bool IsAtLiveEdge => HasTelemetry && CurrentMET >= BufferedEndMET - 0.05;
    public float PlaybackNormalized => BufferedEndMET <= BufferedStartMET
        ? 0f : Mathf.Clamp01((float)((CurrentMET - BufferedStartMET) / (BufferedEndMET - BufferedStartMET)));

    [Serializable]
    private class TelemetryPacket
    {
        public string type;
        public float met, altitude, velocity;
        public bool inEclipse, groundContact, paused, atEnd;
        public float startMET, endMET, playbackSpeed;
        public int frameCount;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW;
        public float sunX, sunY, sunZ;
    }

    [Serializable]
    private class PlaybackCommand
    {
        public string cmd;
        public float value;
    }

    private class Snapshot
    {
        public double met;
        public Vector3 position;
        public Quaternion rotation;
    }

    private readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();
    private readonly List<Snapshot> history = new List<Snapshot>(64);
    private readonly object sendLock = new object();
    private TcpClient client;
    private StreamWriter writer;
    private volatile bool running;
    private volatile bool socketConnected;
    private float lastReceiveRealtime;
    private bool snapNextPose = true;
    private bool seekPending;
    private bool serverAtEnd;

    private void Start()
    {
        running = true;
        Task.Run(ReadSocket);
    }

    private void ReadSocket()
    {
        while (running)
        {
            try
            {
                using (TcpClient connection = new TcpClient())
                {
                    client = connection;
                    connection.NoDelay = true;
                    connection.Connect("127.0.0.1", 8100);
                    NetworkStream stream = connection.GetStream();
                    lock (sendLock)
                    {
                        writer = new StreamWriter(stream) { AutoFlush = true };
                        socketConnected = true;
                    }
                    using (StreamReader reader = new StreamReader(stream))
                    {
                        string line;
                        while (running && (line = reader.ReadLine()) != null)
                            messages.Enqueue(line);
                    }
                }
            }
            catch (Exception)
            {
                // Python can be started after Unity. Reconnect automatically.
            }
            finally
            {
                lock (sendLock)
                {
                    socketConnected = false;
                    writer = null;
                }
            }
            if (running) Thread.Sleep(500);
        }
    }

    private void Update()
    {
        int count = 0;
        while (count++ < 2000 && messages.TryDequeue(out string json))
        {
            try
            {
                TelemetryPacket packet = JsonUtility.FromJson<TelemetryPacket>(json);
                if (packet == null || packet.type != "telemetry") continue;
                Accept(packet);
            }
            catch (Exception e)
            {
                Debug.LogWarning("EOSAT telemetry packet ignored: " + e.Message);
            }
        }

        if (history.Count == 0 || satellite == null) return;

        Snapshot newest = history[history.Count - 1];
        double met;
        if (IsPaused || serverAtEnd)
            met = newest.met;
        else
        {
            double age = Mathf.Max(0f, Time.realtimeSinceStartup - lastReceiveRealtime);
            met = newest.met + (age - interpolationDelaySeconds) * PlaybackSpeed;
            met = Math.Max(history[0].met, Math.Min(met, newest.met + PlaybackSpeed * 0.04));
            met = Math.Min(BufferedEndMET, met);
        }

        // Reconstruct pose at the exact mission time, not via a low-pass camera lag.
        Snapshot before = history[0];
        Snapshot after = history[history.Count - 1];
        if (met <= before.met) after = before;
        else
        {
            for (int i = 1; i < history.Count; i++)
            {
                if (history[i].met >= met)
                {
                    before = history[i - 1];
                    after = history[i];
                    break;
                }
                before = history[i - 1];
                after = history[i];
            }
        }
        if (met > newest.met && history.Count > 1)
        {
            before = history[history.Count - 2];
            after = newest;
        }

        float t = after.met - before.met < 1e-6
            ? 1f : (float)((met - before.met) / (after.met - before.met));
        Vector3 position = Vector3.LerpUnclamped(before.position, after.position, t);
        Quaternion rotation = Quaternion.SlerpUnclamped(before.rotation, after.rotation, t);
        satellite.SetPositionAndRotation(position, rotation);
        CurrentMET = met;
        snapNextPose = false;
    }

    private void Accept(TelemetryPacket packet)
    {
        BufferedStartMET = packet.startMET;
        BufferedEndMET = packet.endMET;
        BufferedFrames = packet.frameCount;
        PlaybackSpeed = packet.playbackSpeed > 0f ? packet.playbackSpeed : PlaybackSpeed;
        IsPaused = packet.paused;
        serverAtEnd = packet.atEnd;
        GroundContact = packet.groundContact;
        HasTelemetry = true;

        Vector3 sun = new Vector3(packet.sunX, packet.sunY, packet.sunZ);
        if (sun.sqrMagnitude > .0001f) SunDirection = sun.normalized;
        if (telemetryDisplay != null)
            telemetryDisplay.SetTelemetry(packet.altitude, packet.velocity, packet.inEclipse);

        Snapshot next = new Snapshot
        {
            met = packet.met,
            position = new Vector3(packet.posX, packet.posY, packet.posZ),
            rotation = new Quaternion(packet.rotX, packet.rotY, packet.rotZ, packet.rotW).normalized
        };

        if (seekPending || (history.Count > 0 &&
            (packet.met < history[history.Count - 1].met - .001 ||
            packet.met - history[history.Count - 1].met > Mathf.Max(6f, PlaybackSpeed * .35f))))
        {
            history.Clear();
            snapNextPose = true;
            seekPending = false;
        }

        if (history.Count == 0 || Math.Abs(next.met - history[history.Count - 1].met) > 1e-6)
            history.Add(next);
        else
            history[history.Count - 1] = next;

        if (history.Count > 96) history.RemoveRange(0, history.Count - 96);
        lastReceiveRealtime = Time.realtimeSinceStartup;
        if (snapNextPose && satellite != null)
        {
            satellite.SetPositionAndRotation(next.position, next.rotation);
            CurrentMET = next.met;
        }
    }

    private void Send(string command, float value = 0f)
    {
        lock (sendLock)
        {
            if (!socketConnected || writer == null)
            {
                Debug.LogWarning("Start the Python telemetry server before using playback controls.");
                return;
            }
            try
            {
                writer.WriteLine(JsonUtility.ToJson(new PlaybackCommand { cmd = command, value = value }));
            }
            catch (Exception e)
            {
                Debug.LogWarning("EOSAT playback command failed: " + e.Message);
            }
        }
    }

    public void TogglePause() { SetPaused(!IsPaused); }
    public void SetPaused(bool paused)
    {
        IsPaused = paused;
        Send("pause", paused ? 1f : 0f);
    }
    public void SetPlaybackSpeed(float speed)
    {
        PlaybackSpeed = Mathf.Clamp(speed, .1f, 200f);
        Send("speed", PlaybackSpeed);
    }
    public void SeekNormalized(float normalized)
    {
        if (BufferedEndMET <= BufferedStartMET) return;
        float met = (float)(BufferedStartMET + Mathf.Clamp01(normalized) *
                             (BufferedEndMET - BufferedStartMET));
        seekPending = true;
        Send("seek", met);
    }
    public void RestartPlayback()
    {
        seekPending = true;
        Send("restart");
    }
    private void OnDestroy()
    {
        running = false;
        try { client?.Close(); } catch (Exception) { }
    }
}
