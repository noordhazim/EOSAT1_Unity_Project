using UnityEngine;
using TMPro;

public class FourViewCameraController : MonoBehaviour
{
    public enum View
    {
        Earth,
        Sun,
        Payload,
        SolarPanels
    }

    [Header("Objects")]
    public Transform satellite;
    public Transform earth;
    public TelemetryReceiver telemetryReceiver;

    [Header("View Label")]
    public TMP_Text viewLabel;

    [Header("Earth-Aligned View")]
    public float earthViewDistance = 1.5f;
    public float earthViewHeight = 0.6f;
    public float trailingDistance = 0.8f;

    [Header("Spacecraft-Aligned Views")]
    public float spacecraftViewDistance = 0.4f;
    public float spacecraftClearance = 0.35f;

    [Header("Earth Clearance")]
    public float earthRadiusFallback = 5f;
    public float earthClearance = 0.5f;

    [Header("Camera Movement")]
    public float smoothSpeed = 5f;

    [Header("Zoom")]
    public float zoomStep = 0.1f;
    public float minZoomScale = 0.5f;
    public float maxZoomScale = 3f;

    private View currentView = View.Earth;
    private float zoomScale = 1f;

    void Start()
    {
        UpdateViewLabel();
    }

    void Update()
    {
        // Mouse-wheel zoom for desktop testing.
        float scroll = Input.mouseScrollDelta.y;

        if (Mathf.Abs(scroll) > 0.01f)
        {
            SetZoomScale(zoomScale - scroll * zoomStep);
        }
    }

    public void NextView()
    {
        currentView = (View)(((int)currentView + 1) % 4);
        UpdateViewLabel();

        Debug.Log("Camera view: " + currentView);
    }

    // These can be connected to VR zoom buttons later.
    public void ZoomIn()
    {
        SetZoomScale(zoomScale - zoomStep);
    }

    public void ZoomOut()
    {
        SetZoomScale(zoomScale + zoomStep);
    }

    private void SetZoomScale(float newZoomScale)
    {
        zoomScale = Mathf.Clamp(
            newZoomScale,
            minZoomScale,
            maxZoomScale
        );
    }

    private void UpdateViewLabel()
    {
        if (viewLabel == null)
        {
            return;
        }

        string viewName;

        switch (currentView)
        {
            case View.Earth:
                viewName = "Earth";
                break;

            case View.Sun:
                viewName = "Sun";
                break;

            case View.Payload:
                viewName = "Payload";
                break;

            default:
                viewName = "Solar Panels";
                break;
        }

        viewLabel.text =
            viewName + " View (" + ((int)currentView + 1) + "/4)";
    }

