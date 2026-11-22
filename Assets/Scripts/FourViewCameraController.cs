using UnityEngine;
using UnityEngine.Rendering;
using TMPro;

// Earth and Sun target tracking; Payload is an external beauty view;
// Solar Panels is a camera on the actual panel face, following CSV attitude.
public class FourViewCameraController : MonoBehaviour
{
    public enum View { Earth, Sun, Payload, SolarPanels }

    [Header("Objects")]
    public Transform satellite;
    public Transform earth;
    public TelemetryReceiver telemetryReceiver;
    [Header("Official client source (optional)")]
    public EOSATOfficialVRBridge officialVR;
    public Vector3 officialNadirCameraLocalAxis = Vector3.up;
    [Header("Sun Object")]
    public Transform sun;
    public bool alignSunVisualWithCSV = true;
    public float sunVisualDistance = 35f;
    [Header("View Label")]
    public TMP_Text viewLabel;

    [Header("Existing Earth View Settings")]
    public float earthViewDistance = 1.5f;
    public float earthViewHeight = 0.6f;
    public float trailingDistance = 0.8f;
    [Header("Existing Spacecraft View Settings")]
    public float spacecraftViewDistance = 0.4f;
    public float spacecraftClearance = 0.12f;
    [Header("Earth Clearance")]
    public float earthRadiusFallback = 5f;
    public float earthClearance = 0.06f;
    [Header("Movement")]
    public float smoothSpeed = 9f;
    public bool snapImmediatelyWhenChangingView = true;
    [Header("Zoom")]
    public float zoomStep = 0.1f;
    public float minZoomScale = 0.5f;
    public float maxZoomScale = 3f;

    [Header("Payload external view - satellite in front of Earth")]
    public Vector3 payloadLocalDirection = Vector3.forward;
    public float payloadDistance = 1.3f;
    public float payloadEarthBias = 0.8f;

    [Header("Solar panel POV")]
    public Transform solarPanelFace; // Optional override; script automatically finds panel mesh.
    public Vector3 panelFacingAxis = Vector3.up; // Fallback if mesh has no MeshFilter.
    public Vector3 spacecraftLocalUp = Vector3.up;
    public bool flipPanelViewDirection = false;
    public float solarPanelCameraClearance = 0.22f;

    [Header("Sun View obstruction")]
    public bool fadeEarthWhenBlockingSun = true;
    [Range(0.01f, 1f)] public float obstructingEarthOpacity = 0.10f;
    public bool disableOldOversizedEarthGlow = true;

    public View CurrentView { get; private set; } = View.Earth;
    private float zoom = 1f;
    private bool snapNextView = true;
    private Renderer panelRenderer;
    private int panelThinAxis = -1;
    private int panelSign = 1;
    private bool panelSignSet;
    private GameObject oldGlow;
    private bool oldGlowWasActive;
    private GameObject clouds;
    private bool cloudsInitiallyActive;
    private Renderer[] earthRenderers;
    private Material[][] normalMaterials;
    private Material[][] transparentMaterials;
    private bool earthTransparent;

    private void Start()
    {
        if (sun == null)
        {
            GameObject found = GameObject.Find("Sun");
            if (found != null) sun = found.transform;
        }
        if (telemetryReceiver == null) telemetryReceiver = FindFirstObjectByType<TelemetryReceiver>();
        if (officialVR == null) officialVR = FindFirstObjectByType<EOSATOfficialVRBridge>();
        if (disableOldOversizedEarthGlow)
        {
            oldGlow = GameObject.Find("NASA_Earth_Glow");
            if (oldGlow != null)
            {
                oldGlowWasActive = oldGlow.activeSelf;
                oldGlow.SetActive(false); // Runtime only; doesn't modify the scene asset.
            }
        }
        clouds = GameObject.Find("Earth_Clouds");
        if (clouds != null) cloudsInitiallyActive = clouds.activeSelf;
        Camera c = GetComponent<Camera>();
        if (c != null) c.nearClipPlane = Mathf.Min(c.nearClipPlane, 0.05f);
        FindSolarPanelMesh();
        CacheGhostEarth();
        UpdateLabel();
    }

    private void Update()
    {
        float scroll = Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
            zoom = Mathf.Clamp(zoom - scroll * zoomStep, minZoomScale, maxZoomScale);
    }

