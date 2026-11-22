using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Read-only companion to EOSATDashboardBuilder, EOSATInterfaceExtension and TelemetryReceiver.
// Never edits satellite position, attitude, camera selection, replay rate or the CSV source.
public class EOSATMissionSafetyOverlay : MonoBehaviour
{
    [Header("Existing EOSAT components (auto-detected)")]
    public TelemetryReceiver telemetry;
    public EOSATOfficialVRBridge officialVR;
    public EOSATDashboardBuilder dashboard;
    public EOSATInterfaceExtension interfaceExtension;
    public TMP_FontAsset uiFont;

    [Header("Read-only CSV preflight")]
    public string csvFileName = "sample_vr_frames.csv";
    public float maxCsvGapSeconds = 20f;
    public float minimumOrbitalAltitudeKm = 150f;
    public float maximumOrbitalAltitudeKm = 2000f;
    public float minimumOrbitalSpeedKmS = 4f;
    public float maximumOrbitalSpeedKmS = 12f;
    public float orbitRadiusToleranceKm = 500f;

    [Header("Live telemetry monitoring")]
    [Range(.5f, 2f)] public float stalePacketSeconds = 1.5f;
    public float startupGraceSeconds = 2f;
    [Range(.05f, .5f)] public float checkEverySeconds = .15f;
    public bool showWarnings = true;

    [Header("Audio and VR")]
    public bool warningSoundsEnabled = true;
    public bool xrHapticsEnabled = true;
    [Range(0f, 1f)] public float warningVolume = .75f;
    [Range(0f, 1f)] public float hapticIntensity = .5f;

    [Header("Only for development / testing")]
    public bool showTestControlsInEditor = true;

    private enum Level { Minor, Major, Critical }
    private sealed class Issue
    {
        public string code;
        public string message;
        public Level level;
        public bool active;
        public bool acknowledged;
        public bool visible = true;
        public CanvasGroup fade;
        public TMP_Text heading;
        public TMP_Text detail;
        public Image stripe;
        public Button ackButton;
        public RectTransform rect;
    }
    private struct Location
    {
        public double met, lat, lon;
        public Location(double t, double a, double o) { met = t; lat = a; lon = o; }
    }
    private sealed class Fault
    {
        public string code, message;
        public Level level;
        public Fault(string c, Level l, string m) { code = c; level = l; message = m; }
    }
    private readonly Dictionary<string, Issue> activeAlerts = new Dictionary<string, Issue>();
    private readonly Dictionary<string, Fault> csvFaults = new Dictionary<string, Fault>();
    private readonly Dictionary<string, Fault> currentFaults = new Dictionary<string, Fault>();
    private readonly List<Location> track = new List<Location>();
    private readonly List<InputDevice> xrControllers = new List<InputDevice>();

    private RectTransform overlay;
    private Transform mapParent;
    private RawImage mapBase, mapLine;
    private RectTransform mapMarker;
    private GameObject testMenu;
    private Texture2D trackTexture;
    private AudioSource warningSource;
    private AudioClip softAlert, criticalAlert;
    private FieldInfo lastPacketField;
    private float nextCheck, nextDiskCheck, beganAt;
    private float lastProgressRealtime, lastWarningSound = -100f;
    private double lastProgressMET = double.NaN;
    private DateTime lastCsvTimeUtc = DateTime.MinValue;
    private bool csvIsPresent, csvScanned, ready;
    private bool simulateMissing, simulateBadOrbit, simulateCritical;
    private const int MapWidth = 512, MapHeight = 256;

