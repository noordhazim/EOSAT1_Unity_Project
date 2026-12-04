using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Recorded telemetry follows the same mission clock as the spacecraft and timeline.
// The existing status button switches to the independent live socket monitor.
[DefaultExecutionOrder(2300)]
public class TelemetryLiveUI : MonoBehaviour
{
    [SerializeField] private VRLinkClient client;
    [SerializeField] private TMP_Text feedText;
    [SerializeField] private TMP_Text orbitText;
    [SerializeField] private TMP_Text flightStateText;
    [SerializeField] private SolarPanelController solarPanelController;

    private EOSATUnifiedReplay replay;
    private TMP_Text modeHint;
    private Button sourceButton;
    private static bool viewLive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetMode() { viewLive = false; }

    private void OnEnable()
    {
        if (feedText != null)
            sourceButton = feedText.GetComponentInParent<Button>();
        if (sourceButton != null)
        {
            sourceButton.onClick.RemoveListener(ToggleSource);
            sourceButton.onClick.AddListener(ToggleSource);
            Transform card = sourceButton.transform.parent;
            Transform hint = card != null ? card.Find("Text (TMP)") : null;
            if (hint != null) modeHint = hint.GetComponent<TMP_Text>();
        }
    }

    private void OnDisable()
    {
        if (sourceButton != null) sourceButton.onClick.RemoveListener(ToggleSource);
    }

    private void ToggleSource() { viewLive = !viewLive; }

    private void LateUpdate()
    {
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (client == null) client = FindFirstObjectByType<VRLinkClient>();
        bool recorded = replay != null && replay.isActiveAndEnabled && replay.HasFrame;
        bool liveFresh = client != null && client.isActiveAndEnabled &&
            Time.unscaledTime - client.LastReceivedRealtime < 2.1f;
        if (sourceButton != null) sourceButton.interactable = recorded;

        if (recorded && !viewLive)
        {
            string mode = replay.IsPaused ? "PAUSED" : replay.PlaybackSpeed.ToString("0.#") + "x";
            string source = "REPLAY";
            SetText(feedText, $"{source} {mode} | SEQ {replay.CurrentSampleSequence}");
            SetText(modeHint, replay.IsAstronomyMode ? "Recorded / current sky\nClick for live monitor" : "Recorded replay\nClick for live monitor");
            RenderOrbit(source, replay.AltitudeKm, replay.VelocityKmS, replay.Latitude, replay.Longitude);
            RenderFlight(source, replay.AocsMode, replay.PointingMode, replay.BodyRateDegS,
                replay.SunFraction, replay.InEclipse, replay.WingPyState, replay.WingPyFraction,
                replay.WingMyState, replay.WingMyFraction, replay.AntennaState,
                replay.SpacecraftMode, replay.MissionPhase, replay.GroundContact, replay.GroundStation);
            return;
        }

        SetText(modeHint, recorded ? "Independent LIVE monitor\nClick for replay" : "Live test stream · 1 frame/s nominal");
        StateFrame frame = client != null ? client.Latest : null;
        if (frame == null)
        {
            SetText(feedText, client == null ? "NO LIVE CLIENT" : "WAITING FOR LIVE DATA");
            SetText(orbitText, "LIVE ORBIT\nWaiting for telemetry");
            SetText(flightStateText, "LIVE FLIGHT STATE\nWaiting for telemetry");
            return;
        }
        bool paused = client.IsPlaybackPaused;
        SetText(feedText, $"{(paused ? "LIVE PAUSED" : liveFresh ? "LIVE" : "STALE")} | SEQ {frame.seq}");
        // Never let the monitoring tab drive the recorded satellite's solar wings.
        if (!recorded && !paused && frame.sun != null && solarPanelController != null)
            solarPanelController.SetEclipseState(frame.sun.in_eclipse);
        if (frame.orbit != null)
            RenderOrbit("LIVE", frame.orbit.alt_km, Magnitude(frame.orbit.vel_eci_km_s),
                frame.orbit.lat_deg, frame.orbit.lon_deg);
        else SetText(orbitText, "LIVE ORBIT\nUnavailable");
        if (frame.attitude != null && frame.sun != null && frame.deploy != null &&
            frame.deploy.wing_py != null && frame.deploy.wing_my != null && frame.mission != null)
        {
            RenderFlight("LIVE", frame.attitude.aocs_mode, frame.attitude.pointing,
                Magnitude(frame.attitude.rate_body_deg_s), frame.sun.sun_fraction, frame.sun.in_eclipse,
                frame.deploy.wing_py.state, frame.deploy.wing_py.fraction,
                frame.deploy.wing_my.state, frame.deploy.wing_my.fraction,
                frame.deploy.antenna != null ? frame.deploy.antenna.state : "UNKNOWN",
                frame.mission.sc_mode, frame.mission.phase, frame.mission.in_contact, frame.mission.ground_station);
        }
        else SetText(flightStateText, "LIVE FLIGHT STATE\nIncomplete telemetry");
    }

    private void RenderOrbit(string source, float alt, float speed, float lat, float lon)
    {
        SetText(orbitText, $"{source} ORBIT\nAltitude: {alt:F1} km\nSpeed: {speed:F2} km/s\nLat / Lon: {lat:F2}° / {Mathf.DeltaAngle(0f, lon):F2}°");
    }

    private void RenderFlight(string source, string aocs, string pointing, float rate, float sun, bool eclipse,
        string py, float pyFraction, string my, float myFraction, string antenna, string mission,
        string phase, bool inContact, string station)
    {
        string contact = inContact ? (string.IsNullOrEmpty(station) ? "YES" : station) : "NO";
        string bodyRate = float.IsNaN(rate) || float.IsInfinity(rate) ? "N/A" : $"{rate:F2} deg/s";
        SetText(flightStateText, $"{source} FLIGHT STATE\n" +
            $"AOCS: {aocs} / {pointing}\nBody rate: {bodyRate}\n" +
            $"{(source == "REPLAY" ? "Rec sun" : "Sun")}: {Mathf.RoundToInt(sun * 100f)}% / Eclipse {(eclipse ? "YES" : "NO")}\n" +
            $"Wing +Y: {py} {Mathf.RoundToInt(pyFraction * 100f)}%\n" +
            $"Wing -Y: {my} {Mathf.RoundToInt(myFraction * 100f)}%\n" +
            $"Antenna: {antenna}\nMission: {mission}\nPhase: {phase}\nContact: {contact}");
    }

    private static float Magnitude(float[] a)
    {
        return a == null || a.Length < 3 ? float.NaN : new Vector3(a[0], a[1], a[2]).magnitude;
    }

    private static void SetText(TMP_Text target, string value)
    {
        if (target != null && target.text != value) target.text = value;
    }
}
