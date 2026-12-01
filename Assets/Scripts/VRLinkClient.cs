// VRLinkClient.cs — smo-vr/1 starter client for Unity (C#).
//
// STARTING POINT, NOT A FINISHED PRODUCT. It has not been compiled against a
// particular Unity version: expect to adjust it. It shows the three things
// every team needs: (1) read newline-delimited JSON from a TCP socket on a
// background thread, (2) hand the newest frame to the main thread and map
// the simulator's frames into Unity's, (3) send the optional status line.
//
// Setup: add to an empty GameObject, drag your satellite, Earth, sun light
// (Directional Light) and optional wing/antenna transforms into the slots,
// set host to the machine running the simulator or vr_stub.py.
//
// FRAMES (see docs/VR_INTERFACE_ICD.md):
//   Simulator ECI/body frames are RIGHT-handed, Z up.
//   Unity is LEFT-handed, Y up. Swapping Y and Z converts between them:
//     vector      (x, y, z)      -> (x, z, y)
//     quaternion  (x, y, z, w)   -> (-x, -z, -y, w)
using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

[Serializable] public class Header { public string type; public string schema; }
[Serializable] public class OrbitData { public float[] pos_eci_km; public float[] vel_eci_km_s; public float lat_deg; public float lon_deg; public float alt_km; }
[Serializable] public class AttitudeData { public float[] q_body_to_eci; public float[] rate_body_deg_s; public string aocs_mode; public string pointing; }
[Serializable] public class SunData { public float[] dir_eci; public float[] dir_body; public bool in_eclipse; public float sun_fraction; }
[Serializable] public class EarthData { public float[] dir_body; public float gmst_deg; public float radius_km; }
[Serializable] public class WingData { public string state; public float fraction; }
[Serializable] public class AntennaData { public string state; public bool deployed; public string sensor; }
// sada_angle_deg: DO NOT USE for the VR project. The wings are fixed flaps (ICD section 6b); it is parsed only so the JSON maps cleanly.
[Serializable] public class DeployData { public WingData wing_py; public WingData wing_my; public float sada_angle_deg; public AntennaData antenna; }
[Serializable] public class MissionData { public string sc_mode; public string phase; public bool in_contact; public string ground_station; }
[Serializable] public class StateFrame {
    public string type; public string schema; public long seq; public string sim_time; public double met_s; public long tick; public float speed;
    public OrbitData orbit; public AttitudeData attitude; public SunData sun; public EarthData earth; public DeployData deploy; public MissionData mission;
}

public class VRLinkClient : MonoBehaviour
{
    [Header("Connection")]
    public string host = "127.0.0.1";
    public int port = 8100;
    public string team = "T00";
    public bool sendStatus = true;

    [Header("Scene (all optional)")]
    public Transform satellite;       // model built in the spacecraft body frame
    public Transform earth;           // sphere; texture prime meridian on local +X
    public Transform sunLight;        // a Directional Light
    public Transform wingPY, wingMY;  // hinge pivots of the two solar wings
    public Transform antenna;         // antenna elements (scaled when stowed)
    [Tooltip("km of real distance per Unity unit for placing the Earth")]
    public float kmPerUnit = 100f;

    public StateFrame Latest { get; private set; }
    public float LastReceivedRealtime { get; private set; } = -999f;
    private EOSATUnifiedReplay replay;
    private StateFrame pendingFrame;
    public bool IsPlaybackPaused
    {
        get
        {
            if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
            return replay != null && replay.isActiveAndEnabled && replay.HasFrame && replay.IsPaused;
        }
    }

    // Each enable cycle owns its socket and pending frame. A retiring worker
    // cannot clear a new connection or deliver data into a new Play session.
    private sealed class Connection
    {
        public readonly object Gate = new object();
        public volatile bool Running = true;
        public TcpClient Tcp;
        public volatile NetworkStream Stream;
        public Thread Worker;
        public string PendingLine;
        public string UnexpectedError;
    }
    private Connection connection;
    private float _lastFrameTime = -999f;
    private bool _lastParseOk;
    private long _lastSeq = -1;
    private float _nextReply;
    private bool reportedUnexpectedError;

