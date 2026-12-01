using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

// Standalone offline replay for the official EOSAT-1 client sample (smo-vr/1).
// Does not replace Noor's scripts, camera controller, or UI.
// Recorded ECI position + body-to-ECI quaternion are authoritative. Current-date sky only remaps their display basis.
[DefaultExecutionOrder(400)]
[DisallowMultipleComponent]
public sealed class EOSATUnifiedReplay : MonoBehaviour
{
    [Header("Client sample (Assets/Resources/EOSAT_Client_Sample.txt)")]
    public TextAsset officialSample;
    [Tooltip("Legacy setting retained for scene compatibility. This replay now always starts paused.")]
    public bool startPaused = true;
    [Range(0.1f, 100f)] public float initialSpeed = 1f;
    public bool loopPlayback = false;

    [Header("Scene references (assigned automatically by setup)")]
    public Transform satellite;
    public Transform earth;
    public Transform sunVisual;
    public Light sunDirectionalLight;
    public float visualEarthRadius = 5f;
    public Vector3 modelAlignmentEuler = Vector3.zero;
    public float earthLongitudeCorrection = 0f;
    public bool rotateEarthFromGmst = true;
    public bool animateSolarWings = true;
    public bool updateNoorTelemetryDisplay = true;

    [Header("Smooth replay: continuous interpolation at ALL playback speeds")]
    [Tooltip("Hermite positions using supplied ECI velocity; Slerp satellite attitude, Earth angle and Sun direction between source frames. No artificial frame snapping at 20x/40x.")]
    public bool smoothBetweenSampleFrames = true;

    [Header("Astronomical environment")]
    [Tooltip("Use the computer UTC clock for the sky at the start of the original client replay. The sample itself is never replaced.")]
    public bool currentDateSkyOnStart = true;

    [Header("Sun depiction")]
    [Min(12f)] public float sunVisualDistance = 35f;

    public bool IsOfficial { get { return isActiveAndEnabled; } }
    public bool IsLive { get { return false; } }
    public bool HasFrame { get; private set; }
    public bool IsConnected { get { return HasFrame; } }
    public bool CanControlPlayback { get { return HasFrame && frames.Count > 1; } }
    public bool IsPaused { get; private set; }
    public float PlaybackSpeed { get; private set; } = 1f;
    public double CurrentMET { get; private set; }
    public double StartMET { get; private set; }
    public double EndMET { get; private set; }
    public float PlaybackNormalized { get { return EndMET > StartMET ? (float)((CurrentMET - StartMET) / (EndMET - StartMET)) : 0f; } }
    public float AltitudeKm { get; private set; }
    public float VelocityKmS { get; private set; }
    public float Latitude { get; private set; }
    public float Longitude { get; private set; }
    public bool InEclipse { get; private set; }
    public bool GroundContact { get; private set; }
    public string GroundStation { get; private set; } = "";
    public string MissionPhase { get; private set; } = "";
    public string SpacecraftMode { get; private set; } = "";
    public string AocsMode { get; private set; } = "";
    public int CurrentSampleSequence { get; private set; }
    public string PointingMode { get; private set; } = "UNKNOWN";
    public float BodyRateDegS { get; private set; } = float.NaN;
    public float SunFraction { get; private set; }
    public string SimTimestamp { get; private set; } = "";
    public string AntennaState { get; private set; } = "UNKNOWN";
    public string WingPyState { get; private set; } = "UNKNOWN";
    public string WingMyState { get; private set; } = "UNKNOWN";
    public float WingPyFraction { get; private set; }
    public float WingMyFraction { get; private set; }
    public float BatteryPercent { get; private set; }
    public bool HasBatteryPercent { get; private set; }
    public float GeneratedWatts { get; private set; }
    public bool HasPowerData { get; private set; }
    // SunDirection is the displayed astronomical direction; the original is retained separately.
    public Vector3 SunDirection { get; private set; }
    public Vector3 RecordedSunDirection { get; private set; }
    public bool SkyInEclipse { get; private set; }

    // Physical radial vector in the selected display basis, in Earth-scaled Unity units.
    // Use these for physical eclipse geometry, not the exaggerated visual orbit.
    public Vector3 PhysicalRadialPosition { get; private set; }
    public float PhysicalEarthRadius { get { return visualEarthRadius; } }
    public int VisualClearanceRevision { get { return unchecked((presentation != null ? presentation.ClearanceRevision : 0) + astronomyRevision * 100000); } }

