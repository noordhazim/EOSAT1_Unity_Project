using UnityEngine;
using TMPro;

public class SolarPanelController : MonoBehaviour
{
    public enum RotationAxis { X, Y, Z }

    [Header("UI")]
    public TMP_Text buttonText;

    [Header("Hinges")]
    public Transform leftHinge;
    public Transform rightHinge;

    [Header("Rotation")]
    public RotationAxis rotationAxis = RotationAxis.Y;
    [Min(0f)] public float rotationSpeed = 60f;

    [Header("Left Panel Angles")]
    public float leftDeployedAngle = 0f;
    public float leftStowedAngle = -90f;

    [Header("Right Panel Angles")]
    public float rightDeployedAngle = 0f;
    public float rightStowedAngle = 270f;

    [Header("State")]
    public bool panelsDeployed;

    [Header("Automatic Control")]
    [SerializeField] private bool automaticEclipseControl = true;

    private float leftProgress;
    private float rightProgress;
    private bool hingesValid;
    private bool hasEclipseState;
    private bool lastEclipseState;

    private void Awake()
    {
        hingesValid = leftHinge != null && rightHinge != null;

        if (!hingesValid)
        {
            Debug.LogError(
                $"{name}: Assign both Left Hinge and Right Hinge in the SolarPanelController Inspector. " +
                "Deployment will not be reported as complete until both are assigned.",
                this);
        }
    }

    private void Start()
    {
        leftProgress = panelsDeployed ? 1f : 0f;
        rightProgress = panelsDeployed ? 1f : 0f;

        SnapToCurrentState();
        UpdateButton();
    }

    private void Update()
    {
        if (leftHinge != null)
        {
            float leftTarget = panelsDeployed
                ? leftDeployedAngle
                : leftStowedAngle;

            RotateToAngle(leftHinge, leftTarget);
            UpdateProgress(
                ref leftProgress,
                leftHinge,
                leftStowedAngle,
                leftDeployedAngle);
        }

        if (rightHinge != null)
        {
            float rightTarget = panelsDeployed
                ? rightDeployedAngle
                : rightStowedAngle;

            RotateToAngle(rightHinge, rightTarget);
            UpdateProgress(
                ref rightProgress,
                rightHinge,
                rightStowedAngle,
                rightDeployedAngle);
        }

        UpdateButton();
    }

    public void SetEclipseState(bool inEclipse)
    {
        if (!automaticEclipseControl)
            return;

        if (hasEclipseState && lastEclipseState == inEclipse)
            return;

        hasEclipseState = true;
        lastEclipseState = inEclipse;

        // Your observed telemetry signal is reversed:
        // true should deploy; false should retract.
        SetDeployed(!inEclipse);
    }

    // Each button switches to manual control, then sets the panels.
    public void ToggleSolarPanels()
    {
        EnterManualControl();
        SetDeployed(!panelsDeployed);
    }

    public void DeploySolarPanels()
    {
        EnterManualControl();
        SetDeployed(true);
    }

    public void RetractSolarPanels()
    {
        EnterManualControl();
        SetDeployed(false);
    }

    private void EnterManualControl()
    {
        automaticEclipseControl = false;
        Debug.Log($"{name}: manual solar panel control enabled.", this);
    }

    public void SetDeployed(bool deployed)
    {
        panelsDeployed = deployed;
        UpdateButton();

        Debug.Log(
            $"{name}: solar panels {(deployed ? "DEPLOYING" : "RETRACTING")}",
            this);
    }

    private void UpdateProgress(
        ref float progress,
        Transform hinge,
        float stowedAngle,
        float deployedAngle)
    {
        if (hinge == null)
        {
            progress = 0f;
            return;
        }

        float travel = Mathf.Abs(
            Mathf.DeltaAngle(stowedAngle, deployedAngle));

        if (travel < 0.001f)
        {
            progress = panelsDeployed ? 1f : 0f;
            return;
        }

        float targetProgress = panelsDeployed ? 1f : 0f;

        progress = Mathf.MoveTowards(
            progress,
            targetProgress,
            Mathf.Max(0f, rotationSpeed) / travel * Time.deltaTime);
    }

    private int GetDeploymentPercent()
    {
        if (!hingesValid)
            return 0;

        return Mathf.RoundToInt(
            (leftProgress + rightProgress) * 50f);
    }

    private void UpdateButton()
    {
        if (buttonText == null)
            return;

        if (!hingesValid)
        {
            buttonText.text = "Setup required";
            return;
        }

        string action = panelsDeployed ? "Retract" : "Deploy";
        buttonText.text = $"{action} ({GetDeploymentPercent()}%)";
    }

    private void SnapToCurrentState()
    {
        SetLocalAngle(
            leftHinge,
            panelsDeployed ? leftDeployedAngle : leftStowedAngle);

        SetLocalAngle(
            rightHinge,
            panelsDeployed ? rightDeployedAngle : rightStowedAngle);
    }

    private void RotateToAngle(Transform hinge, float targetAngle)
    {
        if (hinge == null)
            return;

        Vector3 euler = hinge.localEulerAngles;
        float currentAngle = GetAxisAngle(euler);

        float newAngle = Mathf.MoveTowardsAngle(
            currentAngle,
            targetAngle,
            Mathf.Max(0f, rotationSpeed) * Time.deltaTime);

        SetLocalAngle(hinge, newAngle);
    }

    private float GetAxisAngle(Vector3 euler)
    {
        switch (rotationAxis)
        {
            case RotationAxis.X: return euler.x;
            case RotationAxis.Y: return euler.y;
            case RotationAxis.Z: return euler.z;
            default: return euler.y;
        }
    }

    private void SetLocalAngle(Transform hinge, float angle)
    {
        if (hinge == null)
            return;

        Vector3 euler = hinge.localEulerAngles;

        switch (rotationAxis)
        {
            case RotationAxis.X: euler.x = angle; break;
            case RotationAxis.Y: euler.y = angle; break;
            case RotationAxis.Z: euler.z = angle; break;
        }

        hinge.localEulerAngles = euler;
    }
}