    public void NextView() => SetView((View)(((int)CurrentView + 1) % 4));
    public void ShowEarth() => SetView(View.Earth);
    public void ShowSun() => SetView(View.Sun);
    public void ShowPayload() => SetView(View.Payload);
    public void ShowSolarPanels() => SetView(View.SolarPanels);
    public void ZoomIn() => zoom = Mathf.Clamp(zoom - zoomStep, minZoomScale, maxZoomScale);
    public void ZoomOut() => zoom = Mathf.Clamp(zoom + zoomStep, minZoomScale, maxZoomScale);

    private void SetView(View value)
    {
        if (CurrentView != value) snapNextView = snapImmediatelyWhenChangingView;
        CurrentView = value;
        if (value != View.Sun) SetEarthGhost(false);
        UpdateLabel();
    }

    private void UpdateLabel()
    {
        if (viewLabel != null)
            viewLabel.text = CurrentView + " View (" + ((int)CurrentView + 1) + "/4)";
    }

    private void LateUpdate()
    {
        if (satellite == null || earth == null) return;
        Vector3 radial = satellite.position - earth.position;
        radial = radial.sqrMagnitude > 0.0001f ? radial.normalized : Vector3.up;
        Vector3 sunDirection = GetSunDirection(radial);

        // The decorative Sun stays aligned with the simulated Sun direction.
        if (sun != null && alignSunVisualWithCSV &&
            ((officialVR != null && officialVR.IsOfficial && officialVR.HasFrame) ||
             (telemetryReceiver != null && telemetryReceiver.SunDirection.sqrMagnitude > .0001f)))
            sun.position = satellite.position + sunDirection * Mathf.Clamp(sunVisualDistance, 15f, 50f);

        Vector3 target;
        Vector3 forward;
        Vector3 up = satellite.TransformDirection(spacecraftLocalUp.sqrMagnitude > 0.001f
            ? spacecraftLocalUp.normalized : Vector3.up);
        switch (CurrentView)
        {
            case View.Earth:
                // View from just below the spacecraft, tracking the center of Earth.
                if (officialVR != null && officialVR.IsOfficial)
                {
                    // The client defines the nadir camera on the +Z body deck.
                    // With Unity body-axis swap (x,z,y), +Z is local +Y.
                    Vector3 nadir = satellite.TransformDirection(officialNadirCameraLocalAxis.normalized);
                    target = satellite.position + nadir * Mathf.Max(.12f, spacecraftViewDistance * zoom);
                    target = KeepOutsideEarth(target, radial);
                    forward = nadir;
                }
                else
                {
                    target = satellite.position - radial * 0.17f;
                    target = KeepOutsideEarth(target, radial);
                    forward = (earth.position - target).normalized;
                }
                break;

            case View.Sun:
                forward = sunDirection;
                target = satellite.position + forward * Mathf.Max(.12f, spacecraftViewDistance * zoom);
                target = KeepOutsideSatellite(target);
                target = KeepOutsideEarth(target, radial);
                break;

            case View.Payload:
                // Exterior body view, with Earth behind the spacecraft (reference style).
                Vector3 face = satellite.TransformDirection(payloadLocalDirection.sqrMagnitude > .001f
                    ? payloadLocalDirection.normalized : Vector3.forward);
                Vector3 offset = (radial * Mathf.Max(.25f, payloadEarthBias) + face * .25f).normalized;
                target = satellite.position + offset * Mathf.Max(.24f, payloadDistance * .55f * zoom);
                target = KeepOutsideSatellite(target);
                target = KeepOutsideEarth(target, radial);
                forward = (satellite.position - target).normalized;
                break;

            default:
                // The solar panel's real mesh surface (not merely satellite.up).
                if (panelRenderer == null) FindSolarPanelMesh();
                forward = GetSolarPanelNormal(sunDirection);
                Vector3 location = panelRenderer != null ? panelRenderer.bounds.center :
                    solarPanelFace != null ? solarPanelFace.position : satellite.position;
                float halfThickness = .03f;
                if (panelRenderer != null)
                {
                    Bounds b = panelRenderer.bounds;
                    halfThickness = Mathf.Abs(forward.x) * b.extents.x +
                                    Mathf.Abs(forward.y) * b.extents.y +
                                    Mathf.Abs(forward.z) * b.extents.z;
                }
                target = location + forward * (halfThickness + Mathf.Max(.07f, solarPanelCameraClearance * zoom));
                // Intentionally do NOT push this camera out of the entire satellite bounds.
                // That would turn a panel-mounted point of view into an unrelated orbital view.
                target = KeepOutsideEarth(target, radial);
                break;
        }

        float blend = snapNextView ? 1f : 1f - Mathf.Exp(-Mathf.Max(.5f, smoothSpeed) * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, target, blend);
        snapNextView = false;
        if (CurrentView == View.Earth && !(officialVR != null && officialVR.IsOfficial))
            forward = (earth.position - transform.position).normalized;
        if (CurrentView == View.Payload) forward = (satellite.position - transform.position).normalized;
        if (forward.sqrMagnitude < 1e-6f) return;
        forward.Normalize();
        up = Vector3.ProjectOnPlane(up, forward);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(satellite.right, forward);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(Vector3.up, forward);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(Vector3.right, forward);
        Quaternion aim = Quaternion.LookRotation(forward, up.normalized);
        transform.rotation = Quaternion.Slerp(transform.rotation, aim, blend);

        bool obstructed = CurrentView == View.Sun && fadeEarthWhenBlockingSun &&
                          IsEarthBlockingSun(transform.position, sunDirection);
        SetEarthGhost(obstructed);
    }

