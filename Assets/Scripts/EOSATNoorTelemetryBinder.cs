using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Updates Noor's EXISTING Satellite / Telemetry / Dashboard UI.
// No generated panels: connects existing TMP readouts and map marker to one sample frame.
[DefaultExecutionOrder(2000)]
[DisallowMultipleComponent]
public sealed class EOSATNoorTelemetryBinder : MonoBehaviour
{
    public EOSATUnifiedReplay replay;
    public Transform satelliteUI;
    public RectTransform flightPathMap;
    public RectTransform satelliteMapMarker;
    public bool driveMapMarker = true;
    public bool autoBindReadouts = true;
    public bool disableDeployButtonsDuringReadOnlyReplay = true;
    [Min(.05f)] public float refreshInterval = .15f;

    [Header("Optional exact Noor fields (assign if auto-bind misses one)")]
    public TMP_Text altitudeValue;
    public TMP_Text velocityValue;
    public TMP_Text latitudeValue;
    public TMP_Text longitudeValue;
    public TMP_Text missionTimeValue;
    public TMP_Text eclipseValue;
    public TMP_Text groundContactValue;
    public TMP_Text antennaValue;
    public TMP_Text wingPlusYValue;
    public TMP_Text wingMinusYValue;
    public TMP_Text phaseValue;
    public TMP_Text aocsValue;
    public TMP_Text batteryValue;

    private sealed class Field
    {
        public TMP_Text target;
        public string kind;
        public string original;
    }
    private readonly List<Field> fields = new List<Field>();
    private float nextRefresh;
    private bool bound;

    private void Start()
    {
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (satelliteUI == null)
        {
            GameObject ui = GameObject.Find("SatelliteUI");
            if (ui != null) satelliteUI = ui.transform;
        }
        Bind();
    }

