
using UnityEngine;
using TMPro;
using CesiumForUnity;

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

    [Header("Cesium")]
    public CesiumGeoreference cesiumGeoreference;

    [Header("View Label")]
    public TMP_Text viewLabel;

    [Header("Earth-Aligned View")]
    public float earthViewDistance = 3f;
    public float earthViewHeight = 1f;
    public float trailingDistance = 2f;

    [Header("Spacecraft-Aligned Views")]
    public float spacecraftViewDistance = 2f;
    public float spacecraftClearance = 0.5f;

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
    private bool initialized = false;

    void Start()
    {
        if (cesiumGeoreference == null)
        {
            cesiumGeoreference =
                FindFirstObjectByType<CesiumGeoreference>();
        }

        UpdateViewLabel();
    }

    void Update()
    {
        float scroll = Input.mouseScrollDelta.y;

        if (Mathf.Abs(scroll) > 0.01f)
        {
            SetZoomScale(zoomScale - scroll * zoomStep);
        }
    }

    public void NextView()
    {
        currentView = (View)(((int)currentView + 1) % 4);
        initialized = false;
        UpdateViewLabel();
    }

    public void ZoomIn()
    {
        SetZoomScale(zoomScale - zoomStep);
    }

    public void ZoomOut()
    {
        SetZoomScale(zoomScale + zoomStep);
    }

    private void SetZoomScale(float value)
    {
        zoomScale = Mathf.Clamp(
            value,
            minZoomScale,
            maxZoomScale
        );
    }

    private void UpdateViewLabel()
    {
        if (viewLabel == null)
            return;

        viewLabel.text =
            currentView + " View (" +
            ((int)currentView + 1) + "/4)";
    }

    void LateUpdate()
    {
        if (satellite == null)
            return;

        Vector3 satellitePosition = satellite.position;

        // Cesium's local up direction changes with geographic
        // position. Use the globe anchor when available.
        Vector3 radial = satellite.up;

        CesiumGlobeAnchor anchor =
            satellite.GetComponent<CesiumGlobeAnchor>();

        if (anchor != null && cesiumGeoreference != null)
        {
            radial = satellitePosition -
                cesiumGeoreference.transform.position;
        }

        if (radial.sqrMagnitude < 0.0001f)
            radial = Vector3.up;

        radial.Normalize();

        Vector3 tangent = Vector3.ProjectOnPlane(
            satellite.forward,
            radial
        );

        if (tangent.sqrMagnitude < 0.0001f)
        {
            tangent = Vector3.ProjectOnPlane(
                Vector3.forward,
                radial
            );
        }

        tangent.Normalize();

        Vector3 targetPosition;
        Vector3 targetUp = radial;

        float distance =
            (currentView == View.Payload ||
             currentView == View.SolarPanels)
                ? spacecraftViewDistance * zoomScale
                : earthViewDistance * zoomScale;

        switch (currentView)
        {
            case View.Earth:
                targetPosition =
                    satellitePosition +
                    radial * distance -
                    tangent * trailingDistance * zoomScale +
                    radial * earthViewHeight * zoomScale;
                break;

            case View.Sun:
                Vector3 sunDirection =
                    telemetryReceiver != null
                        ? telemetryReceiver.SunDirection
                        : Vector3.zero;

                if (sunDirection.sqrMagnitude < 0.0001f)
                    sunDirection = radial;

                sunDirection.Normalize();

                targetPosition =
                    satellitePosition -
                    sunDirection * distance;
                break;

            case View.Payload:
                targetPosition =
                    satellitePosition +
                    satellite.forward * distance;

                targetUp = satellite.up;
                break;

            default:
                targetPosition =
                    satellitePosition +
                    satellite.up * distance;

                targetUp = satellite.forward;
                break;
        }

        Vector3 offset =
            targetPosition - satellitePosition;

        if (offset.sqrMagnitude < 0.0001f)
            offset = radial;

        float minimumDistance =
            GetSatelliteExtentAlong(offset.normalized) +
            spacecraftClearance;

        if (offset.magnitude < minimumDistance)
        {
            targetPosition =
                satellitePosition +
                offset.normalized * minimumDistance;
        }

        // Teleport the camera to its first valid position.
        // This avoids interpolating from the old scene origin
        // to a satellite hundreds of kilometres away.
        if (!initialized)
        {
            transform.position = targetPosition;
            initialized = true;
        }
        else
        {
            float blend =
                1f - Mathf.Exp(
                    -smoothSpeed * Time.deltaTime
                );

            transform.position = Vector3.Lerp(
                transform.position,
                targetPosition,
                blend
            );
        }

        Vector3 lookDirection =
            satellitePosition - transform.position;

        if (lookDirection.sqrMagnitude < 0.0001f)
            return;

        if (Vector3.Cross(lookDirection, targetUp)
            .sqrMagnitude < 0.0001f)
        {
            targetUp = tangent;
        }

        Quaternion rotation = Quaternion.LookRotation(
            lookDirection,
            targetUp
        );

        transform.rotation = rotation;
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
                Mathf.Abs(direction.x) * extents.x +
                Mathf.Abs(direction.y) * extents.y +
                Mathf.Abs(direction.z) * extents.z;

            float projection =
                Vector3.Dot(
                    bounds.center - satellite.position,
                    direction
                ) + projectedExtent;

            maximumProjection =
                Mathf.Max(maximumProjection, projection);
        }

        return maximumProjection;
    }
}
