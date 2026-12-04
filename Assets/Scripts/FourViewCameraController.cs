using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class FourViewCameraController : MonoBehaviour
{
    public enum View
    {
        Earth,
        Sun,
        Payload,
        SolarPanels,
        Free
    }

    [Header("Objects")]
    public Transform satellite;
    public Transform earth;
    public TelemetryReceiver telemetryReceiver;
    public Transform xrOrigin;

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
    public float earthClearance = 0.1f;

    [Header("Camera Movement")]
    public float smoothSpeed = 5f;

    [Header("Preset Zoom")]
    public float zoomStep = 0.1f;
    public float minZoomScale = 0.5f;
    public float maxZoomScale = 3f;

    [Header("Free View Controls")]
    public float freeOrbitSpeed = 4f;
    public float freeZoomSpeed = 2f;
    public float minFreeDistance = 0.5f;
    public float maxFreeDistance = 30f;

    private View currentView = View.Earth;
    private float zoomScale = 1f;

    public View CurrentView => currentView;
    // Sun view has its own user-controlled zoom; no changes to the other presets.
    private float sunZoomScale = 1.25f;
    public float SunZoomScale => sunZoomScale;
    public float SunViewDistance => earthViewDistance * sunZoomScale;
    private void AdjustSunZoom(float change)
    {
        sunZoomScale = Mathf.Clamp(sunZoomScale + change, 1.25f, 3.5f);
    }

    private float freeYaw;
    private float freePitch;
    private float freeDistance = 3f;

    void Start()
    {
        UpdateViewLabel();
    }

    void Update()
    {
        if (satellite == null)
            return;

        bool pointerOverUI =
            EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject();

        if (currentView == View.Sun)
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > .01f && !pointerOverUI) AdjustSunZoom(-scroll * zoomStep);
            return;
        }

        if (currentView == View.Free)
        {
            // Drag in the Game view to orbit around the satellite.
            if (Input.GetMouseButton(0) && !pointerOverUI)
            {
                freeYaw += Input.GetAxis("Mouse X") * freeOrbitSpeed;
                freePitch -= Input.GetAxis("Mouse Y") * freeOrbitSpeed;
                freePitch = Mathf.Clamp(freePitch, -80f, 80f);
            }

            // Scroll to move closer to or farther from the satellite.
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f && !pointerOverUI)
            {
                freeDistance = Mathf.Clamp(
                    freeDistance - scroll * freeZoomSpeed,
                    minFreeDistance,
                    maxFreeDistance
                );
            }
        }
        else
        {
            // Preset views zoom in and out while respecting the safety clamps.
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f && !pointerOverUI)
            {
                SetZoomScale(zoomScale - scroll * zoomStep);
            }
        }
    }

    // Preserves the existing cycle button, now cycling through all five views.
    public void NextView()
    {
        int next = ((int)currentView + 1) % 5;
        SetView((View)next);
    }

    // Connect these methods to the Dashboard camera buttons.
    public void ShowEarthView() => SetView(View.Earth);
    public void ShowSunView() => SetView(View.Sun);
    public void ShowPayloadView() => SetView(View.Payload);
    public void ShowSolarPanelsView() => SetView(View.SolarPanels);
    public void ShowFreeView() => SetView(View.Free);

    // Reset returns to the Earth view at its default zoom.
    public void ResetView()
    {
        zoomScale = 1f;
        sunZoomScale = 1.25f;
        SetView(View.Earth);
    }

    public void ZoomIn()
    {
        if (currentView == View.Sun) { AdjustSunZoom(-zoomStep); return; }

        if (currentView == View.Free)
        {
            freeDistance = Mathf.Clamp(
                freeDistance - freeZoomSpeed,
                minFreeDistance,
                maxFreeDistance
            );
        }
        else
        {
            SetZoomScale(zoomScale - zoomStep);
        }
    }

    public void ZoomOut()
    {
        if (currentView == View.Sun) { AdjustSunZoom(zoomStep); return; }

        if (currentView == View.Free)
        {
            freeDistance = Mathf.Clamp(
                freeDistance + freeZoomSpeed,
                minFreeDistance,
                maxFreeDistance
            );
        }
        else
        {
            SetZoomScale(zoomScale + zoomStep);
        }
    }

    [Header("Controller Zoom")]
    [Min(0.1f)] public float controllerZoomMultiplier = 5f;

    /// <summary>Continuous zoom from a controller axis: +1 zooms in, -1 zooms out.</summary>
    public void ApplyControllerZoom(float input, float deltaTime)
    {
        if (Mathf.Abs(input) < 0.01f) return;
        if (currentView == View.Sun)
        {
            AdjustSunZoom(-input * zoomStep * controllerZoomMultiplier * deltaTime);
            return;
        }

        if (currentView == View.Free)
        {
            freeDistance = Mathf.Clamp(
                freeDistance - input * freeZoomSpeed * deltaTime,
                minFreeDistance,
                maxFreeDistance
            );
        }
        else
        {
            SetZoomScale(zoomScale - input * zoomStep * controllerZoomMultiplier * deltaTime);
        }
    }

    private void SetView(View view)
    {
        if (view == View.Free && currentView != View.Free)
            InitializeFreeViewFromCurrentCamera();

        currentView = view;
        UpdateViewLabel();

        Debug.Log("Camera view: " + currentView);
    }

    private void InitializeFreeViewFromCurrentCamera()
    {
        if (satellite == null || xrOrigin == null)
            return;

        Vector3 offset = xrOrigin.position - satellite.position;

        if (offset.sqrMagnitude < 0.0001f)
            offset = Vector3.forward * 3f;

        freeDistance = Mathf.Clamp(
            offset.magnitude,
            minFreeDistance,
            maxFreeDistance
        );

        Vector3 direction = offset.normalized;
        freeYaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        freePitch = Mathf.Asin(
            Mathf.Clamp(direction.y, -1f, 1f)
        ) * Mathf.Rad2Deg;
    }

    private Vector3 GetFreeDirection()
    {
        float yawRadians = freeYaw * Mathf.Deg2Rad;
        float pitchRadians = freePitch * Mathf.Deg2Rad;

        return new Vector3(
            Mathf.Cos(pitchRadians) * Mathf.Sin(yawRadians),
            Mathf.Sin(pitchRadians),
            Mathf.Cos(pitchRadians) * Mathf.Cos(yawRadians)
        ).normalized;
    }

    private void SetZoomScale(float newZoomScale)
    {
        if (currentView == View.Sun) return;

        zoomScale = Mathf.Clamp(
            newZoomScale,
            minZoomScale,
            maxZoomScale
        );
    }

    private void UpdateViewLabel()
    {
        if (viewLabel == null)
            return;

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
            case View.SolarPanels:
                viewName = "Solar Panels";
                break;
            default:
                viewName = "Free";
                break;
        }

        viewLabel.text =
            viewName + " View (" + ((int)currentView + 1) + "/5)";
    }

    void LateUpdate()
    {
        // Sun view is driven by the shared desktop/VR Sun component when available.
        if (currentView == View.Sun && EOSATNoorSunView.Handles(this)) return;

        if (satellite == null || earth == null || xrOrigin == null)
            return;

        Vector3 radial = satellite.position - earth.position;

        if (radial.sqrMagnitude < 0.0001f)
            return;

        radial.Normalize();

        Vector3 orbitalTangent = Vector3.Cross(Vector3.up, radial);

        if (orbitalTangent.sqrMagnitude < 0.0001f)
            orbitalTangent = Vector3.Cross(Vector3.forward, radial);

        if (orbitalTangent.sqrMagnitude < 0.0001f)
            orbitalTangent = Vector3.Cross(Vector3.right, radial);

        orbitalTangent.Normalize();

        float viewDistance;

        if (currentView == View.Free)
        {
            viewDistance = freeDistance;
        }
        else if (currentView == View.Payload ||
                 currentView == View.SolarPanels)
        {
            viewDistance = spacecraftViewDistance * zoomScale;
        }
        else
        {
            viewDistance = currentView == View.Sun ? SunViewDistance : earthViewDistance * zoomScale;
        }

        Vector3 targetPosition;
        Vector3 viewUp;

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
            {
                Vector3 sunDirection =
                    telemetryReceiver != null
                        ? telemetryReceiver.SunDirection
                        : Vector3.zero;

                if (sunDirection.sqrMagnitude < 0.0001f)
                    sunDirection = radial;

                Vector3 sunViewDirection = GetOutwardViewDirection(
                    radial,
                    -sunDirection,
                    1f,
                    orbitalTangent
                );

                targetPosition =
                    satellite.position + sunViewDirection * viewDistance;

                viewUp = Vector3.up;
                break;
            }

            case View.Payload:
            {
                Vector3 payloadViewDirection = GetOutwardViewDirection(
                    radial,
                    satellite.forward,
                    0.35f,
                    orbitalTangent
                );

                targetPosition =
                    satellite.position + payloadViewDirection * viewDistance;

                viewUp = satellite.up;
                break;
            }

            case View.SolarPanels:
            {
                Vector3 panelViewDirection = GetOutwardViewDirection(
                    radial,
                    satellite.up,
                    0.8f,
                    orbitalTangent
                );

                targetPosition =
                    satellite.position + panelViewDirection * viewDistance;

                viewUp = satellite.forward;
                break;
            }

            default: // Free view
                targetPosition =
                    satellite.position + GetFreeDirection() * freeDistance;

                viewUp = Vector3.up;
                break;
        }

        targetPosition = KeepOutsideSatellite(targetPosition);
        targetPosition = KeepOutsideEarth(targetPosition, radial);

        // targetPosition is the desired position of the actual headset camera.
        // The XR Origin can be offset from that camera by Camera Offset and tracking.
        Transform viewCamera = xrOrigin.GetComponentInChildren<Camera>()?.transform;
        Vector3 cameraLocalOffset = viewCamera != null
            ? xrOrigin.InverseTransformPoint(viewCamera.position)
            : Vector3.zero;

        Vector3 lookDirection = satellite.position - targetPosition;
        if (lookDirection.sqrMagnitude < 0.0001f)
            return;

        viewUp = Vector3.ProjectOnPlane(viewUp, lookDirection);
        if (viewUp.sqrMagnitude < 0.0001f)
            viewUp = Vector3.ProjectOnPlane(Vector3.up, lookDirection);
        if (viewUp.sqrMagnitude < 0.0001f)
            viewUp = Vector3.ProjectOnPlane(orbitalTangent, lookDirection);

        Quaternion targetRotation = Quaternion.LookRotation(
            lookDirection,
            viewUp.normalized
        );

        float blend = 1f - Mathf.Exp(-smoothSpeed * Time.deltaTime);
        Quaternion smoothedRotation = Quaternion.Slerp(
            xrOrigin.rotation,
            targetRotation,
            blend
        );

        // Move the XR Origin so its tracked camera, not the rig root, reaches
        // the requested view position. This applies to every preset view.
        Vector3 targetOriginPosition =
            targetPosition - smoothedRotation * cameraLocalOffset;

        Vector3 smoothedPosition = Vector3.Lerp(
            xrOrigin.position,
            targetOriginPosition,
            blend
        );

        xrOrigin.SetPositionAndRotation(smoothedPosition, smoothedRotation);

        if (currentView == View.Free)
        {
            freeDistance = Mathf.Clamp(
                Vector3.Distance(targetPosition, satellite.position),
                minFreeDistance,
                maxFreeDistance
            );
        }
    }

    private Vector3 GetOutwardViewDirection(
        Vector3 radial,
        Vector3 preferredSide,
        float sideWeight,
        Vector3 fallbackSide
    )
    {
        Vector3 side = Vector3.ProjectOnPlane(preferredSide, radial);

        if (side.sqrMagnitude < 0.0001f)
            side = Vector3.ProjectOnPlane(fallbackSide, radial);

        if (side.sqrMagnitude < 0.0001f)
            side = Vector3.Cross(Vector3.forward, radial);

        side.Normalize();

        return (radial + side * sideWeight).normalized;
    }

    private Vector3 KeepOutsideSatellite(Vector3 cameraPosition)
    {
        Vector3 offset = cameraPosition - satellite.position;

        if (offset.sqrMagnitude < 0.0001f)
            offset = satellite.forward;

        Vector3 direction = offset.normalized;
        float minimumDistance =
            GetSatelliteExtentAlong(direction) + spacecraftClearance;

        if (offset.magnitude < minimumDistance)
            return satellite.position + direction * minimumDistance;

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

            maximumProjection = Mathf.Max(maximumProjection, projection);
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
            return earthRadiusFallback;

        Vector3 extents = earthRenderer.bounds.extents;

        return Mathf.Max(extents.x, extents.y, extents.z);
    }
}
