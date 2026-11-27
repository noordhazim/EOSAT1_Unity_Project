using TMPro;
using UnityEngine;

public class TelemetryLiveUI : MonoBehaviour
{
    [SerializeField] private VRLinkClient client;
    [SerializeField] private TMP_Text feedText;
    [SerializeField] private TMP_Text orbitText;
    [SerializeField] private TMP_Text flightStateText;
    [SerializeField] private SolarPanelController solarPanelController;

    private StateFrame lastFrame;
    private float lastFrameTime = -999f;

    private void Update()
    {
        if (client == null)
        {
            SetText(feedText, "NO CLIENT");
            return;
        }

        StateFrame frame = client.Latest;

        if (frame == null)
        {
            SetText(feedText, "WAITING FOR LIVE DATA");
            return;
        }

        if (!object.ReferenceEquals(frame, lastFrame))
        {
            lastFrame = frame;
            lastFrameTime = Time.unscaledTime;
        }

        // Send live eclipse changes to the panel controller.
        if (frame.sun != null && solarPanelController != null)
        {
            solarPanelController.SetEclipseState(frame.sun.in_eclipse);
        }

        bool fresh = Time.unscaledTime - lastFrameTime < 2.1f;
        SetText(feedText, $"{(fresh ? "LIVE" : "STALE")} | SEQ {frame.seq}");

        if (frame.orbit != null)
        {
            float speed = 0f;
            float[] velocity = frame.orbit.vel_eci_km_s;

            if (velocity != null && velocity.Length >= 3)
            {
                speed = Mathf.Sqrt(
                    velocity[0] * velocity[0] +
                    velocity[1] * velocity[1] +
                    velocity[2] * velocity[2]);
            }

            SetText(
                orbitText,
                $"LIVE ORBIT\n" +
                $"Altitude: {frame.orbit.alt_km:F1} km\n" +
                $"Speed: {speed:F2} km/s\n" +
                $"Lat / Lon: {frame.orbit.lat_deg:F2}° / {frame.orbit.lon_deg:F2}°");
        }

        if (frame.attitude != null &&
            frame.sun != null &&
            frame.deploy != null &&
            frame.mission != null)
        {
            float bodyRate = 0f;
            float[] rate = frame.attitude.rate_body_deg_s;

            if (rate != null && rate.Length >= 3)
            {
                bodyRate = Mathf.Sqrt(
                    rate[0] * rate[0] +
                    rate[1] * rate[1] +
                    rate[2] * rate[2]);
            }

            int sunPercent =
                Mathf.RoundToInt(frame.sun.sun_fraction * 100f);
            int pyPercent =
                Mathf.RoundToInt(frame.deploy.wing_py.fraction * 100f);
            int myPercent =
                Mathf.RoundToInt(frame.deploy.wing_my.fraction * 100f);

            string contact = frame.mission.in_contact
                ? (string.IsNullOrEmpty(frame.mission.ground_station)
                    ? "YES"
                    : frame.mission.ground_station)
                : "NO";

            string antennaState = frame.deploy.antenna != null
                ? frame.deploy.antenna.state
                : "UNKNOWN";

            SetText(
                flightStateText,
                $"LIVE FLIGHT STATE\n" +
                $"AOCS: {frame.attitude.aocs_mode} / {frame.attitude.pointing}\n" +
                $"Body rate: {bodyRate:F2} deg/s\n" +
                $"Sun: {sunPercent}% / Eclipse {(frame.sun.in_eclipse ? "YES" : "NO")}\n" +
                $"Wings: +Y {frame.deploy.wing_py.state} {pyPercent}% / " +
                $"-Y {frame.deploy.wing_my.state} {myPercent}%\n" +
                $"Antenna: {antennaState}\n" +
                $"Mission: {frame.mission.sc_mode} / {frame.mission.phase}\n" +
                $"Contact: {contact}");
        }
    }

    private static void SetText(TMP_Text target, string value)
    {
        if (target != null)
            target.text = value;
    }
}