    private Vector3 GetSunDirection(Vector3 fallback)
    {
        if (officialVR != null && officialVR.IsOfficial && officialVR.HasFrame &&
            officialVR.SunDirection.sqrMagnitude > .0001f)
            return officialVR.SunDirection.normalized;
        if (telemetryReceiver != null && telemetryReceiver.SunDirection.sqrMagnitude > .0001f)
            return telemetryReceiver.SunDirection.normalized;
        if (sun != null && (sun.position - satellite.position).sqrMagnitude > .0001f)
            return (sun.position - satellite.position).normalized;
        return fallback;
    }

    private void FindSolarPanelMesh()
    {
        if (solarPanelFace == null)
        {
            SolarPanelController panel = FindFirstObjectByType<SolarPanelController>();
            if (panel != null) solarPanelFace = panel.leftHinge != null ? panel.leftHinge : panel.rightHinge;
        }
        if (solarPanelFace == null) return;
        float bestScore = -1f;
        foreach (MeshFilter mesh in solarPanelFace.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mesh.sharedMesh == null) continue;
            Vector3 ext = mesh.sharedMesh.bounds.extents;
            float x = Mathf.Max(.0001f, ext.x), y = Mathf.Max(.0001f, ext.y), z = Mathf.Max(.0001f, ext.z);
            float min = Mathf.Min(x, Mathf.Min(y, z));
            float flatness = Mathf.Max(x, Mathf.Max(y, z)) / min;
            float area = x * y * z / min;
            float score = flatness * Mathf.Sqrt(area);
            string name = mesh.name.ToLowerInvariant();
            if (name.Contains("solar") || name.Contains("panel") || name.Contains("wing")) score *= 3f;
            Renderer renderer = mesh.GetComponent<Renderer>();
            if (renderer == null || score <= bestScore) continue;
            bestScore = score;
            panelRenderer = renderer;
            panelThinAxis = x <= y && x <= z ? 0 : y <= z ? 1 : 2;
        }
        panelSignSet = false;
    }

    private Vector3 GetSolarPanelNormal(Vector3 sunDirection)
    {
        if (panelRenderer != null && panelThinAxis >= 0)
        {
            Vector3 localNormal = panelThinAxis == 0 ? Vector3.right :
                                  panelThinAxis == 1 ? Vector3.up : Vector3.forward;
            Vector3 normal = panelRenderer.transform.TransformDirection(localNormal).normalized;
            // Choose the solar-cell-facing side ONCE to avoid sudden flip during an orbit.
            if (!panelSignSet)
            {
                panelSign = Vector3.Dot(normal, sunDirection) >= 0 ? 1 : -1;
                panelSignSet = true;
            }
            return normal * (flipPanelViewDirection ? -panelSign : panelSign);
        }
        Transform origin = solarPanelFace != null ? solarPanelFace : satellite;
        Vector3 fallback = panelFacingAxis.sqrMagnitude < .0001f ? Vector3.up : panelFacingAxis.normalized;
        return origin.TransformDirection(flipPanelViewDirection ? -fallback : fallback).normalized;
    }

    private float GetEarthRadius()
    {
        Renderer r = earth.GetComponent<Renderer>();
        if (r == null) r = earth.GetComponentInChildren<Renderer>();
        return r != null ? Mathf.Max(r.bounds.extents.x, r.bounds.extents.y, r.bounds.extents.z) : earthRadiusFallback;
    }

    private Vector3 KeepOutsideEarth(Vector3 p, Vector3 radial)
    {
        Vector3 displacement = p - earth.position;
        float minimum = GetEarthRadius() + Mathf.Max(.01f, earthClearance);
        return displacement.magnitude >= minimum ? p :
            earth.position + (displacement.sqrMagnitude < .0001f ? radial : displacement.normalized) * minimum;
    }

    private Vector3 KeepOutsideSatellite(Vector3 position)
    {
        Vector3 displacement = position - satellite.position;
        if (displacement.sqrMagnitude < .0001f) displacement = satellite.forward;
        Vector3 direction = displacement.normalized;
        float extent = Mathf.Max(.05f, spacecraftClearance);
        foreach (Renderer r in satellite.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || r is LineRenderer) continue;
            Bounds b = r.bounds;
            float projection = Vector3.Dot(b.center - satellite.position, direction) +
                Mathf.Abs(direction.x)*b.extents.x + Mathf.Abs(direction.y)*b.extents.y + Mathf.Abs(direction.z)*b.extents.z;
            extent = Mathf.Max(extent, projection + Mathf.Max(.02f, spacecraftClearance));
        }
        return displacement.magnitude < extent ? satellite.position + direction * extent : position;
    }

    private bool IsEarthBlockingSun(Vector3 cameraPosition, Vector3 sunlightDirection)
    {
        Vector3 v = cameraPosition - earth.position;
        float radius = GetEarthRadius();
        float b = Vector3.Dot(v, sunlightDirection.normalized);
        float discriminant = b * b - (v.sqrMagnitude - radius * radius);
        if (discriminant < 0f) return false;
        float near = -b - Mathf.Sqrt(discriminant);
        float far = -b + Mathf.Sqrt(discriminant);
        return far > 0f && (near > 0f || v.sqrMagnitude < radius * radius);
    }

    private void CacheGhostEarth()
    {
        if (earth == null) return;
        earthRenderers = earth.GetComponentsInChildren<Renderer>(true);
        normalMaterials = new Material[earthRenderers.Length][];
        transparentMaterials = new Material[earthRenderers.Length][];
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return;
        for (int i = 0; i < earthRenderers.Length; i++)
        {
            normalMaterials[i] = earthRenderers[i].sharedMaterials;
            transparentMaterials[i] = new Material[normalMaterials[i].Length];
            for (int j = 0; j < normalMaterials[i].Length; j++)
            {
                Material source = normalMaterials[i][j];
                if (source == null) continue;
                Material ghost = new Material(shader) { name = "EOSAT Earth ghost (runtime)" };
                Texture tex = null;
                foreach (string prop in new [] { "_DayMap", "DayMap", "_BaseMap", "_MainTex" })
                    if (source.HasProperty(prop) && (tex = source.GetTexture(prop)) != null) break;
                if (tex != null) ghost.SetTexture("_BaseMap", tex);
                ghost.SetFloat("_Surface", 1f);
                ghost.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                ghost.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                ghost.SetInt("_ZWrite", 0);
                ghost.SetOverrideTag("RenderType", "Transparent");
                ghost.renderQueue = (int)RenderQueue.Transparent;
                ghost.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                Color tint = tex != null ? Color.white : new Color(.055f, .125f, .21f, 1f);
                tint.a = obstructingEarthOpacity;
                ghost.SetColor("_BaseColor", tint);
                transparentMaterials[i][j] = ghost;
            }
        }
    }

    private void SetEarthGhost(bool enable)
    {
        if (earthTransparent == enable || earthRenderers == null || normalMaterials == null) return;
        for (int i = 0; i < earthRenderers.Length; i++)
        {
            if (earthRenderers[i] == null || transparentMaterials[i] == null) continue;
            bool ready = true;
            foreach (Material m in transparentMaterials[i]) if (m == null) ready = false;
            if (enable && ready) earthRenderers[i].sharedMaterials = transparentMaterials[i];
            else earthRenderers[i].sharedMaterials = normalMaterials[i];
        }
        // Clouds are sibling meshes in this project. Hide only while Earth blocks Sun View.
        if (clouds != null) clouds.SetActive(enable ? false : cloudsInitiallyActive);
        earthTransparent = enable;
    }

    private void OnDisable()
    {
        SetEarthGhost(false);
        if (oldGlow != null) oldGlow.SetActive(oldGlowWasActive);
    }
    private void OnDestroy()
    {
        SetEarthGhost(false);
        if (oldGlow != null) oldGlow.SetActive(oldGlowWasActive);
        if (transparentMaterials != null)
            foreach (Material[] materials in transparentMaterials)
                if (materials != null)
                    foreach (Material m in materials) if (m != null) Destroy(m);
    }
}