    private static Color C(string hex, float alpha = 1f)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out Color col);
        col.a = alpha;
        return col;
    }
    private static readonly Color Navy = C("071928", .97f);
    private static readonly Color Cyan = C("00CDE9");
    private static readonly Color White = C("EDF5FC");
    private static readonly Color Muted = C("A2B4C5");

    private IEnumerator Start()
    {
        beganAt = Time.realtimeSinceStartup;
        if (telemetry == null) telemetry = GetComponent<TelemetryReceiver>();
        if (officialVR == null) officialVR = GetComponent<EOSATOfficialVRBridge>();
        if (dashboard == null) dashboard = GetComponent<EOSATDashboardBuilder>();
        if (interfaceExtension == null) interfaceExtension = GetComponent<EOSATInterfaceExtension>();
        if (uiFont == null && dashboard != null) uiFont = dashboard.fontAsset;
        if (uiFont == null) uiFont = TMP_Settings.defaultFontAsset;
        lastPacketField = typeof(TelemetryReceiver).GetField("lastReceiveRealtime", BindingFlags.NonPublic | BindingFlags.Instance);
        yield return null;
        yield return null; // Existing dashboard and extension create their UI in Start.
        BuildWarningUI();
        SetupSound();
        ScanCsv(true);
        SetupFlightMap();
        ready = true;
        lastProgressRealtime = Time.realtimeSinceStartup;
    }

    private void Update()
    {
        if (!ready) return;
        float now = Time.realtimeSinceStartup;
        if (now >= nextDiskCheck)
        {
            nextDiskCheck = now + 1f;
            ScanCsv(false);
        }
        if (now >= nextCheck)
        {
            nextCheck = now + Mathf.Max(.05f, checkEverySeconds);
            Evaluate(now);
        }
        AnimateWarnings();
        UpdateMapMarker();
    }

    private void Evaluate(float now)
    {
        currentFaults.Clear();
        foreach (Fault csv in csvFaults.Values) currentFaults[csv.code] = csv;
        bool started = now - beganAt >= startupGraceSeconds;
        if (officialVR != null && officialVR.IsOfficial)
        {
            currentFaults.Clear();
            if (started && !officialVR.HasFrame)
                AddFault("VR_NO_FRAME", Level.Critical, "No valid smo-vr/1 states received. Check selected source, server and schema.");
            if (officialVR.IsLive && officialVR.HasFrame && officialVR.LinkAgeSeconds > stalePacketSeconds)
                AddFault("VR_STALE", Level.Critical, "VR source state is more than " + stalePacketSeconds.ToString("F1") + " seconds old.");
            if (officialVR.HasCriticalAlert)
                AddFault("VR_INVALID", Level.Critical, officialVR.AlertMessage);
            if (officialVR.HasFrame)
            {
                if (!Finite(officialVR.AltitudeKm) || officialVR.AltitudeKm < minimumOrbitalAltitudeKm || officialVR.AltitudeKm > maximumOrbitalAltitudeKm)
                    AddFault("VR_ALTITUDE", Level.Critical, "Abnormal altitude: " + officialVR.AltitudeKm.ToString("F1") + " km");
                if (!Finite(officialVR.VelocityKmS) || officialVR.VelocityKmS < minimumOrbitalSpeedKmS || officialVR.VelocityKmS > maximumOrbitalSpeedKmS)
                    AddFault("VR_VELOCITY", Level.Critical, "Abnormal speed: " + officialVR.VelocityKmS.ToString("F2") + " km/s");
                if (officialVR.AntennaState == "JAMMED")
                    AddFault("VR_ANTENNA_JAM", Level.Critical, "Antenna reported JAMMED by client state.");
                else if (officialVR.AntennaSensorState != "UNKNOWN" &&
                    !string.IsNullOrEmpty(officialVR.AntennaSensorState) &&
                    officialVR.AntennaSensorState != officialVR.AntennaState)
                    AddFault("VR_ANTENNA_SENSOR", Level.Major, "Antenna sensor differs from state: " + officialVR.AntennaSensorState);
                if (officialVR.WingPyState == "DEPLOYED" && officialVR.WingPyFraction < .95f)
                    AddFault("VR_WING_PY", Level.Major, "+Y wing deployment fraction disagrees with DEPLOYED state.");
                if (officialVR.WingMyState == "DEPLOYED" && officialVR.WingMyFraction < .95f)
                    AddFault("VR_WING_MY", Level.Major, "-Y wing deployment fraction disagrees with DEPLOYED state.");
            }
            if (simulateMissing) AddFault("VR_STALE", Level.Critical, "TEST: missing client states");
            if (simulateBadOrbit) AddFault("VR_ALTITUDE", Level.Critical, "TEST: abnormal orbit");
            if (simulateCritical) AddFault("TEST_CRITICAL", Level.Critical, "TEST: critical error");
            SynchronizeWarnings();
            return;
        }

        bool has = telemetry != null && telemetry.HasTelemetry;
        bool connected = telemetry != null && telemetry.IsConnected;

        if (simulateMissing) AddFault("LINK_STALE", Level.Critical, "TEST: no new telemetry packets (simulated outage)");
        else if (started && (!connected || !has))
            AddFault("LINK_STALE", Level.Critical, !connected ?
                "Python telemetry connection missing. Check CMD and port 8100." :
                "No valid CSV telemetry received. Check the Python data stream.");
        else if (has && connected && telemetry != null)
        {
            if (lastPacketField != null)
            {
                try
                {
                    float receivedAt = (float)lastPacketField.GetValue(telemetry);
                    if (!telemetry.IsPaused && !telemetry.IsAtLiveEdge && now - receivedAt > stalePacketSeconds)
                        AddFault("LINK_STALE", Level.Critical, "Telemetry packets stopped arriving. Check Python streaming.");
                }
                catch (Exception) { /* Preserve compatibility with older receiver versions. */ }
            }
            if (!telemetry.IsPaused && !telemetry.IsAtLiveEdge)
            {
                if (double.IsNaN(lastProgressMET) || Math.Abs(telemetry.CurrentMET - lastProgressMET) > .02)
                {
                    lastProgressMET = telemetry.CurrentMET;
                    lastProgressRealtime = now;
                }
                else if (now - lastProgressRealtime > stalePacketSeconds)
                    AddFault("MET_FROZEN", Level.Major, "Mission clock stopped progressing while playback is active.");
            }
            else { lastProgressMET = telemetry.CurrentMET; lastProgressRealtime = now; }

            if (telemetry.telemetryDisplay != null)
            {
                float alt = ReadTelemetryFloat("altitude");
                float vel = ReadTelemetryFloat("velocity");
                if (!Finite(alt) || alt < minimumOrbitalAltitudeKm || alt > maximumOrbitalAltitudeKm)
                    AddFault("ALTITUDE_BAD", Level.Critical, "Abnormal orbital altitude: " + alt.ToString("F1", CultureInfo.InvariantCulture) + " km");
                if (!Finite(vel) || vel < minimumOrbitalSpeedKmS || vel > maximumOrbitalSpeedKmS)
                    AddFault("VELOCITY_BAD", Level.Critical, "Abnormal orbital velocity: " + vel.ToString("F2", CultureInfo.InvariantCulture) + " km/s");
            }
        }
        if (simulateBadOrbit) AddFault("ALTITUDE_BAD", Level.Critical, "TEST: abnormal orbital altitude (simulated fault)");
        if (simulateCritical) AddFault("TEST_CRITICAL", Level.Critical, "TEST: critical telemetry error; acknowledge to clear when resolved");
        if (!csvIsPresent && started && !connected)
            AddFault("CSV_SOURCE", Level.Major, "Local CSV is unavailable and Python is disconnected.");
        SynchronizeWarnings();
    }

    private float ReadTelemetryFloat(string name)
    {
        if (telemetry == null || telemetry.telemetryDisplay == null) return float.NaN;
        FieldInfo f = typeof(TelemetryDisplay).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) return float.NaN;
        object value = f.GetValue(telemetry.telemetryDisplay);
        return value is float ? (float)value : float.NaN;
    }
    private static bool Finite(double d) { return !double.IsNaN(d) && !double.IsInfinity(d); }
    private void AddFault(string code, Level level, string message)
    {
        currentFaults[code] = new Fault(code, level, message);
    }
    private void SynchronizeWarnings()
    {
        foreach (Issue issue in activeAlerts.Values)
        {
            bool present = currentFaults.ContainsKey(issue.code);
            issue.active = present;
            if (present)
            {
                issue.message = currentFaults[issue.code].message;
                issue.level = currentFaults[issue.code].level;
                issue.visible = true;
            }
            else if (issue.level != Level.Critical || issue.acknowledged)
                issue.visible = false;
            else
                issue.visible = true; // Resolved critical remains until acknowledged.
        }
        foreach (Fault fault in currentFaults.Values)
        {
            if (activeAlerts.ContainsKey(fault.code)) continue;
            Issue created = new Issue { code = fault.code, message = fault.message, level = fault.level, active = true, visible = true };
            activeAlerts.Add(fault.code, created);
            SignalNewAlert(fault.level);
        }
        foreach (string k in activeAlerts.Keys.ToArray())
        {
            Issue issue = activeAlerts[k];
            if (issue.visible || issue.fade == null || issue.fade.alpha > .01f) continue;
            if (issue.rect != null) Destroy(issue.rect.gameObject);
            activeAlerts.Remove(k);
        }
        RefreshWarningRows();
    }

    private void RefreshWarningRows()
    {
        List<Issue> visible = activeAlerts.Values.Where(a => a.visible).OrderByDescending(a => a.level)
            .ThenBy(a => a.code).ToList();
        for (int i = 0; i < visible.Count; i++)
        {
            Issue a = visible[i];
            if (a.rect == null) CreateWarningRow(a);
            bool onscreen = showWarnings && i < 3;
            a.rect.gameObject.SetActive(onscreen);
            if (!onscreen) continue;
            a.rect.anchoredPosition = new Vector2(24f, 106f + i * 69f);
            string header = a.level == Level.Critical ? "CRITICAL" : a.level == Level.Major ? "WARNING" : "NOTICE";
            a.heading.text = header + (a.acknowledged ? "  |  ACKNOWLEDGED" : a.active ? "  |  ACTIVE" : "  |  RESOLVED");
            a.detail.text = a.message;
            Color col = a.level == Level.Critical ? C("FF5466") : a.level == Level.Major ? C("FFB951") : C("FFC933");
            a.stripe.color = col;
            a.heading.color = col;
            a.ackButton.gameObject.SetActive(a.level == Level.Critical && !a.acknowledged);
        }
    }

    private RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 location, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform r = go.GetComponent<RectTransform>();
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.anchoredPosition = location;
        r.sizeDelta = size;
        return r;
    }
    private TMP_Text Text(string name, Transform parent, string value, int size, Color color,
        Vector2 anchor, Vector2 position, Vector2 dimension, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        RectTransform r = Rect(name, parent, anchor, new Vector2(0f, .5f), position, dimension);
        TextMeshProUGUI tmp = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (uiFont != null) tmp.font = uiFont;
        tmp.text = value;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
        return tmp;
    }
    private Button ActionButton(string name, Transform parent, string label, Vector2 pos, Vector2 size, Action action)
    {
        RectTransform r = Rect(name, parent, new Vector2(0f, .5f), new Vector2(0f, .5f), pos, size);
        Image background = r.gameObject.AddComponent<Image>();
        background.color = C("10283C");
        Button btn = r.gameObject.AddComponent<Button>();
        btn.targetGraphic = background;
        btn.onClick.AddListener(() => action());
        TMP_Text tmp = Text("Label", r, label, 11, White, new Vector2(0f, .5f), new Vector2(5f, 0f), new Vector2(size.x - 10f, size.y), TextAlignmentOptions.Center);
        return btn;
    }
    private void BuildWarningUI()
    {
        RectTransform root = Rect("EOSAT Warnings Overlay", transform, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero; root.offsetMax = Vector2.zero;
        overlay = root;
        overlay.SetAsLastSibling();
        if (showTestControlsInEditor && Application.isEditor)
        {
            Button show = ActionButton("Warning test menu", overlay, "TEST ALERTS", new Vector2(24f, 88f), new Vector2(100f, 24f), ToggleTestMenu);
            RectTransform panel = Rect("Fault test controls", overlay, Vector2.zero, Vector2.zero, new Vector2(24f, 114f), new Vector2(350f, 53f));
            Image bg = panel.gameObject.AddComponent<Image>(); bg.color = Navy; bg.raycastTarget = false;
            ActionButton("Missing packet test", panel, "MISSING", new Vector2(7f, 26f), new Vector2(76f, 23f), () => { simulateMissing = !simulateMissing; Evaluate(Time.realtimeSinceStartup); });
            ActionButton("Abnormal orbit test", panel, "ORBIT", new Vector2(91f, 26f), new Vector2(70f, 23f), () => { simulateBadOrbit = !simulateBadOrbit; Evaluate(Time.realtimeSinceStartup); });
            ActionButton("Critical error test", panel, "CRITICAL", new Vector2(169f, 26f), new Vector2(80f, 23f), () => { simulateCritical = !simulateCritical; Evaluate(Time.realtimeSinceStartup); });
            ActionButton("Clear simulated tests", panel, "CLEAR", new Vector2(257f, 26f), new Vector2(84f, 23f), () => { simulateMissing = simulateBadOrbit = simulateCritical = false; Evaluate(Time.realtimeSinceStartup); });
            testMenu = panel.gameObject;
            testMenu.SetActive(false);
        }
    }
    private void ToggleTestMenu()
    {
        if (testMenu != null) testMenu.SetActive(!testMenu.activeSelf);
    }
    private void CreateWarningRow(Issue issue)
    {
        RectTransform row = Rect("Alert " + issue.code, overlay, Vector2.zero, Vector2.zero,
            new Vector2(24f, 106f), new Vector2(350f, 62f));
        issue.rect = row;
        CanvasGroup cg = row.gameObject.AddComponent<CanvasGroup>(); cg.alpha = 0f; issue.fade = cg;
        Image bg = row.gameObject.AddComponent<Image>(); bg.color = Navy; bg.raycastTarget = false;
        RectTransform stripe = Rect("Severity stripe", row, new Vector2(0f, .5f), new Vector2(0f, .5f),
            new Vector2(4f, 0f), new Vector2(4f, 53f));
        issue.stripe = stripe.gameObject.AddComponent<Image>(); issue.stripe.raycastTarget = false;
        issue.heading = Text("Severity", row, "WARNING", 12, White, new Vector2(0f, .5f), new Vector2(13f, 12f), new Vector2(224f, 20f));
        issue.detail = Text("Description", row, issue.message, 11, White, new Vector2(0f, .5f), new Vector2(13f, -12f), new Vector2(325f, 24f));
        Button ack = ActionButton("Acknowledge", row, "ACK", new Vector2(274f, 11f), new Vector2(61f, 22f), () =>
        {
            issue.acknowledged = true;
            if (!issue.active) issue.visible = false;
            RefreshWarningRows();
        });
        issue.ackButton = ack;
    }
    private void AnimateWarnings()
    {
        foreach (Issue alert in activeAlerts.Values)
        {
            if (alert.fade == null) continue;
            float goal = alert.visible && showWarnings ? 1f : 0f;
            alert.fade.alpha = Mathf.MoveTowards(alert.fade.alpha, goal, 4f * Time.unscaledDeltaTime);
            // When a warning clears, keep its GameObject active while it fades out.
            if (!alert.visible && alert.rect != null) alert.rect.gameObject.SetActive(alert.fade.alpha > .01f);
        }
    }

    private void SetupSound()
    {
        warningSource = gameObject.AddComponent<AudioSource>();
        warningSource.playOnAwake = false;
        warningSource.spatialBlend = 0f;
        warningSource.volume = 1f;
        softAlert = CreateBeep("EOSAT warning tone", 680f, .38f, 2);
        criticalAlert = CreateBeep("EOSAT critical tone", 440f, .54f, 3);
    }
    private AudioClip CreateBeep(string name, float frequency, float duration, int pulses)
    {
        int rate = 22050, count = Mathf.CeilToInt(rate * duration);
        float[] samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)rate;
            float step = t / duration * pulses;
            float within = step - Mathf.Floor(step);
            float gate = within < .68f ? 1f : 0f;
            float envelope = Mathf.Min(1f, Mathf.Min(within / .06f, (.68f - within) / .12f));
            samples[i] = gate * Mathf.Max(0f, envelope) *
                (Mathf.Sin(2f * Mathf.PI * frequency * t) * .42f +
                 Mathf.Sin(2f * Mathf.PI * frequency * 1.5f * t) * .10f);
        }
        AudioClip clip = AudioClip.Create(name, count, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }
    private void SignalNewAlert(Level severity)
    {
        if (Time.realtimeSinceStartup - lastWarningSound < .20f) return;
        lastWarningSound = Time.realtimeSinceStartup;
        bool audioAllowed = warningSoundsEnabled && (interfaceExtension == null || interfaceExtension.interfaceAudioEnabled);
        if (audioAllowed && warningSource != null)
        {
            float userGain = interfaceExtension == null ? 1f : interfaceExtension.interfaceVolume;
            warningSource.PlayOneShot(severity == Level.Critical ? criticalAlert : softAlert,
                warningVolume * userGain);
        }
        if (!xrHapticsEnabled) return;
        xrControllers.Clear();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand, xrControllers);
        foreach (InputDevice controller in xrControllers)
        {
            if (!controller.isValid || !controller.TryGetHapticCapabilities(out HapticCapabilities capabilities) ||
                !capabilities.supportsImpulse || capabilities.numChannels == 0) continue;
            controller.SendHapticImpulse(0, hapticIntensity, severity == Level.Critical ? .35f : .16f);
        }
    }

    // The existing streamer has already loaded the CSV. This is a read-only preflight
    // so bad cells/rows can be shown as warnings without damaging playback.
    private string CsvPath()
    {
        string filename = interfaceExtension != null && !string.IsNullOrWhiteSpace(interfaceExtension.csvFileName)
            ? interfaceExtension.csvFileName : csvFileName;
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Telemetry", filename));
    }
    private void ScanCsv(bool force)
    {
        string path = CsvPath();
        bool exists = File.Exists(path);
        csvIsPresent = exists;
        DateTime modified = exists ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (!force && csvScanned && modified == lastCsvTimeUtc) return;
        lastCsvTimeUtc = modified;
        csvScanned = true;
        csvFaults.Clear();
        track.Clear();
        if (!exists)
        {
            if (mapParent != null) UpdateMapLine();
            return; // Remote streaming may be valid; missing local file alone isn't a critical fault.
        }
        try
        {
            using (StreamReader reader = new StreamReader(path))
            {
                string header = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(header)) { CsvFault("CSV_EMPTY", Level.Critical, "CSV has no header or telemetry rows."); return; }
                string[] names = header.TrimStart('\ufeff').Split(',');
                Dictionary<string, int> cols = new Dictionary<string, int>();
                for (int i = 0; i < names.Length; i++) cols[names[i].Trim()] = i;
                string[] required = { "met_s", "orbit_alt_km", "earth_radius_km",
                    "orbit_vel_eci_km_s_x", "orbit_vel_eci_km_s_y", "orbit_vel_eci_km_s_z",
                    "orbit_pos_eci_km_x", "orbit_pos_eci_km_y", "orbit_pos_eci_km_z",
                    "attitude_q_body_to_eci_x", "attitude_q_body_to_eci_y", "attitude_q_body_to_eci_z", "attitude_q_body_to_eci_w",
                    "sun_dir_eci_x", "sun_dir_eci_y", "sun_dir_eci_z", "sun_in_eclipse" };
                foreach (string name in required)
                    if (!cols.ContainsKey(name)) CsvFault("CSV_HEADER", Level.Critical, "Missing essential CSV column: " + name);
                if (csvFaults.ContainsKey("CSV_HEADER")) return;
                bool haveMap = cols.ContainsKey("orbit_lat_deg") && cols.ContainsKey("orbit_lon_deg");
                double prevMet = double.NegativeInfinity;
                Vector3 prevKm = Vector3.zero;
                int number = 1, validCount = 0;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    number++;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] cells = line.Split(',');
                    if (cells.Length < names.Length - 1)
                    {
                        CsvFault("CSV_MISSING", Level.Critical, "CSV row " + number + " has missing cells.");
                        continue;
                    }
                    if (!Cell(cells, cols, "met_s", out double met) ||
                        !Cell(cells, cols, "orbit_alt_km", out double alt) ||
                        !Cell(cells, cols, "earth_radius_km", out double earthR) ||
                        !Cell(cells, cols, "orbit_pos_eci_km_x", out double px) ||
                        !Cell(cells, cols, "orbit_pos_eci_km_y", out double py) ||
                        !Cell(cells, cols, "orbit_pos_eci_km_z", out double pz) ||
                        !Cell(cells, cols, "orbit_vel_eci_km_s_x", out double vx) ||
                        !Cell(cells, cols, "orbit_vel_eci_km_s_y", out double vy) ||
                        !Cell(cells, cols, "orbit_vel_eci_km_s_z", out double vz) ||
                        !Cell(cells, cols, "attitude_q_body_to_eci_x", out double qx) ||
                        !Cell(cells, cols, "attitude_q_body_to_eci_y", out double qy) ||
                        !Cell(cells, cols, "attitude_q_body_to_eci_z", out double qz) ||
                        !Cell(cells, cols, "attitude_q_body_to_eci_w", out double qw))
                    {
                        CsvFault("CSV_MISSING", Level.Critical, "CSV row " + number + " contains invalid/missing numeric telemetry.");
                        continue;
                    }
                    if (met <= prevMet)
                        CsvFault("CSV_TIME", Level.Critical, "CSV row " + number + " has non-increasing mission time.");
                    if (validCount > 0 && met - prevMet > maxCsvGapSeconds)
                        CsvFault("CSV_GAP", Level.Major, "CSV gap of " + (met - prevMet).ToString("F1", CultureInfo.InvariantCulture) + "s at row " + number + ".");
                    double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                    if (alt < minimumOrbitalAltitudeKm || alt > maximumOrbitalAltitudeKm ||
                        speed < minimumOrbitalSpeedKmS || speed > maximumOrbitalSpeedKmS)
                        CsvFault("CSV_ORBIT", Level.Critical, "CSV row " + number + ": abnormal altitude/speed (" + alt.ToString("F1", CultureInfo.InvariantCulture) + " km, " + speed.ToString("F2", CultureInfo.InvariantCulture) + " km/s).");
                    double expectedRadius = earthR + alt;
                    double orbitRadius = Math.Sqrt(px * px + py * py + pz * pz);
                    if (earthR > 0 && Math.Abs(expectedRadius - orbitRadius) > orbitRadiusToleranceKm)
                        CsvFault("CSV_RADIUS", Level.Critical, "CSV row " + number + ": orbital position disagrees with altitude.");
                    double qNorm = Math.Sqrt(qx*qx + qy*qy + qz*qz + qw*qw);
                    if (Math.Abs(qNorm - 1d) > .15d)
                        CsvFault("CSV_ATTITUDE", Level.Major, "CSV row " + number + ": attitude quaternion is not normalized.");
                    Vector3 posKm = new Vector3((float)px, (float)py, (float)pz);
                    if (validCount > 0 && met > prevMet && (posKm - prevKm).magnitude > 30f * (float)(met - prevMet) + 100f)
                        CsvFault("CSV_JUMP", Level.Critical, "CSV row " + number + ": physically implausible position jump.");
                    if (haveMap && Cell(cells, cols, "orbit_lat_deg", out double lat) &&
                        Cell(cells, cols, "orbit_lon_deg", out double lon) &&
                        lat >= -90 && lat <= 90 && lon >= -180 && lon <= 180)
                        track.Add(new Location(met, lat, lon));
                    prevKm = posKm; prevMet = met; validCount++;
                }
                if (validCount == 0) CsvFault("CSV_EMPTY", Level.Critical, "CSV contains no valid telemetry frames.");
            }
        }
        catch (Exception ex)
        {
            CsvFault("CSV_READ", Level.Critical, "Unable to validate CSV: " + ex.GetType().Name);
        }
        if (mapParent != null) UpdateMapLine();
    }
    private void CsvFault(string code, Level level, string message)
    {
        if (!csvFaults.ContainsKey(code)) csvFaults[code] = new Fault(code, level, message);
    }
    private static bool Cell(string[] fields, Dictionary<string, int> col, string name, out double result)
    {
        result = 0;
        if (!col.TryGetValue(name, out int index) || index >= fields.Length) return false;
        return double.TryParse(fields[index], NumberStyles.Float, CultureInfo.InvariantCulture, out result) && Finite(result);
    }

    private void SetupFlightMap()
    {
        Transform panel = transform.Find("EOSAT Dashboard (Generated)/Right camera controls/Flight map area");
        if (panel == null) return;
        mapParent = panel;
        Transform placeholder = panel.Find("Map placeholder");
        if (placeholder != null) placeholder.gameObject.SetActive(false);
        RectTransform baseRect = Rect("World map", panel, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, Vector2.zero);
        baseRect.anchorMin = Vector2.zero; baseRect.anchorMax = Vector2.one;
        baseRect.offsetMin = new Vector2(5, 5); baseRect.offsetMax = new Vector2(-5, -5);
        mapBase = baseRect.gameObject.AddComponent<RawImage>();
        mapBase.texture = Resources.Load<Texture2D>("EOSAT_FlightMap");
        mapBase.color = Color.white;
        mapBase.raycastTarget = false;
        RectTransform plot = Rect("Ground track", baseRect, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, Vector2.zero);
        plot.anchorMin = Vector2.zero; plot.anchorMax = Vector2.one;
        plot.offsetMin = Vector2.zero; plot.offsetMax = Vector2.zero;
        mapLine = plot.gameObject.AddComponent<RawImage>();
        mapLine.raycastTarget = false;
        mapLine.color = Cyan;
        RectTransform dot = Rect("Satellite subpoint", plot, new Vector2(.5f,.5f), new Vector2(.5f,.5f), Vector2.zero, new Vector2(9, 9));
        Image marker = dot.gameObject.AddComponent<Image>();
        marker.color = C("FFC933"); marker.raycastTarget = false;
        mapMarker = dot;
        UpdateMapLine();
    }
    private void UpdateMapLine()
    {
        if (mapLine == null) return;
        if (trackTexture != null) Destroy(trackTexture);
        trackTexture = new Texture2D(MapWidth, MapHeight, TextureFormat.RGBA32, false);
        trackTexture.name = "EOSAT dynamic CSV ground track";
        trackTexture.wrapMode = TextureWrapMode.Clamp;
        trackTexture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[MapWidth * MapHeight];
        for (int i = 1; i < track.Count; i++)
        {
            int x0 = MapX(track[i-1].lon), y0 = MapY(track[i-1].lat);
            int x1 = MapX(track[i].lon), y1 = MapY(track[i].lat);
            if (Math.Abs(x1-x0) > MapWidth / 2) continue; // Do not draw across the date line.
            PlotLine(pixels, x0, y0, x1, y1);
        }
        trackTexture.SetPixels32(pixels);
        trackTexture.Apply(false, false);
        mapLine.texture = trackTexture;
    }
    private static int MapX(double lon) { return Mathf.Clamp(Mathf.RoundToInt((float)((lon+180d)/360d*(MapWidth-1))),0,MapWidth-1); }
    private static int MapY(double lat) { return Mathf.Clamp(Mathf.RoundToInt((float)((lat+90d)/180d*(MapHeight-1))),0,MapHeight-1); }
    private static void PlotLine(Color32[] pixels, int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1-x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1-y0), sy = y0 < y1 ? 1 : -1, e = dx+dy;
        while (true)
        {
            for(int yy=-1;yy<=1;yy++) for(int xx=-1;xx<=1;xx++)
            {
                int xp=x0+xx, yp=y0+yy;
                if(xp >= 0 && xp < MapWidth && yp >= 0 && yp < MapHeight)
                    pixels[yp*MapWidth+xp] = new Color32(255,255,255,(byte)(xx==0&&yy==0 ? 225 : 65));
            }
            if (x0==x1 && y0==y1) break;
            int e2=2*e;
            if(e2>=dy){ e+=dy; x0+=sx; }
            if(e2<=dx){ e+=dx; y0+=sy; }
        }
    }
    private void UpdateMapMarker()
    {
        if (officialVR != null && officialVR.IsOfficial)
        {
            if (mapLine != null) mapLine.gameObject.SetActive(!officialVR.IsLive && track.Count > 0);
            if (mapMarker == null) return;
            mapMarker.gameObject.SetActive(officialVR.HasFrame);
            if (!officialVR.HasFrame) return;
            mapMarker.anchorMin = mapMarker.anchorMax = new Vector2(
                Mathf.Clamp01((float)((officialVR.Longitude + 180d) / 360d)),
                Mathf.Clamp01((float)((officialVR.Latitude + 90d) / 180d)));
            mapMarker.anchoredPosition = Vector2.zero;
            return;
        }
        if (mapMarker == null || telemetry == null || !telemetry.HasTelemetry || track.Count == 0)
        {
            if (mapMarker != null) mapMarker.gameObject.SetActive(false);
            return;
        }
        int lo=0, hi=track.Count-1;
        double met=telemetry.CurrentMET;
        while(lo<hi){ int mid=(lo+hi+1)/2; if(track[mid].met<=met)lo=mid;else hi=mid-1; }
        Location p=track[lo];
        if(lo+1<track.Count && track[lo+1].met>p.met)
        {
            Location next=track[lo+1];
            double t=Math.Max(0d,Math.Min(1d,(met-p.met)/(next.met-p.met)));
            double delta=next.lon-p.lon;
            if(delta>180d)delta-=360d; else if(delta<-180d)delta+=360d;
            p.lon=p.lon+delta*t;
            if(p.lon>180d)p.lon-=360d;else if(p.lon<-180d)p.lon+=360d;
            p.lat=p.lat+(next.lat-p.lat)*t;
        }
        mapMarker.gameObject.SetActive(true);
        Vector2 anchor=new Vector2((float)((p.lon+180d)/360d), (float)((p.lat+90d)/180d));
        mapMarker.anchorMin=mapMarker.anchorMax=anchor;
        mapMarker.anchoredPosition=Vector2.zero;
    }

    [ContextMenu("Test / Simulate Missing Telemetry")]
    public void TestMissing() { simulateMissing = true; Evaluate(Time.realtimeSinceStartup); }
    [ContextMenu("Test / Simulate Abnormal Orbit")]
    public void TestOrbit() { simulateBadOrbit = true; Evaluate(Time.realtimeSinceStartup); }
    [ContextMenu("Test / Simulate Critical Alert")]
    public void TestCritical() { simulateCritical = true; Evaluate(Time.realtimeSinceStartup); }
    [ContextMenu("Test / Clear All Simulated Faults")]
    public void ClearTests() { simulateMissing = simulateBadOrbit = simulateCritical = false; Evaluate(Time.realtimeSinceStartup); }

    private void OnDestroy()
    {
        if (trackTexture != null) Destroy(trackTexture);
        if (softAlert != null) Destroy(softAlert);
        if (criticalAlert != null) Destroy(criticalAlert);
    }
}