    void LateUpdate()
    {
        if (satellite == null || earth == null)
        {
            return;
        }

        Vector3 targetPosition;
        Vector3 viewUp;

        Vector3 radial =
            (satellite.position - earth.position).normalized;

        Vector3 orbitalTangent = Vector3.Cross(Vector3.up, radial);

        if (orbitalTangent.sqrMagnitude > 0.0001f)
        {
            orbitalTangent.Normalize();
        }
        else
        {
            orbitalTangent = satellite.right;
        }

        float viewDistance;

        if (currentView == View.Payload ||
            currentView == View.SolarPanels)
        {
            viewDistance = spacecraftViewDistance * zoomScale;
        }
        else
        {
            viewDistance = earthViewDistance * zoomScale;
        }

        switch (currentView)
        {
            case View.Earth:
                targetPosition =
                    satellite.position
                    + radial * viewDistance
                    - orbitalTangent * trailingDistance * zoomScale
                    + Vector3.up * earthViewHeight * zoomScale;

                viewUp = Vector3.up;
                break;

            case View.Sun:
                Vector3 sunDirection =
                    telemetryReceiver != null
                        ? telemetryReceiver.SunDirection
                        : Vector3.zero;

                if (sunDirection.sqrMagnitude < 0.0001f)
                {
                    sunDirection = radial;
                }

                sunDirection.Normalize();

                targetPosition =
                    satellite.position - sunDirection * viewDistance;

                viewUp = Vector3.up;
                break;

            case View.Payload:
                targetPosition =
                    satellite.position
                    + satellite.forward * viewDistance;

                viewUp = satellite.up;
                break;

            default:
                targetPosition =
                    satellite.position
                    + satellite.up * viewDistance;

                viewUp = satellite.forward;
                break;
        }

        targetPosition = KeepOutsideSatellite(targetPosition);
        targetPosition = KeepOutsideEarth(targetPosition, radial);

        Vector3 lookDirection = satellite.position - targetPosition;

        if (lookDirection.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Vector3.OrthoNormalize(ref lookDirection, ref viewUp);

        float blend = 1f - Mathf.Exp(
            -smoothSpeed * Time.deltaTime
        );

        Vector3 smoothedPosition = Vector3.Lerp(
            transform.position,
            targetPosition,
            blend
        );

        // Keep the camera outside the models while it moves between views.
        smoothedPosition = KeepOutsideSatellite(smoothedPosition);
        smoothedPosition = KeepOutsideEarth(smoothedPosition, radial);

        transform.position = smoothedPosition;

        Quaternion targetRotation = Quaternion.LookRotation(
            satellite.position - transform.position,
            viewUp
        );

        transform.rotation = Quaternion.Slerp(
            transform.rotation,
            targetRotation,
            blend
        );
    }

    private Vector3 KeepOutsideSatellite(Vector3 cameraPosition)
    {
        Vector3 offset = cameraPosition - satellite.position;

        if (offset.sqrMagnitude < 0.0001f)
        {
            offset = satellite.forward;
        }

        Vector3 direction = offset.normalized;
        float minimumDistance =
            GetSatelliteExtentAlong(direction) + spacecraftClearance;

        if (offset.magnitude < minimumDistance)
        {
            return satellite.position + direction * minimumDistance;
        }

        return cameraPosition;
    }

    private float GetSatelliteExtentAlong(Vector3 direction)
    {
        float maximumProjection = 0f;
        Renderer[] renderers =
            satellite.GetComponentsInChildren<Renderer>();

        foreach (Renderer item in renderers)
        {
            if (!item.enabled ||
                !item.gameObject.activeInHierarchy ||
                item is LineRenderer ||
                item.name.Contains("OrbitPath"))
            {
                continue;
            }

            Bounds bounds = item.bounds;
            Vector3 extents = bounds.extents;

            float projectedExtent =
                Mathf.Abs(direction.x) * extents.x
                + Mathf.Abs(direction.y) * extents.y
                + Mathf.Abs(direction.z) * extents.z;

            float projection =
                Vector3.Dot(bounds.center - satellite.position, direction)
                + projectedExtent;

            maximumProjection =
                Mathf.Max(maximumProjection, projection);
        }

        return maximumProjection;
    }

    private Vector3 KeepOutsideEarth(
        Vector3 cameraPosition,
        Vector3 fallbackDirection
    )
    {
        Vector3 offset = cameraPosition - earth.position;
        float minimumRadius = GetEarthRadius() + earthClearance;

        if (offset.magnitude < minimumRadius)
        {
            Vector3 direction = offset.sqrMagnitude > 0.0001f
                ? offset.normalized
                : fallbackDirection.normalized;

            return earth.position + direction * minimumRadius;
        }

        return cameraPosition;
    }

    private float GetEarthRadius()
    {
        Renderer earthRenderer =
            earth.GetComponentInChildren<Renderer>();

        if (earthRenderer == null)
        {
            return earthRadiusFallback;
        }

        Vector3 extents = earthRenderer.bounds.extents;

        return Mathf.Max(
            extents.x,
            extents.y,
            extents.z
        );
    }
}