using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

// Additive bridge for the client's smo-vr/1 contract. It does NOT change the
// original flat-JSON TelemetryReceiver or local Python replay server.
// The official simulator is READ ONLY: never send our private playback commands
// to TCP 8100. Channel 3 requests need flight-director approval.
[DefaultExecutionOrder(-500)]
public class EOSATOfficialVRBridge : MonoBehaviour
{
    public enum SourceMode { ExistingCsvReplay = 0, OfficialSampleReplay = 1, OfficialLive = 2 }

    [Header("Source - existing mode remains available")]
    public SourceMode source = SourceMode.ExistingCsvReplay;
    public string simulatorHost = "127.0.0.1";
    public int statePort = 8100;
    public int requestPort = 8104;
    public bool connectOptionalPowerChannel = false;
    public int powerPort = 8102;
    public string teamId = "GNG1103";

    [Header("Scene objects (auto-detected if empty)")]
    public TelemetryReceiver existingCsvReceiver;
    public TelemetryDisplay telemetryDisplay;
    public SolarPanelController solarController;
    public Transform satellite;
    public Transform earth;
    public Transform sunObject;
    public Light sunDirectionalLight;

    [Header("Coordinates: ECI km -> existing Earth radius 5 units")]
    public float visualEarthRadiusUnits = 5f;
    public Vector3 spacecraftModelAxisOffsetEuler = Vector3.zero;
    public float earthLongitudeCorrectionDegrees = 0f;
    public bool rotateEarthFromGmst = true;
    public bool updateSunLight = true;
    [Range(0f, .35f)] public float earthshine = .08f;

    [Header("Fixed flaps (+Y and -Y); never use sada_angle_deg")]
    public bool positiveYWingIsLeftHinge = true;
    public bool driveWingHinges = true;

    [Header("Offline sample replay; official LIVE is never seekable")]
    public bool beginSamplePaused = false;
    public float defaultSampleSpeed = 1f;
    public bool loopSample = false;