    public void Bind()
    {
        fields.Clear();
        if (satelliteUI == null) return;
        MapExplicit(altitudeValue, "altitude");
        MapExplicit(velocityValue, "velocity");
        MapExplicit(latitudeValue, "latitude");
        MapExplicit(longitudeValue, "longitude");
        MapExplicit(missionTimeValue, "met");
        MapExplicit(eclipseValue, "sunlight");
        MapExplicit(groundContactValue, "contact");
        MapExplicit(antennaValue, "antenna");
        MapExplicit(wingPlusYValue, "pluswing");
        MapExplicit(wingMinusYValue, "minuswing");
        MapExplicit(phaseValue, "phase");
        MapExplicit(aocsValue, "aocs");
        MapExplicit(batteryValue, "battery");

        if (autoBindReadouts)
        {
            foreach (TMP_Text label in satelliteUI.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label == null || AlreadyMapped(label) || label.GetComponentInParent<Button>() != null) continue;
                if (!InNoorPanel(label.transform)) continue;
                string key = Key(label.gameObject.name + " " + (label.transform.parent != null ? label.transform.parent.name : ""));
                string kind = Kind(key);
                if (kind == null) continue;
                string current = label.text ?? "";
                // Don't overwrite static headings such as "ALTITUDE" or "TELEMETRY".
                bool looksLikeValue = key.Contains("value") || key.Contains("readout") || key.Contains("data") ||
                    key.Contains("status") || key.Contains("percent") || key.Contains("number") ||
                    key.Contains("text") || HasDigit(current) || current.Contains(":") ||
                    current.Contains("--") || current.Contains("—");
                if (!looksLikeValue) continue;
                fields.Add(new Field { target = label, kind = kind, original = current });
            }
        }
        if (flightPathMap == null) flightPathMap = FindRect("FlightPathCard", satelliteUI);
        if (flightPathMap == null) flightPathMap = FindRect("FlightPathMap", satelliteUI);
        if (satelliteMapMarker == null) satelliteMapMarker = FindRect("SatelliteMarker", satelliteUI);
        if (disableDeployButtonsDuringReadOnlyReplay)
        {
            foreach (Button button in satelliteUI.GetComponentsInChildren<Button>(true))
            {
                TMP_Text txt = button.GetComponentInChildren<TMP_Text>(true);
                string key = Key(button.name + " " + (txt != null ? txt.text : ""));
                if (key.Contains("deployall") || key.Contains("retractall") || key.Contains("manualdeploy"))
                    button.interactable = false;
            }
        }
        bound = true;
        Debug.Log("EOSAT Noor telemetry: " + fields.Count + " readout(s) connected; map " +
            (flightPathMap != null && satelliteMapMarker != null ? "found" : "needs review") +
            ". Source is OFFLINE client sample; unavailable power values remain N/A.");
    }

    private static bool HasDigit(string s)
    {
        foreach (char c in s) if (char.IsDigit(c)) return true;
        return false;
    }
    private bool InNoorPanel(Transform t)
    {
        for (Transform p = t; p != null && p != satelliteUI; p = p.parent)
        {
            if (p.name == "SideMenuPanel" || p.name == "SatelliteContent" ||
                p.name == "TelemetryContent" || p.name == "DashboardContent" ||
                p.name == "TelemetryPanel" || p.name == "SatelliteInfoPanel") return true;
            if (p.name.Contains("Top + Playback")) return false;
        }
        return false;
    }
    private static string Key(string s)
    {
        StringBuilder result = new StringBuilder();
        foreach (char c in s) if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }
    private static string Kind(string key)
    {
        // First match specific keys so e.g. "telemetry" isn't treated as "MET".
        if (key.Contains("longitude") || key.Contains("lonvalue")) return "longitude";
        if (key.Contains("latitude") || key.Contains("latvalue")) return "latitude";
        if (key.Contains("altitude") || key.Contains("altvalue")) return "altitude";
        if (key.Contains("velocity") || key.Contains("speedkms")) return "velocity";
        if (key.Contains("wingpy") || key.Contains("wingplusy") || key.Contains("wingpositivey")) return "pluswing";
        if (key.Contains("wingmy") || key.Contains("wingminusy") || key.Contains("wingnegativey")) return "minuswing";
        if (key.Contains("antenn")) return "antenna";
        if (key.Contains("eclipse") || key.Contains("sunlight") || key.Contains("shadowstate")) return "sunlight";
        if (key.Contains("groundcontact") || key.Contains("groundlink") || key.Contains("contactstatus")) return "contact";
        if (key.Contains("groundstation")) return "station";
        if (key.Contains("battery") || key.Contains("socvalue")) return "battery";
        if (key.Contains("powergenerated") || key.Contains("generatedpower")) return "power";
        if (key.Contains("aocs")) return "aocs";
        if (key.Contains("missionphase") || key.Contains("phasevalue")) return "phase";
        if (key.Contains("metvalue") || key.Contains("missiontime") || key.Contains("elapsedtime")) return "met";
        if (key.Contains("telemetryreadout") || key.Contains("telemetrydata") || key.Contains("telemetryvalues")) return "all";
        return null;
    }
    private static RectTransform FindRect(string name, Transform root)
    {
        foreach (RectTransform t in root.GetComponentsInChildren<RectTransform>(true))
            if (t.name == name) return t;
        return null;
    }
    private void MapExplicit(TMP_Text target, string kind)
    {
        if (target != null) fields.Add(new Field { target = target, kind = kind, original = target.text ?? "" });
    }
    private bool AlreadyMapped(TMP_Text label)
    {
        foreach (Field f in fields) if (f.target == label) return true;
        return false;
    }

    private void Update()
    {
        if (!bound || replay == null || !replay.HasFrame) return;
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + refreshInterval;
        foreach (Field item in fields)
        {
            if (item.target == null) continue;
            string value = Value(item.kind);
            if (value == null) continue;
            string original = item.original ?? "";
            // Keep existing captions if they had one (e.g. ALTITUDE: 500 km).
            int colon = original.IndexOf(':');
            if (colon >= 0 && colon < 32 && !original.Contains("\n"))
                item.target.text = original.Substring(0, colon + 1) + " " + value;
            else item.target.text = value;
        }
        if (driveMapMarker) UpdateMap();
    }

    private string Value(string kind)
    {
        switch (kind)
        {
            case "altitude": return replay.AltitudeKm.ToString("F1") + " km";
            case "velocity": return replay.VelocityKmS.ToString("F2") + " km/s";
            case "latitude": return replay.Latitude.ToString("F3") + "°";
            case "longitude": return replay.Longitude.ToString("F3") + "°";
            case "met": return "T+ " + Clock(replay.CurrentMET);
            case "sunlight": return replay.InEclipse ? "ECLIPSE" : "SUNLIGHT";
            case "contact": return replay.GroundContact ? "CONTACT" : "NO GROUND LINK";
            case "station": return string.IsNullOrEmpty(replay.GroundStation) ? "—" : replay.GroundStation;
            case "antenna": return replay.AntennaState;
            case "pluswing": return replay.WingPyState + " " + (replay.WingPyFraction * 100f).ToString("F0") + "%";
            case "minuswing": return replay.WingMyState + " " + (replay.WingMyFraction * 100f).ToString("F0") + "%";
            case "phase": return replay.MissionPhase;
            case "aocs": return replay.AocsMode;
            case "battery": return replay.HasBatteryPercent ? replay.BatteryPercent.ToString("F1") + "%" : "N/A (not in sample)";
            case "power": return replay.HasPowerData ? replay.GeneratedWatts.ToString("F1") + " W" : "N/A (not in sample)";
            case "all": return "ALT " + replay.AltitudeKm.ToString("F1") + " km   VEL " + replay.VelocityKmS.ToString("F2") + " km/s\n" +
                    "LAT " + replay.Latitude.ToString("F3") + "°   LON " + replay.Longitude.ToString("F3") + "°\n" +
                    "T+ " + Clock(replay.CurrentMET) + "   " + (replay.InEclipse ? "ECLIPSE" : "SUNLIGHT") + "\n" +
                    "ANTENNA " + replay.AntennaState + "   CONTACT " + (replay.GroundContact ? "YES" : "NO") + "\n" +
                    "+Y " + (replay.WingPyFraction * 100f).ToString("F0") + "%   -Y " + (replay.WingMyFraction * 100f).ToString("F0") + "%\n" +
                    "PHASE " + replay.MissionPhase;
            default: return null;
        }
    }

    private static string Clock(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0d, seconds));
        return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
    }

    private void UpdateMap()
    {
        if (flightPathMap == null || satelliteMapMarker == null) return;
        Rect rect = flightPathMap.rect;
        if (rect.width <= .1f || rect.height <= .1f) return;
        // Equirectangular world map: west -180 at left, east +180 at right.
        float u = Mathf.Repeat((replay.Longitude + 180f) / 360f, 1f);
        float v = Mathf.Clamp01((replay.Latitude + 90f) / 180f);
        Vector3 localPoint = new Vector3(rect.xMin + rect.width * u, rect.yMin + rect.height * v, 0f);
        satelliteMapMarker.position = flightPathMap.TransformPoint(localPoint);
    }
}
