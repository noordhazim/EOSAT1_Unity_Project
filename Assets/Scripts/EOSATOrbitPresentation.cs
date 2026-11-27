using UnityEngine;

// Display-only orbit and VR clearance. Installed automatically by EOSATUnifiedReplay.
// Never changes the telemetry, tracked camera local pose, UI layout or input bindings.
[DefaultExecutionOrder(32000)]
[DisallowMultipleComponent]
public sealed class EOSATOrbitPresentation : MonoBehaviour
{
    public const float AltitudeExaggeration = 5f;
    private const float SurfaceMargin = .25f;
    private const float HudMargin = .18f;
    private EOSATUnifiedReplay replay;
    private Renderer[] earthShells;
    private Renderer[] spacecraftMeshes;
    private Transform xrOrigin;
    private Camera xrCamera;
    private RectTransform vrHud;
    private readonly Vector3[] corners = new Vector3[4];
    private float nextRigSearch;

    [Header("Runtime display diagnostics")]
    [SerializeField] private float visualEarthSurfaceRadius;
    [SerializeField] private float minimumDisplayAltitude;
    [SerializeField] private float lastHudClearanceCorrection;
    public float SurfaceRadius => visualEarthSurfaceRadius;
    public float MinimumDisplayAltitude => minimumDisplayAltitude;
    public int ClearanceRevision { get; private set; }

    public void Initialize(EOSATUnifiedReplay source)
    {
        replay = source;
        var shells = new System.Collections.Generic.List<Renderer>();
        if (source.earth != null)
        {
            Renderer core = source.earth.GetComponent<Renderer>();
            if (core != null) shells.Add(core);
        }
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t == null || (t.name != "Earth_Clouds" && t.name != "Earth_Atmosphere" && t.name != "NASA_Earth_Glow")) continue;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                if (r != null && !shells.Contains(r)) shells.Add(r);
        }
        earthShells = shells.ToArray();
        spacecraftMeshes = source.satellite != null ? source.satellite.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
        RefreshClearance();
        FindRig();
    }

    private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

    private static bool IsGeometry(Renderer r)
    {
        return r != null && r.enabled && r.gameObject.activeInHierarchy &&
            (r is MeshRenderer || r is SkinnedMeshRenderer);
    }

    // For a spherical globe, the largest world-space AABB extent is its outer radius.
    // Include active cloud/atmosphere shells and a margin, not the old core-only radius.
    public void RefreshClearance()
    {
        if (replay == null) return;
        float baseRadius = Mathf.Max(.01f, replay.visualEarthRadius);
        visualEarthSurfaceRadius = baseRadius;
        if (replay.earth != null && earthShells != null)
        {
            Vector3 center = replay.earth.position;
            foreach (Renderer r in earthShells)
            {
                if (!IsGeometry(r)) continue;
                Bounds b = r.bounds;
                float radius = (b.center - center).magnitude + Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z));
                if (IsFinite(radius)) visualEarthSurfaceRadius = Mathf.Max(visualEarthSurfaceRadius, radius);
            }
        }
        float reach = 0f;
        if (replay.satellite != null && spacecraftMeshes != null)
        {
            Vector3 center = replay.satellite.position;
            foreach (Renderer r in spacecraftMeshes)
            {
                if (!IsGeometry(r)) continue;
                // Conservative enclosing sphere of the current deployed geometry.
                // A local-space bound avoids inflation from the rotating world AABB.
                Bounds local = r.localBounds;
                Vector3 s = r.transform.lossyScale;
                Vector3 scaled = Vector3.Scale(local.extents, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                float radius = (r.transform.TransformPoint(local.center) - center).magnitude + scaled.magnitude;
                // World AABB is a second conservative bound, including any imported shear.
                Bounds world = r.bounds;
                radius = Mathf.Max(radius, (world.center - center).magnitude + world.extents.magnitude);
                if (IsFinite(radius)) reach = Mathf.Max(reach, radius);
            }
        }
        float required = Mathf.Max(0f, visualEarthSurfaceRadius - baseRadius) + reach + SurfaceMargin;
        // Only grow the floor during replay. Quantization avoids frame-by-frame path redraws.
        if (required > minimumDisplayAltitude)
        {
            minimumDisplayAltitude = Mathf.Ceil((required + .05f) * 4f) / 4f;
            ClearanceRevision++;
        }
    }

    public Vector3 ToVisualRadial(Vector3 physicalRadial)
    {
        float length = physicalRadial.magnitude;
        if (!IsFinite(length) || length < .000001f || replay == null) return physicalRadial;
        float radius = Mathf.Max(.01f, replay.visualEarthRadius);
        float altitude = (length - radius) * AltitudeExaggeration;
        float visualRadius = radius + Mathf.Max(altitude, minimumDisplayAltitude);
        return physicalRadial * (visualRadius / length);
    }

    private void FindRig()
    {
        GameObject root = GameObject.Find("XR Origin (VR)");
        if (root != null) xrOrigin = root.transform;
        else
        {
            FourViewCameraController controller = FindFirstObjectByType<FourViewCameraController>();
            if (controller != null && controller.xrOrigin != null) xrOrigin = controller.xrOrigin;
        }
        if (xrOrigin == null) return;
        xrCamera = null;
        foreach (Camera camera in xrOrigin.GetComponentsInChildren<Camera>(true))
        {
            if (camera == null || !camera.isActiveAndEnabled) continue;
            if (xrCamera == null || camera.CompareTag("MainCamera")) xrCamera = camera;
            if (camera.CompareTag("MainCamera")) break;
        }
        vrHud = null;
        foreach (Canvas canvas in xrOrigin.GetComponentsInChildren<Canvas>(true))
        {
            if (canvas.name == "SatelliteUI_VR" && canvas.renderMode == RenderMode.WorldSpace)
            {
                vrHud = canvas.transform as RectTransform;
                break;
            }
        }
    }

    private void LateUpdate()
    {
        lastHudClearanceCorrection = 0f;
        if (replay == null || !replay.isActiveAndEnabled || !replay.HasFrame || replay.earth == null) return;
        if ((xrOrigin == null || xrCamera == null || vrHud == null || !xrCamera.isActiveAndEnabled) && Time.unscaledTime >= nextRigSearch)
        {
            nextRigSearch = Time.unscaledTime + .75f;
            FindRig();
        }
        if (xrOrigin == null || xrCamera == null || !xrCamera.isActiveAndEnabled) return;
        Vector3 center = replay.earth.position;
        Vector3 cameraOffset = xrCamera.transform.position - center;
        Vector3 outward = cameraOffset.sqrMagnitude > .000001f ? cameraOffset.normalized : Vector3.up;
        // Keep the tracked camera and every HUD corner on the same exterior side
        // of a tangent plane to Earth. This prevents globe/HUD intersection and
        // occlusion along eye-to-HUD rays, including when zooming or turning.
        float plane = visualEarthSurfaceRadius + HudMargin;
        float correction = plane + Mathf.Max(.05f, xrCamera.nearClipPlane) - Vector3.Dot(cameraOffset, outward);
        if (vrHud != null && vrHud.gameObject.activeInHierarchy)
        {
            vrHud.GetWorldCorners(corners);
            foreach (Vector3 corner in corners)
                correction = Mathf.Max(correction, plane - Vector3.Dot(corner - center, outward));
        }
        if (correction > .0001f && IsFinite(correction))
        {
            // Move only the rig, not its camera or HUD independently: controller
            // rays, event camera, local head pose and canvas geometry stay intact.
            xrOrigin.position += outward * correction;
            lastHudClearanceCorrection = correction;
        }
    }
}
