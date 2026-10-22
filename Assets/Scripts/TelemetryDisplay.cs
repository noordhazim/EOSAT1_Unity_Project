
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
            return;

        string solarStatus = "UNKNOWN";

        if (solarPanelController != null)
        {
            solarStatus = solarPanelController.panelsDeployed
                ? "DEPLOYED"
                : "STOWED";
        }

        satelliteStatusText.text =
            $"Satellite: EOSAT-1\n" +
            $"Altitude: {altitude:F1} km\n" +
            $"Velocity: {velocity:F2} km/s\n" +
            $"Orbit Status: ACTIVE\n" +
            $"Solar Panels (Demo): {solarStatus}\n" +
            $"Sun Exposure: {(inEclipse ? "ECLIPSE" : "SUNLIGHT")}\n\n" +
            $"Telemetry: {(telemetryConnected ? "SIMULATOR" : "DEMO VALUES")}";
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
