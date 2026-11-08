using UnityEngine;
using TMPro;

public class TelemetryDisplay : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_Text satelliteStatusText;

    [Header("Simulated Controls")]
    public SolarPanelController solarPanelController;

    private float altitude = 501f;
    private float velocity = 7.6f;
    private bool inEclipse = false;
    private bool telemetryConnected = false;

    void Update()
    {
        if (!telemetryConnected)
        {
            altitude = 501f + Mathf.Sin(Time.time * 0.2f) * 0.5f;
            velocity = 7.6f + Mathf.Sin(Time.time * 0.1f) * 0.02f;
        }

        UpdateDisplay();
    }

    void UpdateDisplay()
    {
        if (satelliteStatusText == null)
        {
            return;
        }

        string solarStatus = "UNKNOWN";

        if (solarPanelController != null)
        {
            solarStatus = solarPanelController.panelsDeployed
                ? "DEPLOYED"
                : "STOWED";
        }

        string sunStatus = inEclipse
            ? "<color=#FFB86B>ECLIPSE</color>"
            : "<color=#7BE3BD>SUNLIGHT</color>";

        string dataStatus = telemetryConnected
            ? "CSV REPLAY"
            : "DEMO VALUES";

        satelliteStatusText.text =
            $"ALT {altitude:F1} km  |  VEL {velocity:F2} km/s\n" +
            $"SUN  {sunStatus}\n" +
            $"PANELS  {solarStatus} <color=#AAB7C4>(DEMO)</color>\n" +
            $"DATA  {dataStatus}";
    }

    public void SetTelemetry(
        float newAltitude,
        float newVelocity,
        bool newInEclipse)
    {
        altitude = newAltitude;
        velocity = newVelocity;
        inEclipse = newInEclipse;
        telemetryConnected = true;
    }
}