    private EOSATOrbitPresentation presentation;
    private EOSATWarningSystem warningSystem;

    public Vector3 SpacecraftPosition
    {
        get { return satellite != null ? satellite.position : Vector3.zero; }
    }

    public string StatusMessage { get; private set; } = "Not started";

    [Serializable]
    private sealed class State
    {
        public string type, schema, sim_time;
        public int seq;
        public float met_s;
        public Orbit orbit;
        public Attitude attitude;
        public Sun sun;
        public Earth earth;
        public Deploy deploy;
        public Mission mission;
        public Power power;
    }

    [Serializable]
    private sealed class Orbit
    {
        public float[] pos_eci_km, vel_eci_km_s;
        public float lat_deg, lon_deg, alt_km;
    }

    [Serializable]
    private sealed class Attitude
    {
        public float[] q_body_to_eci, rate_body_deg_s;
        public string aocs_mode, pointing;
    }

    [Serializable]
    private sealed class Sun
    {
        public float[] dir_eci;
        public bool in_eclipse;
        public float sun_fraction;
    }

    [Serializable]
    private sealed class Earth
    {
        public float gmst_deg, radius_km;
    }

    [Serializable]
    private sealed class Deploy
    {
        public Wing wing_py, wing_my;
        public Antenna antenna;
    }

    [Serializable]
    private sealed class Wing
    {
        public string state;
        public float fraction;
    }

    [Serializable]
    private sealed class Antenna
    {
        public string state, sensor;
    }

    [Serializable]
    private sealed class Mission
    {
        public string sc_mode, phase, ground_station;
        public bool in_contact;
    }

    [Serializable]
    private sealed class Power
    {
        public float generated_w, bus_voltage_v;
        public Battery battery;
    }

    [Serializable]
    private sealed class Battery
    {
        public float soc_pct;
    }

    private readonly List<State> frames = new List<State>(1150);
    private Quaternion originalEarthRotation;
    private bool originalEarthRotationStored;
    private MonoBehaviour telemetryDisplay;
    private MonoBehaviour wingController;
    private Transform leftHinge, rightHinge;
    private float leftStowed, rightStowed, leftDeployed, rightDeployed;
    private string wingAxis = "Y";
    private int previousIndex = -1;
    private bool previousWarningTest;
    private readonly HashSet<int> timelineHolds = new HashSet<int>();

    public void BeginTimelineHold(int owner) { timelineHolds.Add(owner); }
    public void EndTimelineHold(int owner) { timelineHolds.Remove(owner); }

    private void Awake()
    {
        warningSystem = GetComponent<EOSATWarningSystem>();
        if (warningSystem == null)
            warningSystem = gameObject.AddComponent<EOSATWarningSystem>();

        warningSystem.Initialize(this);
        PlaybackSpeed = Mathf.Clamp(initialSpeed, .1f, 100f);

        // Ignore older serialized false values: the operator starts playback from the HUD.
        IsPaused = true;

        if (earth != null)
        {
            originalEarthRotation = earth.rotation;
            originalEarthRotationStored = true;
        }
    }

    private void Start()
    {
        if (officialSample == null)
            officialSample = Resources.Load<TextAsset>("EOSAT_Client_Sample");

        if (satellite == null)
            satellite = FindNamed("EOSAT1_Satellite");

        if (earth == null)
            earth = FindNamed("Earth");

        if (sunVisual == null)
            sunVisual = FindNamed("Sun");

        if (sunDirectionalLight == null)
        {
            foreach (Light item in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (item.type == LightType.Directional)
                {
                    sunDirectionalLight = item;
                    break;
                }
            }
        }

        if (earth != null && !originalEarthRotationStored)
        {
            originalEarthRotation = earth.rotation;
            originalEarthRotationStored = true;
        }

        BindNoorComponents();

        if (officialSample == null)
        {
            StatusMessage = "Missing Assets/Resources/EOSAT_Client_Sample.txt";

            if (warningSystem != null)
                warningSystem.ReportRecordingIssue(StatusMessage);

            Debug.LogError("EOSAT unified orbit: " + StatusMessage);
            return;
        }

        LoadFrames();

        if (frames.Count < 2)
        {
            StatusMessage = "No usable smo-vr/1 frames in sample";

            if (warningSystem != null)
                warningSystem.ReportRecordingIssue(StatusMessage);

            Debug.LogError("EOSAT unified orbit: " + StatusMessage);
            return;
        }

        StartMET = frames[0].met_s;
        EndMET = frames[frames.Count - 1].met_s;
        CurrentMET = StartMET;
        HasFrame = true;

        presentation = GetComponent<EOSATOrbitPresentation>();
        if (presentation == null)
            presentation = gameObject.AddComponent<EOSATOrbitPresentation>();

        presentation.Initialize(this);

        StatusMessage = "Official sample replay: " + frames.Count + " frames";
        if (currentDateSkyOnStart) ActivateCurrentSky();
        ApplyTime();

        Debug.Log(
            "EOSAT unified orbit: " + StatusMessage +
            ", MET " + StartMET + " to " + EndMET +
            ". Noor's camera/side-panel scripts remain installed.");
    }

