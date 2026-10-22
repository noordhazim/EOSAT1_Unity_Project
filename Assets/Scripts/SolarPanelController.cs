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
    public float rotationSpeed = 120f;

    [Header("Left Panel Angles")]
    public float leftDeployedAngle = 0f;
    public float leftStowedAngle = 90f;

    [Header("Right Panel Angles")]
    public float rightDeployedAngle = 0f;
    public float rightStowedAngle = -90f;

    [Header("State")]
    public bool panelsDeployed = true;

    void Start()
    {
        SnapToCurrentState();
        UpdateButton();
    }

    void Update()
    {
        float leftTarget = panelsDeployed ? leftDeployedAngle : leftStowedAngle;
        float rightTarget = panelsDeployed ? rightDeployedAngle : rightStowedAngle;

        RotateToAngle(leftHinge, leftTarget);
        RotateToAngle(rightHinge, rightTarget);
    }

    public void ToggleSolarPanels()
    {
        panelsDeployed = !panelsDeployed;
        UpdateButton();

        Debug.Log("Solar panels: " + (panelsDeployed ? "DEPLOYED" : "STOWED"));
    }

    void UpdateButton()
    {
        if (buttonText != null)
        {
            buttonText.text = panelsDeployed ? "Retract Solar Panels" : "Deploy Solar Panels";
        }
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

        float newAngle = Mathf.MoveTowardsAngle(currentAngle, targetAngle, rotationSpeed * Time.deltaTime);

        SetLocalAngle(hinge, newAngle);
    }

    float GetAxisAngle(Vector3 euler)
    {
        switch (rotationAxis)
        {
            case RotationAxis.X: return euler.x;
            case RotationAxis.Y: return euler.y;
            case RotationAxis.Z: return euler.z;
        }
        return euler.y;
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