    void OnEnable()
    {
        if (connection != null) return;
        Latest = null;
        pendingFrame = null;
        LastReceivedRealtime = -999f;
        _lastFrameTime = -999f;
        _lastParseOk = false;
        _lastSeq = -1;
        _nextReply = 0f;
        reportedUnexpectedError = false;
        var c = new Connection();
        connection = c;
        // Capture Inspector values on the main thread.
        string targetHost = host;
        int targetPort = port;
        c.Worker = new Thread(() => ReadLoop(c, targetHost, targetPort))
            { IsBackground = true, Name = "EOSAT live telemetry" };
        c.Worker.Start();
    }

    private static void ReadLoop(Connection c, string targetHost, int targetPort)
    {
        while (c.Running)
        {
            TcpClient tcp = null;
            try
            {
                tcp = new TcpClient();
                lock (c.Gate)
                {
                    if (!c.Running) return;
                    c.Tcp = tcp;
                }
                tcp.Connect(targetHost, targetPort);
                tcp.SendTimeout = 150;
                if (!c.Running) return;
                var stream = tcp.GetStream();
                c.Stream = stream;
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string line;
                    while (c.Running && (line = reader.ReadLine()) != null)
                    {
                        if (line.Length > 65536 || line.IndexOf("\"orbit\"", StringComparison.Ordinal) < 0) continue;
                        Interlocked.Exchange(ref c.PendingLine, line);
                    }
                }
            }
            // Offline replay is a supported mode. Refused connections, normal
            // disconnects and cancellation are not simulation errors.
            catch (SocketException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception e)
            {
                if (c.Running) Interlocked.Exchange(ref c.UnexpectedError, e.Message);
            }
            finally
            {
                c.Stream = null;
                lock (c.Gate)
                {
                    if (ReferenceEquals(c.Tcp, tcp)) c.Tcp = null;
                }
                try { tcp?.Close(); } catch { }
            }
            // Short sleeps make stopping during the retry delay responsive.
            for (int i = 0; i < 20 && c.Running; i++) Thread.Sleep(100);
        }
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool VectorValid(float[] values, int count)
    {
        if (values == null || values.Length != count) return false;
        foreach (float value in values) if (!Finite(value)) return false;
        return true;
    }

    private static bool FrameValid(StateFrame f)
    {
        if (f == null || f.type != "state" || f.schema != "smo-vr/1" ||
            f.orbit == null || f.attitude == null || f.sun == null || f.earth == null ||
            f.deploy == null || f.deploy.wing_py == null || f.deploy.wing_my == null ||
            f.deploy.antenna == null || f.mission == null) return false;
        if (!VectorValid(f.orbit.pos_eci_km, 3) || !VectorValid(f.orbit.vel_eci_km_s, 3) ||
            !VectorValid(f.attitude.q_body_to_eci, 4) || !VectorValid(f.attitude.rate_body_deg_s, 3) ||
            !VectorValid(f.sun.dir_eci, 3) || !Finite(f.earth.gmst_deg) ||
            !Finite(f.earth.radius_km) || f.earth.radius_km <= 0f ||
            !Finite(f.orbit.lat_deg) || !Finite(f.orbit.lon_deg) || !Finite(f.orbit.alt_km) ||
            !Finite(f.sun.sun_fraction) || !Finite(f.deploy.wing_py.fraction) ||
            !Finite(f.deploy.wing_my.fraction)) return false;
        var q = f.attitude.q_body_to_eci;
        var sun = f.sun.dir_eci;
        float qNorm = q[0]*q[0] + q[1]*q[1] + q[2]*q[2] + q[3]*q[3];
        float sunNorm = sun[0]*sun[0] + sun[1]*sun[1] + sun[2]*sun[2];
        return Finite(qNorm) && qNorm > 1e-8f && Finite(sunNorm) && sunNorm > 1e-8f;
    }

