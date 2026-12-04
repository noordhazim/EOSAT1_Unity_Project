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

    private EOSATUnifiedReplay replay;

    void LateUpdate()
    {
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (replay != null && replay.isActiveAndEnabled && replay.HasFrame)
        {
            altitude = replay.AltitudeKm;
            velocity = replay.VelocityKmS;
            inEclipse = replay.InEclipse;
            telemetryConnected = true;
        }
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
            ? "<color=#" + EOSATColorVision.RGB(EOSATColorVision.Caution(new Color32(255,184,107,255))) + ">ECLIPSE</color>"
            : "<color=#" + EOSATColorVision.RGB(EOSATColorVision.Positive(new Color32(123,227,189,255))) + ">SUNLIGHT</color>";

        bool recorded = replay != null && replay.isActiveAndEnabled && replay.HasFrame;
        string dataStatus = recorded ? "CLIENT SAMPLE" : telemetryConnected ? "CSV REPLAY" : "DEMO VALUES";

        satelliteStatusText.text =
            $"ALT {altitude:F1} km  |  VEL {velocity:F2} km/s\n" +
            $"{(recorded ? "REC SUN" : "SUN")}  {sunStatus}\n" +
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