    public bool IsOfficial => isActiveAndEnabled && source != SourceMode.ExistingCsvReplay;
    public bool IsLive => IsOfficial && source == SourceMode.OfficialLive;
    public bool HasFrame { get; private set; }
    public bool IsConnected { get; private set; }
    public bool CanControlPlayback => IsOfficial && source == SourceMode.OfficialSampleReplay && sample.Count > 1;
    public bool IsPaused { get; private set; }
    public bool IsAtEnd => CanControlPlayback && CurrentMET >= EndMET - .02;
    public float PlaybackSpeed { get; private set; } = 1f;
    public double CurrentMET { get; private set; }
    public double StartMET { get; private set; }
    public double EndMET { get; private set; }
    public float PlaybackNormalized => EndMET <= StartMET ? 0f : Mathf.Clamp01((float)((CurrentMET - StartMET) / (EndMET - StartMET)));
    public float AltitudeKm { get; private set; }
    public float VelocityKmS { get; private set; }
    public bool InEclipse { get; private set; }
    public bool GroundContact { get; private set; }
    public string GroundStation { get; private set; } = "";
    public string MissionPhase { get; private set; } = "";
    public string AocsMode { get; private set; } = "";
    public string SimTimestamp { get; private set; } = "";
    public string AntennaState { get; private set; } = "UNKNOWN";
    public string AntennaSensorState { get; private set; } = "UNKNOWN";
    public string WingPyState { get; private set; } = "UNKNOWN";
    public string WingMyState { get; private set; } = "UNKNOWN";
    public float WingPyFraction { get; private set; }
    public float WingMyFraction { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public Vector3 SunDirection { get; private set; }
    public string AlertMessage { get; private set; } = "";
    public bool HasCriticalAlert { get; private set; }
    public float LastFrameRealtime { get; private set; }
    public float LinkAgeSeconds => HasFrame ? Time.realtimeSinceStartup - LastFrameRealtime : float.PositiveInfinity;
    public bool HasPower => lastPower != null;
    public float BusVoltageV => HasPower ? lastPower.bus_voltage_v : 0f;
    public float GeneratedWatts => HasPower ? lastPower.generated_w : 0f;
    public float ConsumedWatts => HasPower ? lastPower.consumed_w : 0f;
    public float NetWatts => HasPower ? lastPower.net_w : 0f;
    public bool HasBatteryCharge => HasPower && lastPower.battery != null;
    public float BatteryPercent => HasBatteryCharge ? lastPower.battery.soc_pct : 0f;
    public string RequestStatus { get; private set; } = "";
    public int LastSequence { get; private set; } = -1;
    public int ParseErrors { get; private set; }
    private float lastRequestAt = -1000f;
    private int openRequests;

    private readonly List<VrState> sample = new List<VrState>();
    private readonly ConcurrentQueue<string> incoming = new ConcurrentQueue<string>();
    private readonly ConcurrentQueue<string> incomingPower = new ConcurrentQueue<string>();
    private Power lastPower;
    private volatile bool running;
    private TcpClient liveClient;
    private Task receiverTask;
    private VrState current;
    private VrState previous;
    private float snapshotAtRealtime;
    private Quaternion earthBaseRotation;
    private float lightBaseIntensity = 1f;
    private bool sceneReady;
    private bool schemaApproved;

    [Serializable] public class VrState
    {
        public string type, schema, sim_time;
        public int seq, tick;
        public float met_s, speed;
        public Orbit orbit;
        public Attitude attitude;
        public SunData sun;
        public EarthData earth;
        public Deploy deploy;
        public Mission mission;
        public Power power;
    }
    [Serializable] public class Orbit
    {
        public float[] pos_eci_km, vel_eci_km_s;
        public float lat_deg, lon_deg, alt_km;
    }
    [Serializable] public class Attitude
    {
        public float[] q_body_to_eci, rate_body_deg_s;
        public string aocs_mode, pointing;
    }
    [Serializable] public class SunData
    {
        public float[] dir_eci, dir_body;
        public bool in_eclipse;
        public float sun_fraction;
    }
    [Serializable] public class EarthData
    {
        public float[] dir_body;
        public float gmst_deg, radius_km;
    }
    [Serializable] public class Deploy
    {
        public Wing wing_py, wing_my;
        public Antenna antenna;
        // Deliberately no sada_angle_deg: forbidden by the client guide, Issue 2.
    }
    [Serializable] public class Wing { public string state; public float fraction; }
    [Serializable] public class Antenna { public string state, sensor; public bool deployed; }
    [Serializable] public class Mission { public string sc_mode, phase, ground_station; public bool in_contact; }
    [Serializable] public class Power
    {
        public float bus_voltage_v, generated_w, consumed_w, net_w;
        public Battery battery;
    }
    [Serializable] public class Battery
    {
        public float soc_pct, voltage_v, current_a, temperature_c;
    }
    [Serializable] private class StatusReply
    {
        public string type = "status", team, state = "OK", text = "EOSAT Unity renderer";
        public int status_word, seq_ack;
        public float fps;
    }
    [Serializable] private class RequestMessage
    {
        public string type = "request", request, team, text;
    }
    [Serializable] private class RequestReply
    {
        public string type, id, state, request, note, reason;
    }
    [Serializable] private class Hello { public string type, schema, source; }

    private void Awake()
    {
        if (source == SourceMode.ExistingCsvReplay) return;
        if (existingCsvReceiver == null) existingCsvReceiver = GetComponent<TelemetryReceiver>();
        // Run before the old receiver's Start() so it never competes for the
        // same satellite, or opens a competing TCP connection on port 8100.
        if (existingCsvReceiver != null) existingCsvReceiver.enabled = false;
        if (solarController == null) solarController = FindFirstObjectByType<SolarPanelController>();
        if (solarController != null) solarController.enabled = false;
    }

    private void Start()
    {
        if (source == SourceMode.ExistingCsvReplay) return;
        if (telemetryDisplay == null) telemetryDisplay = GetComponent<TelemetryDisplay>();
        if (satellite == null)
        {
            GameObject found = GameObject.Find("EOSAT1_Satellite");
            if (found != null) satellite = found.transform;
        }
        if (earth == null)
        {
            GameObject found = GameObject.Find("Earth");
            if (found != null) earth = found.transform;
        }
        if (sunObject == null)
        {
            GameObject found = GameObject.Find("Sun");
            if (found != null) sunObject = found.transform;
        }
        if (sunDirectionalLight == null)
        {
            foreach (Light item in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (item.type == LightType.Directional) { sunDirectionalLight = item; break; }
        }
        if (earth != null) earthBaseRotation = earth.rotation;
        if (sunDirectionalLight != null) lightBaseIntensity = sunDirectionalLight.intensity;
        sceneReady = true;
        if (source == SourceMode.OfficialSampleReplay) LoadSample();
        else
        {
            running = true;
            receiverTask = Task.Run(LiveLoop);
            if (connectOptionalPowerChannel) Task.Run(PowerLoop);
        }
    }

    private void LoadSample()
    {
        TextAsset file = Resources.Load<TextAsset>("EOSAT_Client_Sample");
        if (file == null) { SetFault("Official sample missing from Assets/Resources/EOSAT_Client_Sample.txt", true); return; }
        using (StringReader reader = new StringReader(file.text))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (line.Contains("\"type\":\"hello\"")) continue;
                    VrState row = JsonUtility.FromJson<VrState>(line);
                    if (IsValid(row)) sample.Add(row);
                }
                catch (Exception) { ParseErrors++; }
            }
        }
        sample.Sort((a, b) => a.met_s.CompareTo(b.met_s));
        if (sample.Count < 2) { SetFault("Official sample contains fewer than 2 valid states.", true); return; }
        StartMET = sample[0].met_s;
        EndMET = sample[sample.Count - 1].met_s;
        CurrentMET = StartMET;
        PlaybackSpeed = Mathf.Max(.1f, defaultSampleSpeed);
        IsPaused = beginSamplePaused;
        IsConnected = true; // Local file loaded (not a network connection).
        ApplyState(sample[0], true);
        Debug.Log("EOSAT official sample: " + sample.Count + " states, MET " + StartMET + "-" + EndMET +
                  ". Offline replay only; real simulator cannot be paused remotely.");
    }

    private void LiveLoop()
    {
        // Socket reads and JSON framing never execute on Unity's render thread.
        // Keep partial lines until the newline arrives; a damaged line is
        // discarded without taking down the connection.
        byte[] chunk = new byte[8192];
        while (running)
        {
            try
            {
                using (TcpClient conn = new TcpClient())
                {
                    liveClient = conn;
                    conn.Connect(simulatorHost, statePort);
                    conn.NoDelay = true;
                    using (NetworkStream stream = conn.GetStream())
                    using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        List<byte> pending = new List<byte>(4096);
                        float nextStatus = Environment.TickCount / 1000f + 1f;
                        while (running && conn.Connected)
                        {
                            if (stream.DataAvailable)
                            {
                                int n = stream.Read(chunk, 0, chunk.Length);
                                if (n <= 0) break;
                                for (int i = 0; i < n; i++)
                                {
                                    if (chunk[i] == (byte)'\n')
                                    {
                                        if (pending.Count > 0 && pending.Count <= 4096)
                                        {
                                            string line = Encoding.UTF8.GetString(pending.ToArray()).TrimEnd('\r');
                                            if (incoming.Count < 1000) incoming.Enqueue(line);
                                        }
                                        pending.Clear();
                                    }
                                    else pending.Add(chunk[i]);
                                    if (pending.Count > 4096) pending.Clear();
                                }
                            }
                            float now = Environment.TickCount / 1000f;
                            if (now >= nextStatus)
                            {
                                nextStatus = now + 1f;
                                int word = Volatile.Read(ref statusBits);
                                StatusReply status = new StatusReply {
                                    team = teamId,
                                    status_word = word,
                                    seq_ack = LastSequence,
                                    fps = renderFps,
                                    state = (word & 15) == 15 ? "OK" : "WARN"
                                };
                                writer.WriteLine(JsonUtility.ToJson(status));
                            }
                            Thread.Sleep(20);
                        }
                    }
                }
            }
            catch (Exception) { /* Reconnect every 2 seconds. */ }
            finally { liveClient = null; }
            if (running) Thread.Sleep(2000);
        }
    }
    private void PowerLoop()
    {
        while (running)
        {
            try
            {
                using (TcpClient conn = new TcpClient())
                {
                    conn.Connect(simulatorHost, powerPort);
                    using (StreamReader reader = new StreamReader(conn.GetStream(), Encoding.UTF8))
                    {
                        conn.ReceiveTimeout = 1000;
                        while (running)
                        {
                            try
                            {
                                string line = reader.ReadLine();
                                if (line == null) break;
                                if (incomingPower.Count < 100) incomingPower.Enqueue(line);
                            }
                            catch (IOException) { /* Timeout; continue. */ }
                        }
                    }
                }
            }
            catch (Exception) { /* Power channel is optional. */ }
            if (running) Thread.Sleep(2000);
        }
    }
    private int statusBits = 0;
    private float renderFps = 0f;

    private void Update()
    {
        if (!sceneReady) return;
        if (source == SourceMode.OfficialSampleReplay && sample.Count > 1)
        {
            if (!IsPaused)
            {
                CurrentMET += Time.unscaledDeltaTime * PlaybackSpeed;
                if (CurrentMET > EndMET)
                {
                    CurrentMET = loopSample ? StartMET : EndMET;
                    if (!loopSample) IsPaused = true;
                }
            }
            ApplyAtSampleTime(CurrentMET);
        }
        else if (source == SourceMode.OfficialLive)
        {
            int powerCount = 0;
            while (powerCount++ < 30 && incomingPower.TryDequeue(out string powerLine))
            {
                try
                {
                    VrState powerFrame = JsonUtility.FromJson<VrState>(powerLine);
                    if (powerFrame != null && powerFrame.type == "state" && powerFrame.power != null)
                        lastPower = powerFrame.power;
                }
                catch (Exception) { /* Ignore unsupported optional channel messages. */ }
            }
            int processed = 0;
            while (processed++ < 100 && incoming.TryDequeue(out string line))
            {
                try
                {
                    if (line.Contains("\"type\":\"hello\""))
                    {
                        Hello hello = JsonUtility.FromJson<Hello>(line);
                        schemaApproved = hello != null && hello.schema == "smo-vr/1";
                        if (!schemaApproved)
                            SetFault("Unsupported VR interface schema. Expected smo-vr/1.", true);
                        continue;
                    }
                    VrState state = JsonUtility.FromJson<VrState>(line);
                    if (state != null && state.type == "state")
                    {
                        if (!schemaApproved) { SetFault("VR connection has no valid smo-vr/1 hello.", true); continue; }
                        if (!string.IsNullOrEmpty(state.schema) && state.schema != "smo-vr/1")
                        { SetFault("Unsupported VR state schema: " + state.schema, true); continue; }
                        if (!IsValid(state)) { ParseErrors++; SetFault("Invalid live VR state ignored.", true); continue; }
                        previous = current;
                        current = state;
                        snapshotAtRealtime = Time.realtimeSinceStartup;
                        if (previous != null && (state.met_s < previous.met_s ||
                                Mathf.Abs(state.met_s - previous.met_s) > 20f))
                            previous = null; // Instructor may load a saved time; never interpolate through Earth.
                        ApplyState(state, previous == null);
                        IsConnected = true;
                    }
                }
                catch (Exception e) { ParseErrors++; SetFault("Invalid VR JSON ignored: " + e.Message, false); }
            }
            if (current != null && previous != null && current.speed <= 10f)
            {
                // Extrapolate position from authoritative ECI velocity between the 1 Hz frames;
                // do not extrapolate across >1 second or during time jumps.
                float age = Mathf.Min(1f, Time.realtimeSinceStartup - snapshotAtRealtime);
                if (satellite != null && current.orbit != null && current.orbit.vel_eci_km_s != null)
                {
                    float s = visualEarthRadiusUnits / Mathf.Max(1f, current.earth.radius_km);
                    Vector3 delta = ConvertVector(current.orbit.vel_eci_km_s) * (age * current.speed * s);
                    satellite.position = Vector3.Lerp(satellite.position,
                        ConvertVector(current.orbit.pos_eci_km) * s + delta,
                        1f - Mathf.Exp(-8f * Time.deltaTime));
                }
            }
            if (HasFrame && LinkAgeSeconds > 2f)
            {
                IsConnected = false;
                SetFault("VR state data older than 2 s; reconnecting / awaiting frames.", false);
            }
            else if (HasFrame) { IsConnected = true; ClearFault(); }
        }
        renderFps = Time.unscaledDeltaTime > .001f ? 1f / Time.unscaledDeltaTime : 0f;
        int word = 0x4; // rendering
        if (HasFrame) word |= 0x1;
        if (HasFrame && !HasCriticalAlert) word |= 0x2;
        if (HasFrame && (source == SourceMode.OfficialSampleReplay || LinkAgeSeconds < 2f)) word |= 0x8;
        Volatile.Write(ref statusBits, word);
    }

    private void ApplyAtSampleTime(double met)
    {
        int lo = 0, hi = sample.Count - 1;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (sample[mid].met_s <= met) lo = mid; else hi = mid - 1; }
        VrState a = sample[lo];
        VrState b = sample[Mathf.Min(lo + 1, sample.Count - 1)];
        // The offline sample contains five-second keyframes. Interpolate even at
        // 20x/40x so each rendered frame has a continuous position and attitude.
        // Seeking and real live-time jumps still reset to the authoritative frame.
        if (b.met_s <= a.met_s)
        {
            ApplyState(a, true);
            return;
        }
        float t = Mathf.Clamp01((float)((met - a.met_s) / (b.met_s - a.met_s)));
        // Apply categorical states from the nearer frame; interpolate only continuous quantities.
        VrState discrete = t < .5f ? a : b;
        ApplyState(discrete, false, a, b, t);
    }

    private void ApplyState(VrState state, bool snap, VrState a = null, VrState b = null, float t = 0f)
    {
        if (state == null) return;
        VrState first = a ?? state, last = b ?? state;
        float visualScale = visualEarthRadiusUnits / Mathf.Max(1f, state.earth.radius_km);
        // Cubic Hermite in ECI km. The client supplies velocity (km/s), which
        // makes the position and its first derivative continuous at each 5 s
        // sample boundary. This greatly reduces the visible micro-jumps.
        Vector3 p0 = ConvertVector(first.orbit.pos_eci_km);
        Vector3 p1 = ConvertVector(last.orbit.pos_eci_km);
        Vector3 pKm = Vector3.LerpUnclamped(p0, p1, t);
        float segmentSeconds = last.met_s - first.met_s;
        if (source == SourceMode.OfficialSampleReplay && segmentSeconds > 0.0001f &&
            first.orbit.vel_eci_km_s != null && last.orbit.vel_eci_km_s != null &&
            first.orbit.vel_eci_km_s.Length >= 3 && last.orbit.vel_eci_km_s.Length >= 3)
        {
            Vector3 m0 = ConvertVector(first.orbit.vel_eci_km_s) * segmentSeconds;
            Vector3 m1 = ConvertVector(last.orbit.vel_eci_km_s) * segmentSeconds;
            float t2 = t * t;
            float t3 = t2 * t;
            pKm = (2f*t3 - 3f*t2 + 1f)*p0 + (t3 - 2f*t2 + t)*m0 +
                  (-2f*t3 + 3f*t2)*p1 + (t3 - t2)*m1;
        }
        Vector3 p = pKm * visualScale;
        Quaternion q = Quaternion.Slerp(ConvertQuaternion(first.attitude.q_body_to_eci),
            ConvertQuaternion(last.attitude.q_body_to_eci), t) * Quaternion.Euler(spacecraftModelAxisOffsetEuler);
        if (satellite != null)
        {
            if (snap || source == SourceMode.OfficialSampleReplay) satellite.SetPositionAndRotation(p, q);
            else
            {
                float blend = current != null && current.speed > 10f ? 1f : 1f - Mathf.Exp(-8f * Time.deltaTime);
                satellite.SetPositionAndRotation(Vector3.Lerp(satellite.position, p, blend), Quaternion.Slerp(satellite.rotation, q, blend));
            }
        }
        if (rotateEarthFromGmst && earth != null)
            earth.rotation = Quaternion.AngleAxis(state.earth.gmst_deg + earthLongitudeCorrectionDegrees, Vector3.up) * earthBaseRotation;
        SunDirection = ConvertVector(state.sun.dir_eci).normalized;
        if (sunObject != null && SunDirection.sqrMagnitude > .0001f && satellite != null)
            sunObject.position = satellite.position + SunDirection * 35f;
        if (sunDirectionalLight != null && updateSunLight && SunDirection.sqrMagnitude > .0001f)
        {
            sunDirectionalLight.transform.rotation = Quaternion.LookRotation(-SunDirection, Vector3.up);
            sunDirectionalLight.intensity = lightBaseIntensity * Mathf.Lerp(earthshine, 1f, state.sun.sun_fraction);
        }
        AltitudeKm = Mathf.Lerp(first.orbit.alt_km, last.orbit.alt_km, t);
        VelocityKmS = Vector3.Lerp(ConvertVector(first.orbit.vel_eci_km_s), ConvertVector(last.orbit.vel_eci_km_s), t).magnitude;
        InEclipse = state.sun.in_eclipse;
        GroundContact = state.mission != null && state.mission.in_contact;
        GroundStation = state.mission != null ? state.mission.ground_station : "";
        MissionPhase = state.mission != null ? state.mission.phase : "";
        AocsMode = state.attitude.aocs_mode;
        SimTimestamp = state.sim_time;
        Latitude = state.orbit.lat_deg;
        Longitude = state.orbit.lon_deg;
        WingPyFraction = Mathf.Lerp(first.deploy.wing_py.fraction, last.deploy.wing_py.fraction, t);
        WingMyFraction = Mathf.Lerp(first.deploy.wing_my.fraction, last.deploy.wing_my.fraction, t);
        WingPyState = state.deploy.wing_py.state;
        WingMyState = state.deploy.wing_my.state;
        AntennaState = state.deploy.antenna != null ? state.deploy.antenna.state : "UNKNOWN";
        AntennaSensorState = state.deploy.antenna != null ? state.deploy.antenna.sensor : "UNKNOWN";
        if (state.power != null) lastPower = state.power;
        if (driveWingHinges) DriveFlaps(WingPyFraction, WingMyFraction);
        if (telemetryDisplay != null) telemetryDisplay.SetTelemetry(AltitudeKm, VelocityKmS, InEclipse);
        if (source == SourceMode.OfficialLive) CurrentMET = state.met_s;
        HasFrame = true;
        LastFrameRealtime = Time.realtimeSinceStartup;
        LastSequence = state.seq;
    }

    private void DriveFlaps(float py, float my)
    {
        if (solarController == null) return;
        Transform plus = positiveYWingIsLeftHinge ? solarController.leftHinge : solarController.rightHinge;
        Transform minus = positiveYWingIsLeftHinge ? solarController.rightHinge : solarController.leftHinge;
        float plusStowed = positiveYWingIsLeftHinge ? solarController.leftStowedAngle : solarController.rightStowedAngle;
        float minusStowed = positiveYWingIsLeftHinge ? solarController.rightStowedAngle : solarController.leftStowedAngle;
        float plusDeployed = positiveYWingIsLeftHinge ? solarController.leftDeployedAngle : solarController.rightDeployedAngle;
        float minusDeployed = positiveYWingIsLeftHinge ? solarController.rightDeployedAngle : solarController.leftDeployedAngle;
        SetHinge(plus, Mathf.LerpAngle(plusStowed, plusDeployed, Mathf.Clamp01(py)));
        SetHinge(minus, Mathf.LerpAngle(minusStowed, minusDeployed, Mathf.Clamp01(my)));
    }
    private void SetHinge(Transform hinge, float angle)
    {
        if (hinge == null) return;
        Vector3 e = hinge.localEulerAngles;
        switch (solarController.rotationAxis)
        {
            case SolarPanelController.RotationAxis.X: e.x = angle; break;
            case SolarPanelController.RotationAxis.Y: e.y = angle; break;
            case SolarPanelController.RotationAxis.Z: e.z = angle; break;
        }
        hinge.localEulerAngles = e;
    }

    private static Vector3 ConvertVector(float[] a) => a != null && a.Length >= 3 ? new Vector3(a[0], a[2], a[1]) : Vector3.zero;
    private static Quaternion ConvertQuaternion(float[] a) => a != null && a.Length >= 4 ?
        new Quaternion(-a[0], -a[2], -a[1], a[3]).normalized : Quaternion.identity;
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private bool IsValid(VrState state)
    {
        if (state == null || state.type != "state" || state.orbit == null || state.attitude == null ||
            state.earth == null || state.sun == null || state.deploy == null ||
            state.deploy.wing_py == null || state.deploy.wing_my == null ||
            state.orbit.pos_eci_km == null || state.orbit.pos_eci_km.Length != 3 ||
            state.orbit.vel_eci_km_s == null || state.orbit.vel_eci_km_s.Length != 3 ||
            state.attitude.q_body_to_eci == null || state.attitude.q_body_to_eci.Length != 4 ||
            state.sun.dir_eci == null || state.sun.dir_eci.Length != 3 ||
            state.earth.radius_km <= 0f || !Finite(state.met_s)) return false;
        foreach (float x in state.orbit.pos_eci_km) if (!Finite(x)) return false;
        foreach (float x in state.orbit.vel_eci_km_s) if (!Finite(x)) return false;
        float n2 = 0f;
        foreach (float x in state.attitude.q_body_to_eci) { if (!Finite(x)) return false; n2 += x * x; }
        return n2 >= .64f && n2 <= 1.44f && Finite(state.orbit.alt_km) &&
               state.orbit.alt_km > -100f && Finite(state.sun.sun_fraction);
    }
    private void SetFault(string message, bool critical) { AlertMessage = message; HasCriticalAlert = critical; }
    private void ClearFault() { AlertMessage = ""; HasCriticalAlert = false; }

    public void TogglePause() { if (CanControlPlayback) IsPaused = !IsPaused; }
    public void SetPaused(bool value) { if (CanControlPlayback) IsPaused = value; }
    public void SetPlaybackSpeed(float value) { if (CanControlPlayback) PlaybackSpeed = Mathf.Clamp(value, .1f, 100f); }
    public void SeekNormalized(float fraction)
    {
        if (!CanControlPlayback) return;
        CurrentMET = StartMET + Mathf.Clamp01(fraction) * (EndMET - StartMET);
        ApplyAtSampleTime(CurrentMET);
    }
    public void RestartPlayback()
    {
        if (!CanControlPlayback) return;
        CurrentMET = StartMET;
        IsPaused = false;
        ApplyAtSampleTime(CurrentMET);
    }

    public void RequestDeployment(string command)
    {
        if (!IsLive || (command != "deploy_antenna" && command != "deploy_wing_py" &&
            command != "deploy_wing_my" && command != "deploy_both_wings"))
        {
            RequestStatus = "Requests require official live channel 3; sample replay is read-only.";
            return;
        }
        if (Time.realtimeSinceStartup - lastRequestAt < 2f)
        {
            RequestStatus = "Wait at least 2 seconds between requests.";
            return;
        }
        if (Interlocked.CompareExchange(ref openRequests, 0, 0) >= 3)
        {
            RequestStatus = "Three requests already open; await a decision.";
            return;
        }
        lastRequestAt = Time.realtimeSinceStartup;
        Interlocked.Increment(ref openRequests);
        RequestStatus = "CONNECTING TO FLIGHT DIRECTOR...";
        Task.Run(() => SendRequestOnce(command));
    }
    private void SendRequestOnce(string command)
    {
        try
        {
            using (TcpClient client = new TcpClient())
            {
                client.Connect(simulatorHost, requestPort);
                using (NetworkStream stream = client.GetStream())
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true })
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    stream.ReadTimeout = 2500;
                    writer.WriteLine(JsonUtility.ToJson(new RequestMessage { request = command,
                        team = teamId, text = "VR viewer deployment request; requires flight director approval" }));
                    DateTime expiresAt = DateTime.UtcNow.AddMinutes(16);
                    bool finished = false;
                    while (running && !finished && DateTime.UtcNow < expiresAt)
                    {
                        string line;
                        try { line = reader.ReadLine(); }
                        catch (IOException) { continue; } // Director may decide minutes later.
                        if (line == null) break;
                        RequestReply reply;
                        try { reply = JsonUtility.FromJson<RequestReply>(line); }
                        catch (Exception) { continue; }
                        if (reply == null || string.IsNullOrEmpty(reply.type) || !reply.type.StartsWith("request_")) continue;
                        string status = reply.state;
                        if (reply.type == "request_rejected") status = "REJECTED: " + reply.reason;
                        string note = string.IsNullOrEmpty(reply.note) ? "" : " — " + reply.note;
                        incomingRequestStatuses.Enqueue(command + ": " + status + " (" + reply.id + ")" + note);
                        finished = reply.type == "request_rejected" || (reply.type == "request_update" &&
                            (status == "SENT" || status == "DECLINED" || status == "EXPIRED"));
                    }
                    if (!finished) incomingRequestStatuses.Enqueue(command + ": request follow-up unavailable / expired");
                }
            }
        }
        catch (Exception e) { incomingRequestStatuses.Enqueue("Channel 3 unavailable: " + e.Message); }
        finally { Interlocked.Decrement(ref openRequests); }
    }
    private readonly ConcurrentQueue<string> incomingRequestStatuses = new ConcurrentQueue<string>();
    private void LateUpdate()
    {
        while (incomingRequestStatuses.TryDequeue(out string status)) RequestStatus = status;
    }
    private void OnDestroy()
    {
        running = false;
        try { liveClient?.Close(); } catch (Exception) { }
    }
}
