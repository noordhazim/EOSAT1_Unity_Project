using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class SatelliteWingUIController : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] TMP_Text nxStatusText;
    [SerializeField] TMP_Text pxStatusText;
    [SerializeField] TMP_Text nxButtonText;
    [SerializeField] TMP_Text pxButtonText;
    [SerializeField] Image nxProgressFill;
    [SerializeField] Image pxProgressFill;

    [Header("Solar array hinges")]
    [SerializeField] Transform nxHinge;
    [SerializeField] Transform pxHinge;

    [Header("Hinge angles")]
    [SerializeField] float nxDeployedAngle = -180f;
    [SerializeField] float nxStowedAngle = -360f;
    [SerializeField] float pxDeployedAngle = 180f;
    [SerializeField] float pxStowedAngle = -360f;

    [Header("Rotation")]
    [SerializeField] float rotationSpeed = 60f;

    float nxProgress;
    float pxProgress;
    float nxTarget;
    float pxTarget;

    Coroutine nxAnimation;
    Coroutine pxAnimation;

    void Start()
    {
        // Match the old controller's initial deployed state.
        nxProgress = nxTarget = 1f;
        pxProgress = pxTarget = 1f;

        SetLocalAngle(nxHinge, nxDeployedAngle);
        SetLocalAngle(pxHinge, pxDeployedAngle);

        RefreshWing(true);
        RefreshWing(false);
    }

    public void ToggleNX()
    {
        SetTarget(true, nxTarget >= 0.5f ? 0f : 1f);
    }

    public void TogglePX()
    {
        SetTarget(false, pxTarget >= 0.5f ? 0f : 1f);
    }

    public void DeployAll()
    {
        SetTarget(true, 1f);
        SetTarget(false, 1f);
    }

    public void RetractAll()
    {
        SetTarget(true, 0f);
        SetTarget(false, 0f);
    }

    void SetTarget(bool isNX, float target)
    {
        if (isNX)
        {
            if (nxAnimation != null)
                StopCoroutine(nxAnimation);

            nxTarget = target;
            nxAnimation = StartCoroutine(AnimateWing(true, target));
        }
        else
        {
            if (pxAnimation != null)
                StopCoroutine(pxAnimation);

            pxTarget = target;
            pxAnimation = StartCoroutine(AnimateWing(false, target));
        }
    }

    IEnumerator AnimateWing(bool isNX, float target)
    {
        float progress = isNX ? nxProgress : pxProgress;
        float stowedAngle = isNX ? nxStowedAngle : pxStowedAngle;
        float deployedAngle = isNX ? nxDeployedAngle : pxDeployedAngle;
        float travel = Mathf.Abs(Mathf.DeltaAngle(stowedAngle, deployedAngle));
        float progressSpeed = travel > 0.001f
            ? Mathf.Max(0f, rotationSpeed) / travel
            : 0f;

        while (!Mathf.Approximately(progress, target))
        {
            progress = Mathf.MoveTowards(
                progress,
                target,
                progressSpeed * Time.deltaTime
            );

            if (isNX)
                nxProgress = progress;
            else
                pxProgress = progress;

            RotateHingeTowardTarget(isNX);
            RefreshWing(isNX);

            yield return null;
        }

        Transform hinge = isNX ? nxHinge : pxHinge;
        float finalAngle = target >= 0.5f ? deployedAngle : stowedAngle;
        SetLocalAngle(hinge, finalAngle);

        if (isNX)
        {
            nxProgress = target;
            nxAnimation = null;
        }
        else
        {
            pxProgress = target;
            pxAnimation = null;
        }

        RefreshWing(isNX);
    }

    void RotateHingeTowardTarget(bool isNX)
    {
        Transform hinge = isNX ? nxHinge : pxHinge;
        if (hinge == null) return;

        float targetAngle = isNX
            ? (nxTarget >= 0.5f ? nxDeployedAngle : nxStowedAngle)
            : (pxTarget >= 0.5f ? pxDeployedAngle : pxStowedAngle);

        Vector3 angles = hinge.localEulerAngles;
        float currentAngle = angles.y;

        angles.y = Mathf.MoveTowardsAngle(
            currentAngle,
            targetAngle,
            Mathf.Max(0f, rotationSpeed) * Time.deltaTime
        );

        hinge.localEulerAngles = angles;
    }

    void SetLocalAngle(Transform hinge, float angle)
    {
        if (hinge == null) return;

        Vector3 angles = hinge.localEulerAngles;
        angles.y = angle;
        hinge.localEulerAngles = angles;
    }

    void RefreshWing(bool isNX)
    {
        float progress = isNX ? nxProgress : pxProgress;
        float target = isNX ? nxTarget : pxTarget;
        TMP_Text status = isNX ? nxStatusText : pxStatusText;
        TMP_Text button = isNX ? nxButtonText : pxButtonText;
        Image fill = isNX ? nxProgressFill : pxProgressFill;
        string wingName = isNX ? "NX" : "PX";

        int percent = Mathf.RoundToInt(progress * 100f);

        if (progress <= 0f)
            status.text = "STOWED 0%";
        else if (progress >= 1f)
            status.text = "DEPLOYED 100%";
        else if (target > progress)
            status.text = $"DEPLOYING {percent}%";
        else
            status.text = $"RETRACTING {percent}%";

        button.text = target >= 0.5f
            ? $"Retract {wingName}"
            : $"Deploy {wingName}";

        RectTransform track = fill.rectTransform.parent as RectTransform;
        if (track != null)
        {
            fill.rectTransform.SetSizeWithCurrentAnchors(
                RectTransform.Axis.Horizontal,
                track.rect.width * progress
            );
        }
    }
}