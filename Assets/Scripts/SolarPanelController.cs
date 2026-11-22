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
    public float rotationSpeed = 60f;

    [Header("Left Panel Angles")]
    public float leftDeployedAngle = 0f;
    public float leftStowedAngle = -90f;

    [Header("Right Panel Angles")]
    public float rightDeployedAngle = 0f;
    public float rightStowedAngle = 270f;

    [Header("State")]
    public bool panelsDeployed = false;

    private float leftProgress;
    private float rightProgress;

    void Start()
    {
        leftProgress = panelsDeployed ? 1f : 0f;
        rightProgress = panelsDeployed ? 1f : 0f;

        SnapToCurrentState();
        UpdateButton();
    }

    void Update()
    {
        float leftTarget = panelsDeployed ? leftDeployedAngle : leftStowedAngle;
        float rightTarget = panelsDeployed ? rightDeployedAngle : rightStowedAngle;

        RotateToAngle(leftHinge, leftTarget);
        RotateToAngle(rightHinge, rightTarget);

        UpdateProgress(ref leftProgress, leftHinge, leftStowedAngle, leftDeployedAngle);
        UpdateProgress(ref rightProgress, rightHinge, rightStowedAngle, rightDeployedAngle);

        UpdateButton();
    }

    public void ToggleSolarPanels()
    {
        panelsDeployed = !panelsDeployed;
        UpdateButton();

        Debug.Log("Solar panels: " +
                  (panelsDeployed ? "DEPLOYING" : "RETRACTING"));
    }

    void UpdateProgress(
        ref float progress,
        Transform hinge,
        float stowedAngle,
        float deployedAngle)
    {
        float targetProgress = panelsDeployed ? 1f : 0f;

        if (hinge == null)
        {
            progress = targetProgress;
            return;
        }

        float travel = Mathf.Abs(Mathf.DeltaAngle(stowedAngle, deployedAngle));

        if (travel < 0.001f)
        {
            progress = targetProgress;
            return;
        }

        float progressSpeed = Mathf.Max(0f, rotationSpeed) / travel;

        progress = Mathf.MoveTowards(
            progress,
            targetProgress,
            progressSpeed * Time.deltaTime
        );
    }

    int GetDeploymentPercent()
    {
        return Mathf.RoundToInt((leftProgress + rightProgress) * 50f);
    }

    void UpdateButton()
    {
        if (buttonText == null) return;

        string action = panelsDeployed ? "Retract" : "Deploy";
        buttonText.text = $"{action} ({GetDeploymentPercent()}%)";
    }

    void SnapToCurrentState()
    {
        float leftTarget = panelsDeployed ? leftDeployedAngle : leftStowedAngle;
        float rightTarget = panelsDeployed ? rightDeployedAngle : rightStowedAngle;

        SetLocalAngle(leftHinge, leftTarget);
        SetLocalAngle(rightHinge, rightTarget);
    }

    void RotateToAngle(Transform hinge, float targetAngle)
    {
        if (hinge == null) return;

        Vector3 euler = hinge.localEulerAngles;
        float currentAngle = GetAxisAngle(euler);

        float newAngle = Mathf.MoveTowardsAngle(
            currentAngle,
            targetAngle,
            Mathf.Max(0f, rotationSpeed) * Time.deltaTime
        );

        SetLocalAngle(hinge, newAngle);
    }

    float GetAxisAngle(Vector3 euler)
    {
        switch (rotationAxis)
        {
            case RotationAxis.X: return euler.x;
            case RotationAxis.Y: return euler.y;
            case RotationAxis.Z: return euler.z;
            default: return euler.y;
        }
    }

    void SetLocalAngle(Transform hinge, float angle)
    {
        if (hinge == null) return;

        Vector3 euler = hinge.localEulerAngles;

        switch (rotationAxis)
        {
            case RotationAxis.X:
                euler.x = angle;
                break;
            case RotationAxis.Y:
                euler.y = angle;
                break;
            case RotationAxis.Z:
                euler.z = angle;
                break;
        }

        hinge.localEulerAngles = euler;
    }
}