    private void LoadFrames()
    {
        frames.Clear();
        int rejected = 0;

        using (StringReader reader = new StringReader(officialSample.text))
        {
            string line;

            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (line.IndexOf("\"type\"", StringComparison.Ordinal) < 0)
                {
                    rejected++;
                    continue;
                }

                try
                {
                    State row = JsonUtility.FromJson<State>(line);

                    if (row != null && row.type == "hello")
                        continue;

                    if (Valid(row))
                        frames.Add(row);
                    else if (row == null || row.type == "state")
                        rejected++;
                }
                catch (Exception)
                {
                    rejected++;
                }
            }
        }

        frames.Sort((a, b) => a.met_s.CompareTo(b.met_s));

        int duplicates = 0;
        for (int i = frames.Count - 1; i > 0; i--)
        {
            if (frames[i].met_s <= frames[i - 1].met_s)
            {
                frames.RemoveAt(i);
                duplicates++;
            }
        }

        if (warningSystem != null && rejected + duplicates > 0)
        {
            warningSystem.ReportRecordingIssue(
                "Rejected " + rejected + " invalid / " +
                duplicates + " duplicate telemetry frames.");
        }
    }

    private static bool Valid(State s)
    {
        if (s == null || s.type != "state" || s.orbit == null ||
            s.attitude == null || s.earth == null || s.sun == null ||
            s.deploy == null)
        {
            return false;
        }

        if (!HasFinite(s.orbit.pos_eci_km, 3) ||
            !HasFinite(s.orbit.vel_eci_km_s, 3) ||
            !HasFinite(s.attitude.q_body_to_eci, 4) ||
            !HasFinite(s.sun.dir_eci, 3) ||
            !Finite(s.earth.radius_km) ||
            s.earth.radius_km < 6000f ||
            s.earth.radius_km > 7000f ||
            !Finite(s.met_s) ||
            !Finite(s.earth.gmst_deg) ||
            !Finite(s.orbit.alt_km) ||
            !Finite(s.orbit.lat_deg) ||
            !Finite(s.orbit.lon_deg))
        {
            return false;
        }

        float radialKm = Eci(s.orbit.pos_eci_km).magnitude;
        float speedKmS = Eci(s.orbit.vel_eci_km_s).magnitude;

        // Reject extreme corrupt states rather than teleporting the VR user.
        if (radialKm < s.earth.radius_km ||
            radialKm > s.earth.radius_km + 2500f ||
            speedKmS > 15f ||
            s.orbit.alt_km < 0f ||
            s.orbit.alt_km > 2500f ||
            Mathf.Abs(s.orbit.lat_deg) > 90.01f ||
            Mathf.Abs(s.orbit.lon_deg) > 360.01f)
        {
            return false;
        }

        float[] q = s.attitude.q_body_to_eci;
        float qNorm = q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3];

        return qNorm > .5f &&
               qNorm < 1.5f &&
               Eci(s.sun.dir_eci).sqrMagnitude > .0001f &&
               (s.deploy.wing_py == null || Finite(s.deploy.wing_py.fraction)) &&
               (s.deploy.wing_my == null || Finite(s.deploy.wing_my.fraction));
    }

    private static bool Finite(float x)
    {
        return !float.IsNaN(x) && !float.IsInfinity(x);
    }

    private static bool HasFinite(float[] a, int count)
    {
        if (a == null || a.Length < count)
            return false;

        for (int i = 0; i < count; i++)
        {
            if (!Finite(a[i]))
                return false;
        }

        return true;
    }

    private static bool Has3(float[] a)
    {
        return a != null && a.Length >= 3;
    }

    private static Vector3 Eci(float[] v)
    {
        return Has3(v) ? new Vector3(v[0], v[2], v[1]) : Vector3.zero;
    }

    private static Quaternion AttitudeUnity(float[] q)
    {
        if (q == null || q.Length < 4)
            return Quaternion.identity;

        return new Quaternion(-q[0], -q[2], -q[1], q[3]).normalized;
    }

    private static Transform FindNamed(string objectName)
    {
        GameObject obj = GameObject.Find(objectName);
        return obj != null ? obj.transform : null;
    }

    private void Update()
    {
        if (!HasFrame)
            return;

        if (!IsPaused && timelineHolds.Count == 0)
        {
            CurrentMET += Time.unscaledDeltaTime * PlaybackSpeed;

            if (CurrentMET >= EndMET)
            {
                CurrentMET = loopPlayback ? StartMET : EndMET;

                if (!loopPlayback)
                    IsPaused = true;
            }
        }

        ApplyTime();
    }

    private void ApplyTime()
    {
        int lo = 0;
        int hi = frames.Count - 1;

        while (lo < hi)
        {
            int mid = lo + (hi - lo + 1) / 2;

            if (frames[mid].met_s <= CurrentMET)
                lo = mid;
            else
                hi = mid - 1;
        }

        State a = frames[lo];
        State b = frames[Mathf.Min(lo + 1, frames.Count - 1)];

        float seconds = Mathf.Max(.0001f, b.met_s - a.met_s);
        float t = Mathf.Clamp01((float)((CurrentMET - a.met_s) / seconds));

        // Previous version forced t=0 above 10x, making the satellite visibly jump
        // every 5 simulation seconds. Keep interpolating at 20x and 40x as requested.
        // If diagnostic comparisons require discrete original samples, this option
        // may be disabled in the Inspector without changing telemetry timestamps.
        if (!smoothBetweenSampleFrames)
            t = 0f;

        State d = t < .5f ? a : b;
        float radiusKm = Mathf.Max(1f, Mathf.Lerp(a.earth.radius_km, b.earth.radius_km, t));
        float scale = visualEarthRadius / radiusKm;

        Vector3 p0 = Eci(a.orbit.pos_eci_km) * scale;
        Vector3 p1 = Eci(b.orbit.pos_eci_km) * scale;
        Vector3 velocity0 = Eci(a.orbit.vel_eci_km_s) * scale;
        Vector3 velocity1 = Eci(b.orbit.vel_eci_km_s) * scale;

        Vector3 p = lo == frames.Count - 1 || !smoothBetweenSampleFrames
            ? p0
            : Hermite(p0, velocity0, p1, velocity1, seconds, t);

        float reportedAltitude = Mathf.Lerp(a.orbit.alt_km, b.orbit.alt_km, t);
        float reportedSpeed =
            Vector3.Lerp(Eci(a.orbit.vel_eci_km_s), Eci(b.orbit.vel_eci_km_s), t).magnitude;
        float gap = b.met_s - a.met_s;

        bool jump = gap > 0f && gap <= 20f &&
            (Eci(b.orbit.pos_eci_km) - Eci(a.orbit.pos_eci_km) -
             .5f * gap * (Eci(a.orbit.vel_eci_km_s) + Eci(b.orbit.vel_eci_km_s))).magnitude > 50f;

        if (gap > 20f || jump)
            p = Vector3.Lerp(p0, p1, t);

        // Remap the recorded inertial coordinates into the present-day inertial display basis.
        // ECI (X,Y,Z) maps to Unity (X,Z,Y), so positive ECI longitude is NEGATIVE Unity yaw.
        // Using the same remap for position and attitude preserves the recorded Earth-fixed geometry.
        float recordedGmst = Mathf.LerpAngle(a.earth.gmst_deg, b.earth.gmst_deg, t);
        Quaternion skyAlignment = IsAstronomyMode ? SkyAlignment(recordedGmst, CurrentMET) : Quaternion.identity;
        p = skyAlignment * p;
        // Keep the nominal display path independent of the simulated altitude fault.
        Vector3 nominalPhysical = p;
        if (warningSystem != null && warningSystem.isActiveAndEnabled)
        {
            p = warningSystem.ApplyTest(p, visualEarthRadius, radiusKm, ref reportedAltitude);
            warningSystem.Observe(
                p, visualEarthRadius, radiusKm, reportedAltitude, reportedSpeed, gap, jump);
        }

        Quaternion q = Quaternion.Slerp(
            AttitudeUnity(a.attitude.q_body_to_eci),
            AttitudeUnity(b.attitude.q_body_to_eci),
            t) * Quaternion.Euler(modelAlignmentEuler);

        q = skyAlignment * q;

        // The radial transform is purely presentational: preserve the ECI direction,
        // quaternion, time, telemetry velocity and actual altitude.
        PhysicalRadialPosition = p;

        WingPyFraction = Fraction(a.deploy.wing_py, b.deploy.wing_py, t);
        WingMyFraction = Fraction(a.deploy.wing_my, b.deploy.wing_my, t);

        if (satellite != null)
            satellite.rotation = q;

        // Let SolarPanelController own the hinges when it exists.
        // Only use recorded wing fractions when no SolarPanelController is present.
        if (animateSolarWings && wingController == null)
            SetWingHinges(WingPyFraction, WingMyFraction);

        if (presentation != null)
            presentation.RefreshClearance();

        if (satellite != null)
        {
            Vector3 earthOrigin = earth != null ? earth.position : Vector3.zero;
            Vector3 visual = p;
            if (presentation != null)
            {
                // Map the nominal sample through the clearance floor FIRST. Otherwise
                // both the nominal and faulty altitude can clamp to the same radius.
                visual = presentation.ToVisualRadial(nominalPhysical) +
                    (p - nominalPhysical) * EOSATOrbitPresentation.AltitudeExaggeration;
            }
            satellite.SetPositionAndRotation(earthOrigin + visual, q);
        }

        if (earth != null && (rotateEarthFromGmst || IsAstronomyMode) && originalEarthRotationStored)
        {
            // The new sky uses the mathematically consistent handedness of Eci().
            // Keep the legacy recorded-environment rotation when the user switches back.
            float yaw = IsAstronomyMode ? -EOSATAstronomy.Gmst(AstronomyUtc) : recordedGmst;
            earth.rotation = Quaternion.AngleAxis(yaw + earthLongitudeCorrection,
                Vector3.up) * originalEarthRotation;
        }

        // Smooth the Sun direction so its 3D model and light do not pop between samples.
        Vector3 sun0 = Eci(a.sun.dir_eci);
        Vector3 sun1 = Eci(b.sun.dir_eci);

        RecordedSunDirection =
            sun0.sqrMagnitude > .00001f && sun1.sqrMagnitude > .00001f
                ? Vector3.Slerp(sun0.normalized, sun1.normalized, t).normalized
                : (sun0.sqrMagnitude > .00001f ? sun0.normalized : sun1.normalized);

        if (IsAstronomyMode)
        {
            UpdateEphemeris();
            SunDirection = EOSATAstronomy.ToUnity(PhysicalSunEciKm).normalized;
        }
        else SunDirection = RecordedSunDirection;

        // Directional light first: in this scene the Sun display is a descendant of the light.
        if (sunDirectionalLight != null && SunDirection.sqrMagnitude > .5f)
            sunDirectionalLight.transform.rotation = Quaternion.LookRotation(-SunDirection, Vector3.up);

        if (IsAstronomyMode) ApplySkyVisuals();
        else if (sunVisual != null && satellite != null && SunDirection.sqrMagnitude > .5f)
            sunVisual.position = satellite.position + SunDirection * sunVisualDistance;

        float towardSun = Vector3.Dot(p, SunDirection);
        SkyInEclipse = towardSun < 0f && (p - towardSun * SunDirection).sqrMagnitude < visualEarthRadius * visualEarthRadius;

        // Do not dim the global Sun merely because THIS spacecraft is in eclipse.

        AltitudeKm = reportedAltitude;
        VelocityKmS = reportedSpeed;
        Latitude = Mathf.Lerp(a.orbit.lat_deg, b.orbit.lat_deg, t);
        Longitude = Mathf.LerpAngle(a.orbit.lon_deg, b.orbit.lon_deg, t);
        InEclipse = d.sun.in_eclipse;
        CurrentSampleSequence = d.seq;
        PointingMode = d.attitude != null ? (d.attitude.pointing ?? "UNKNOWN") : "UNKNOWN";
        BodyRateDegS = d.attitude != null && HasFinite(d.attitude.rate_body_deg_s, 3)
            ? Eci(d.attitude.rate_body_deg_s).magnitude : float.NaN;
        SunFraction = Mathf.Clamp01(d.sun.sun_fraction);
        GroundContact = d.mission != null && d.mission.in_contact;
        GroundStation = d.mission != null ? (d.mission.ground_station ?? "") : "";
        MissionPhase = d.mission != null ? (d.mission.phase ?? "") : "";
        SpacecraftMode = d.mission != null ? (d.mission.sc_mode ?? "") : "";
        AocsMode = d.attitude != null ? (d.attitude.aocs_mode ?? "") : "";
        SimTimestamp = d.sim_time ?? "";
        AntennaState = d.deploy.antenna != null
            ? (d.deploy.antenna.state ?? "UNKNOWN")
            : "UNKNOWN";
        WingPyState = d.deploy.wing_py != null
            ? (d.deploy.wing_py.state ?? "UNKNOWN")
            : "UNKNOWN";
        WingMyState = d.deploy.wing_my != null
            ? (d.deploy.wing_my.state ?? "UNKNOWN")
            : "UNKNOWN";

        HasPowerData = d.power != null;
        HasBatteryPercent = HasPowerData && d.power.battery != null;

        if (HasPowerData)
            GeneratedWatts = d.power.generated_w;

        if (HasBatteryPercent)
            BatteryPercent = d.power.battery.soc_pct;

        bool testingNow = warningSystem != null && warningSystem.IsTestActive;

        if (updateNoorTelemetryDisplay &&
            (previousIndex != lo || testingNow || previousWarningTest))
        {
            UpdateNoorDisplay();
        }

        previousWarningTest = testingNow;
        previousIndex = lo;
    }

    // Used by TelemetryOrbitPath: draw the same official samples and radial mapping
    // as replay, including a changed clearance floor after a wing deploys.
    public bool TryGetVisualOrbitPositions(List<Vector3> positions)
    {
        if (positions == null || !HasFrame || frames.Count < 2)
            return false;

        positions.Clear();
        Vector3 origin = earth != null ? earth.position : Vector3.zero;

        foreach (State frame in frames)
        {
            Vector3 p = Eci(frame.orbit.pos_eci_km) *
                (visualEarthRadius / Mathf.Max(1f, frame.earth.radius_km));

            if (IsAstronomyMode) p = SkyAlignment(frame.earth.gmst_deg, frame.met_s) * p;
            positions.Add(
                origin + (presentation != null ? presentation.ToVisualRadial(p) : p));
        }

        return true;
    }

    // Ground track is derived from the same immutable source frames as replay.
    // No previously visited positions survive a rewind, seek, or loop.
    public bool TryGetGroundTrack(List<Vector2> coordinates)
    {
        if (coordinates == null || !HasFrame || frames.Count == 0) return false;
        coordinates.Clear();
        foreach (State frame in frames)
        {
            if (frame.met_s > CurrentMET) break;
            coordinates.Add(new Vector2(frame.orbit.lon_deg, frame.orbit.lat_deg));
        }
        coordinates.Add(new Vector2(Longitude, Latitude));
        return true;
    }

    private static float Fraction(Wing a, Wing b, float t)
    {
        return Mathf.Lerp(
            a != null ? a.fraction : 0f,
            b != null ? b.fraction : 0f,
            t);
    }

    private static Vector3 Hermite(
        Vector3 p0,
        Vector3 v0,
        Vector3 p1,
        Vector3 v1,
        float seconds,
        float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;

        return (2f * t3 - 3f * t2 + 1f) * p0 +
               (t3 - 2f * t2 + t) * seconds * v0 +
               (-2f * t3 + 3f * t2) * p1 +
               (t3 - t2) * seconds * v1;
    }

    private void BindNoorComponents()
    {
        foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (mb == null)
                continue;

            string componentName = mb.GetType().Name;

            if (componentName == "TelemetryDisplay")
                telemetryDisplay = mb;

            if (componentName == "SolarPanelController")
                wingController = mb;
        }

        if (wingController == null)
            return;

        leftHinge = Member<Transform>(wingController, "leftHinge");
        rightHinge = Member<Transform>(wingController, "rightHinge");
        leftStowed = MemberFloat(wingController, "leftStowedAngle");
        rightStowed = MemberFloat(wingController, "rightStowedAngle");
        leftDeployed = MemberFloat(wingController, "leftDeployedAngle");
        rightDeployed = MemberFloat(wingController, "rightDeployedAngle");

        object axis = MemberValue(wingController, "rotationAxis");

        if (axis != null)
            wingAxis = axis.ToString();
    }

    private static object MemberValue(MonoBehaviour component, string key)
    {
        if (component == null)
            return null;

        const BindingFlags flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        Type type = component.GetType();
        FieldInfo field = type.GetField(key, flags);

        if (field != null)
            return field.GetValue(component);

        PropertyInfo property = type.GetProperty(key, flags);
        return property != null ? property.GetValue(component, null) : null;
    }

    private static T Member<T>(MonoBehaviour component, string key) where T : class
    {
        return MemberValue(component, key) as T;
    }

    private static float MemberFloat(MonoBehaviour component, string key)
    {
        object raw = MemberValue(component, key);

        try
        {
            return raw != null ? Convert.ToSingle(raw) : 0f;
        }
        catch
        {
            return 0f;
        }
    }

    private void UpdateNoorDisplay()
    {
        if (telemetryDisplay == null)
            return;

        MethodInfo method = telemetryDisplay.GetType().GetMethod(
            "SetTelemetry",
            BindingFlags.Public | BindingFlags.Instance,
            null,
            new Type[] { typeof(float), typeof(float), typeof(bool) },
            null);

        if (method == null)
            return;

        try
        {
            method.Invoke(
                telemetryDisplay,
                new object[] { AltitudeKm, VelocityKmS, InEclipse });
        }
        catch (Exception)
        {
            // Some Noor versions use a different telemetry display API.
        }
    }

    private void SetWingHinges(float plusY, float minusY)
    {
        if (leftHinge == null || rightHinge == null)
            return;

        ApplyWing(leftHinge, Mathf.LerpAngle(leftStowed, leftDeployed, plusY));
        ApplyWing(rightHinge, Mathf.LerpAngle(rightStowed, rightDeployed, minusY));
    }

    private void ApplyWing(Transform hinge, float angle)
    {
        Vector3 e = hinge.localEulerAngles;

        if (wingAxis == "X")
            e.x = angle;
        else if (wingAxis == "Z")
            e.z = angle;
        else
            e.y = angle;

        hinge.localEulerAngles = e;
    }

    public void TogglePause()
    {
        SetPaused(!IsPaused);
    }

    public void SetPaused(bool paused)
    {
        if (!CanControlPlayback)
            return;

        // PLAY at the end of the recording begins a fresh replay.
        if (!paused && CurrentMET >= EndMET)
        {
            CurrentMET = StartMET;
            ApplyTime();
        }

        IsPaused = paused;
    }

    public void SetPlaybackSpeed(float speed)
    {
        if (CanControlPlayback)
            PlaybackSpeed = Mathf.Clamp(speed, .1f, 100f);
    }

    public void SeekNormalized(float fraction)
    {
        if (!CanControlPlayback)
            return;

        CurrentMET = StartMET + Mathf.Clamp01(fraction) * (EndMET - StartMET);
        ApplyTime();
    }

    public void RestartPlayback()
    {
        if (!CanControlPlayback)
            return;

        CurrentMET = StartMET;
        IsPaused = false;
        ApplyTime();
    }

    // This is an environment mode, NOT an alternative source of satellite data.
    public bool IsAstronomyMode { get; private set; }
    public Vector3 PhysicalSunEciKm { get; private set; }
    public Vector3 PhysicalEarthHeliocentricEciKm => -PhysicalSunEciKm;
    public Vector3 PhysicalMoonEciKm { get; private set; }
    public DateTime AstronomyUtc => astronomyEpoch.AddSeconds(CurrentMET - StartMET);
    private DateTime astronomyEpoch = new DateTime(2000,1,1,12,0,0,DateTimeKind.Utc);
    private int astronomyRevision;
    private Transform astronomyMoon;
    private Vector3 originalMoonPosition;
    private float moonDisplayDistance;
    private bool moonPositionStored;
    private Vector3 originalSunScale;
    private bool sunScaleStored;
    private DateTime cachedSkyUtc = DateTime.MinValue;

    private Quaternion SkyAlignment(float recordedGmst, double met)
    {
        float target = EOSATAstronomy.Gmst(astronomyEpoch.AddSeconds(met - StartMET));
        return Quaternion.AngleAxis(-Mathf.DeltaAngle(recordedGmst, target), Vector3.up);
    }

    public void ToggleAstronomyMode()
    {
        if (!HasFrame) return;
        if (IsAstronomyMode) RestoreRecordedSky(); else StartAstronomyNow();
    }

    public void StartAstronomyNow()
    {
        if (!HasFrame || (warningSystem != null && warningSystem.IsTestActive)) return;
        if (ActivateCurrentSky()) ApplyTime();
    }

    // Synchronize the currently selected recorded frame to now, without resetting the
    // mission clock, speed, pause state, telemetry sample, or mission recording.
    private bool ActivateCurrentSky()
    {
        DateTime now = DateTime.UtcNow;
        if (now.Year < 2000 || now.Year > 2050)
        {
            Debug.LogWarning("EOSAT sky: computer UTC is outside supported demo range 2000-2050.");
            return false;
        }
        astronomyEpoch = now.AddSeconds(-(CurrentMET - StartMET));
        cachedSkyUtc = DateTime.MinValue;
        if (!sunScaleStored && sunVisual != null)
        {
            originalSunScale = sunVisual.localScale;
            sunScaleStored = true;
        }
        if (!moonPositionStored)
        {
            // The supplied scene has an unparented Moon and a nested mesh also named Moon.
            foreach (Transform candidate in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (candidate.name == "Moon" && candidate.parent == null)
                { astronomyMoon = candidate; break; }
            }
            if (astronomyMoon != null)
            {
                originalMoonPosition = astronomyMoon.position;
                moonPositionStored = true;
                Vector3 origin = earth != null ? earth.position : Vector3.zero;
                moonDisplayDistance = Mathf.Max(20f, (originalMoonPosition - origin).magnitude);
            }
            else Debug.LogWarning("EOSAT sky: root Moon not found; lunar position is calculated but no visual is moved.");
        }
        IsAstronomyMode = true;
        astronomyRevision++;
        return true;
    }

    private void RestoreRecordedSky()
    {
        if (warningSystem != null && warningSystem.IsTestActive) return;
        IsAstronomyMode = false;
        astronomyRevision++;
        if (moonPositionStored && astronomyMoon != null) astronomyMoon.position = originalMoonPosition;
        moonPositionStored = false;
        if (sunScaleStored && sunVisual != null) sunVisual.localScale = originalSunScale;
        sunScaleStored = false;
        ApplyTime();
    }

    private void UpdateEphemeris()
    {
        // Avoid trigonometric ephemeris work every render frame while paused; a tenth of
        // a simulated second is far finer than these approximate ephemerides require.
        DateTime utc = AstronomyUtc;
        if (Math.Abs((utc - cachedSkyUtc).TotalSeconds) < .1) return;
        cachedSkyUtc = utc;
        PhysicalSunEciKm = EOSATAstronomy.SunKm(utc);
        PhysicalMoonEciKm = EOSATAstronomy.MoonKm(utc);
    }

    private void ApplySkyVisuals()
    {
        Vector3 origin = earth != null ? earth.position : Vector3.zero;
        if (sunVisual != null && sunScaleStored)
        {
            // Earth-centered distant proxy, preserving the previous apparent Sun size.
            float displayDistance = 250f * PhysicalSunEciKm.magnitude / (float)EOSATAstronomy.AUkm;
            sunVisual.position = origin + SunDirection * displayDistance;
            sunVisual.localScale = originalSunScale * (250f / Mathf.Max(12f, sunVisualDistance));
        }
        if (astronomyMoon != null && moonPositionStored)
            astronomyMoon.position = origin + EOSATAstronomy.ToUnity(PhysicalMoonEciKm) / 384400f * moonDisplayDistance;
    }
}