    void Update()
    {
        Connection c = connection;
        if (c == null) return;
        string unexpected = Interlocked.Exchange(ref c.UnexpectedError, null);
        if (unexpected != null && !reportedUnexpectedError)
        {
            reportedUnexpectedError = true;
            Debug.LogWarning("EOSAT live monitor: " + unexpected, this);
        }
        string line = Interlocked.Exchange(ref c.PendingLine, null);
        if (line != null)
        {
            try
            {
                var f = JsonUtility.FromJson<StateFrame>(line);
                _lastParseOk = FrameValid(f);
                if (_lastParseOk)
                {
                    pendingFrame = f;
                    LastReceivedRealtime = Time.unscaledTime;
                    _lastFrameTime = Time.time;
                    _lastSeq = f.seq;
                }
            }
            catch (Exception) { _lastParseOk = false; }
        }
        // Keep live monitoring separate from the authoritative recorded scene.
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        bool recorded = replay != null && replay.isActiveAndEnabled && replay.HasFrame;
        if (recorded && replay.IsPaused)
        {
            if (Latest == null && pendingFrame != null) Latest = pendingFrame;
        }
        else if (pendingFrame != null)
        {
            Latest = pendingFrame;
            pendingFrame = null;
            if (!recorded) Apply(Latest);
        }
        if (sendStatus && Time.time >= _nextReply)
        {
            _nextReply = Time.time + 1f;
            SendStatus();
        }
    }

    // Simulator (right-handed, Z up) -> Unity (left-handed, Y up)
    static Vector3 V(float[] a) => new Vector3(a[0], a[2], a[1]);
    static Quaternion Q(float[] q) => new Quaternion(-q[0], -q[2], -q[1], q[3]);

    void Apply(StateFrame f)
    {
        // Satellite-centred scene: the satellite stays at its own position,
        // everything else is placed around it.
        if (satellite != null)
            satellite.rotation = Q(f.attitude.q_body_to_eci);

        if (earth != null)
        {
            Vector3 origin = satellite != null ? satellite.position : Vector3.zero;
            float scale = Mathf.Max(0.001f, kmPerUnit);
            earth.position = origin - V(f.orbit.pos_eci_km) / scale;
            earth.localScale = Vector3.one * (2f * f.earth.radius_km / scale);
            // ECEF -> ECI is a rotation of +gmst about ECI Z (= Unity Y, sign
            // flips with the handedness).
            earth.rotation = Quaternion.AngleAxis(-f.earth.gmst_deg, Vector3.up);
        }

        if (sunLight != null)   // a light's forward is the direction light travels
            sunLight.rotation = Quaternion.LookRotation(-V(f.sun.dir_eci));

        // Deployment: 0 = stowed, 1 = deployed. Choose the hinge axis and
        // angles that suit YOUR model; 90 degrees folded is a placeholder.
        if (wingPY != null)
            wingPY.localRotation = Quaternion.Euler(0f, 0f, 90f * (1f - f.deploy.wing_py.fraction));
        if (wingMY != null)
            wingMY.localRotation = Quaternion.Euler(0f, 0f, -90f * (1f - f.deploy.wing_my.fraction));
        if (antenna != null)
            antenna.localScale = f.deploy.antenna.deployed ? Vector3.one : new Vector3(1f, 1f, 0.05f);
    }

    void SendStatus()
    {
        var s = connection != null ? connection.Stream : null;
        if (s == null) return;
        int word = 0;
        if (_lastFrameTime > 0f) word |= 1;                  // RX_OK
        if (_lastParseOk) word |= 2;                          // PARSE_OK
        word |= 4;                                            // RENDERING
        if (Time.time - _lastFrameTime < 2f) word |= 8;       // DATA_FRESH
        float fps = Time.smoothDeltaTime > 0f ? 1f / Time.smoothDeltaTime : 0f;
        string json = "{\"type\":\"status\",\"team\":\"" + team +
                      "\",\"status_word\":" + word +
                      ",\"state\":\"" + ((word & 0xF) == 0xF ? "OK" : "WARN") +
                      "\",\"seq_ack\":" + _lastSeq +
                      ",\"fps\":" + fps.ToString("F0", CultureInfo.InvariantCulture) + "}\n";
        var bytes = Encoding.UTF8.GetBytes(json);
        try { s.Write(bytes, 0, bytes.Length); } catch { }
    }

    private void StopConnection()
    {
        Connection c = connection;
        connection = null;
        if (c == null) return;
        c.Running = false;
        lock (c.Gate) { try { c.Tcp?.Close(); } catch { } }
        // Do not block the Unity main thread waiting for a network/DNS call.
        // The retired worker owns its state and cannot affect the next session.
        Interlocked.Exchange(ref c.PendingLine, null);
    }

    void OnDisable() { StopConnection(); }
    void OnDestroy() { StopConnection(); }
}
