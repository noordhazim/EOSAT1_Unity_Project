using UnityEngine;
using UnityEngine.Rendering;

// Additive camera-position refinement for OfficialSample and OfficialLive.
// Keeps FourViewCameraController and all the existing UI button callbacks.
// The original controller remains present and responds to ShowEarth/Sun/etc.;
// only its frame-by-frame camera movement is disabled in official mode.
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
[DefaultExecutionOrder(350)]
public class EOSATClientCameraRefinement : MonoBehaviour
{
    [Header("Auto-linked scene references")]
    public FourViewCameraController views;
    public EOSATOfficialVRBridge bridge;
    public Transform satellite;
    public Transform earth;
    public Transform sun;

    [Header("Body axes: Unity +Y = client +Z nadir")]
    public Vector3 nadirAxisInUnityBody = Vector3.up;
    public Vector3 cameraTopAxisInUnityBody = Vector3.forward;

    [Header("Payload: exterior view, Earth behind satellite")]
    [Range(1.5f, 8f)] public float bodyRadiiFromCamera = 3.2f;
    [Range(-1f, 1f)] public float alongTrackOffset = 0.15f;
    [Range(20f, 90f)] public float payloadFov = 46f;

    [Header("Nadir and Sun cameras")]
    public float nadirDeckCameraOffset = 0.14f;
    public float sunCameraDistance = 0.28f;
    [Range(20f, 90f)] public float pointOfViewFov = 60f;

    [Header("Solar wing POV")]
    public Transform solarPanelFaceOverride;
    public Vector3 fallbackPanelFaceNormal = Vector3.up;
    public bool flipSolarPanelNormal;
    public float wingFaceCameraOffset = 0.12f;

    [Header("Sun obstruction")]
    public bool fadeEarthToTenPercent = true;
    [Range(0.01f, 1f)] public float earthOpacity = 0.1f;

    private Camera viewCamera;
    private bool activeOfficial;
    private bool wasOldControllerEnabled;
    private bool oldFollowWasEnabled;
    private OrbitFollowCamera oldFollow;
    private Transform panelMesh;
    private Mesh panelGeometry;
    private int thinAxis = 2;
    private int normalSign = 1;
    private bool normalChosen;
    private float radiusEarth = 5f;
    private float satelliteExtent = 0.16f;
    private Renderer[] earthRends;
    private Material[][] earthBase;
    private Material[][] earthGhost;
    private bool ghostActive;
    private GameObject clouds;
    private bool cloudsWasActive;
    private float baseFov;
    private GameObject oversizedGlow;
    private bool oversizedGlowWasActive;

    void Start()
    {
        viewCamera = GetComponent<Camera>();
        if (views == null) views = GetComponent<FourViewCameraController>();
        if (bridge == null) bridge = FindFirstObjectByType<EOSATOfficialVRBridge>();
        if (satellite == null && bridge != null) satellite = bridge.satellite;
        if (earth == null && bridge != null) earth = bridge.earth;
        if (sun == null && bridge != null) sun = bridge.sunObject;
        if (satellite == null || earth == null || views == null || bridge == null)
        {
            Debug.LogWarning("EOSAT camera refinement: assign Main Camera, spacecraft, Earth and bridge.");
            enabled = false;
            return;
        }
        baseFov = viewCamera.fieldOfView;
        Bounds b;
        if (GetSpacecraftBounds(out b)) satelliteExtent = Mathf.Max(.08f, b.extents.magnitude);
        Renderer sphere = earth.GetComponent<Renderer>();
        if (sphere == null) sphere = earth.GetComponentInChildren<Renderer>();
        if (sphere != null) radiusEarth = Mathf.Max(sphere.bounds.extents.x, Mathf.Max(sphere.bounds.extents.y, sphere.bounds.extents.z));
        FindPanelMesh();
        SetupGhostEarth();
        oldFollow = GetComponent<OrbitFollowCamera>();
        activeOfficial = bridge.IsOfficial;
        if (activeOfficial) TakeOverOriginalCamera();
    }

    void Update()
    {
        if (bridge == null || views == null) return;
        if (activeOfficial != bridge.IsOfficial)
        {
            activeOfficial = bridge.IsOfficial;
            if (activeOfficial) TakeOverOriginalCamera();
            else ReleaseOriginalCamera();
        }
    }

    void LateUpdate()
    {
        if (!activeOfficial || !bridge.HasFrame || satellite == null || earth == null) return;
        // Lock the camera to the interpolated spacecraft each frame; damping
        // caused visible trailing/misalignment at 20x/40x.
        Vector3 outward = (satellite.position - earth.position).normalized;
        if (outward.sqrMagnitude < .001f) outward = Vector3.up;
        Vector3 nadir = satellite.TransformDirection(nadirAxisInUnityBody.normalized);
        Vector3 top = satellite.TransformDirection(cameraTopAxisInUnityBody.normalized);
        Vector3 sunDir = bridge.SunDirection.sqrMagnitude > .001f ? bridge.SunDirection.normalized : outward;
        Vector3 target = satellite.position;
        Vector3 aim = -outward;
        float newFov = pointOfViewFov;
        switch (views.CurrentView)
        {
            case FourViewCameraController.View.Earth:
                // Operator-stabilized Earth view: always point to Earth's center.
                // This is a visualization mode, NOT the spacecraft's physical
                // imager boresight during the early tumbling phase. The body
                // orientation still follows the real simulator quaternion.
                target = satellite.position + outward * Mathf.Max(.05f, nadirDeckCameraOffset);
                target = AboveEarth(target, outward);
                aim = (earth.position - target).normalized;
                break;

            case FourViewCameraController.View.Sun:
                aim = sunDir;
                target = satellite.position + outward * Mathf.Max(.08f, sunCameraDistance);
                target = AboveEarth(target, outward);
                break;

            case FourViewCameraController.View.Payload:
                // Camera sits outward from Earth so Earth appears behind the body.
                float dist = Mathf.Clamp(satelliteExtent * bodyRadiiFromCamera, .48f, 1.75f);
                Vector3 flight = satellite.TransformDirection(Vector3.right);
                target = satellite.position + outward * dist + flight * (alongTrackOffset * dist);
                aim = satellite.position - target;
                newFov = payloadFov;
                break;

            case FourViewCameraController.View.SolarPanels:
                if (panelMesh == null) FindPanelMesh();
                if (panelMesh != null && panelGeometry != null)
                {
                    Vector3 localNormal = thinAxis == 0 ? Vector3.right :
                                          thinAxis == 1 ? Vector3.up : Vector3.forward;
                    Vector3 normal = panelMesh.TransformDirection(localNormal).normalized;
                    if (!normalChosen)
                    {
                        normalSign = Vector3.Dot(normal, sunDir) >= 0f ? 1 : -1;
                        normalChosen = true;
                    }
                    aim = normal * normalSign * (flipSolarPanelNormal ? -1f : 1f);
                    Vector3 faceCenter = panelMesh.TransformPoint(panelGeometry.bounds.center);
                    target = faceCenter + aim * Mathf.Max(.03f, wingFaceCameraOffset);
                }
                else
                {
                    Transform local = solarPanelFaceOverride != null ? solarPanelFaceOverride : satellite;
                    aim = local.TransformDirection(fallbackPanelFaceNormal.normalized) *
                          (flipSolarPanelNormal ? -1f : 1f);
                    target = local.position + aim * wingFaceCameraOffset;
                }
                target = AboveEarth(target, outward);
                break;
        }

        if (aim.sqrMagnitude < 0.0001f) return;
        aim.Normalize();
        Vector3 up = Vector3.ProjectOnPlane(top, aim);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(satellite.right, aim);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(Vector3.up, aim);
        if (up.sqrMagnitude < .0001f) up = Vector3.ProjectOnPlane(Vector3.right, aim);
        transform.SetPositionAndRotation(target, Quaternion.LookRotation(aim, up.normalized));
        viewCamera.fieldOfView = newFov;
        viewCamera.nearClipPlane = .015f;
        bool obstructed = views.CurrentView == FourViewCameraController.View.Sun &&
                          fadeEarthToTenPercent && RayHitsEarth(target, aim);
        SetGhost(obstructed);
    }

    private void TakeOverOriginalCamera()
    {
        if (views != null)
        {
            wasOldControllerEnabled = views.enabled;
            views.enabled = false; // public UI methods still work on disabled components
        }
        if (oldFollow != null)
        {
            oldFollowWasEnabled = oldFollow.enabled;
            oldFollow.enabled = false;
        }
        // The original controller restores NASA_Earth_Glow when disabled.
        // Suppress that oversized legacy effect during official camera playback.
        oversizedGlow = GameObject.Find("NASA_Earth_Glow");
        if (oversizedGlow != null)
        {
            oversizedGlowWasActive = oversizedGlow.activeSelf;
            oversizedGlow.SetActive(false);
        }
        viewCamera.enabled = true;
    }

    private void ReleaseOriginalCamera()
    {
        SetGhost(false);
        if (views != null) views.enabled = wasOldControllerEnabled;
        if (oldFollow != null) oldFollow.enabled = oldFollowWasEnabled;
        if (viewCamera != null) viewCamera.fieldOfView = baseFov;
        if (oversizedGlow != null) oversizedGlow.SetActive(oversizedGlowWasActive);
    }

    private bool GetSpacecraftBounds(out Bounds bounds)
    {
        bounds = new Bounds(satellite.position, Vector3.zero);
        bool found = false;
        foreach (Renderer r in satellite.GetComponentsInChildren<Renderer>(true))
        {
            if (r is LineRenderer || !r.enabled) continue;
            if (!found) { bounds = r.bounds; found = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return found;
    }

    private void FindPanelMesh()
    {
        panelMesh = null;
        panelGeometry = null;
        Transform root = solarPanelFaceOverride;
        if (root == null)
        {
            SolarPanelController panel = FindFirstObjectByType<SolarPanelController>();
            if (panel != null) root = panel.leftHinge != null ? panel.leftHinge : panel.rightHinge;
        }
        if (root == null) return;
        float best = float.NegativeInfinity;
        foreach (MeshFilter f in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null) continue;
            Vector3 e = f.sharedMesh.bounds.extents;
            float[] dims = { Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z) };
            int thin = dims[0] <= dims[1] && dims[0] <= dims[2] ? 0 : dims[1] <= dims[2] ? 1 : 2;
            float thickness = Mathf.Max(.0001f, dims[thin]);
            float score = (dims[(thin+1)%3] * dims[(thin+2)%3]) / thickness;
            string lower = f.name.ToLowerInvariant();
            if (lower.Contains("panel") || lower.Contains("solar") || lower.Contains("wing")) score *= 3f;
            if (score <= best) continue;
            best = score;
            thinAxis = thin;
            panelMesh = f.transform;
            panelGeometry = f.sharedMesh;
        }
        normalChosen = false;
    }

    private Vector3 AboveEarth(Vector3 point, Vector3 outward)
    {
        Vector3 fromEarth = point - earth.position;
        float nearest = radiusEarth + .04f;
        if (fromEarth.sqrMagnitude < nearest * nearest)
            return earth.position + (fromEarth.sqrMagnitude > .0001f ? fromEarth.normalized : outward) * nearest;
        return point;
    }

    private bool RayHitsEarth(Vector3 origin, Vector3 direction)
    {
        Vector3 o = origin - earth.position;
        float b = Vector3.Dot(o, direction);
        float det = b*b - (o.sqrMagnitude - radiusEarth*radiusEarth);
        if (det < 0f) return false;
        float far = -b + Mathf.Sqrt(det);
        return far > 0f;
    }

    private void SetupGhostEarth()
    {
        earthRends = earth.GetComponentsInChildren<Renderer>(true);
        earthBase = new Material[earthRends.Length][];
        earthGhost = new Material[earthRends.Length][];
        Shader transparentShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (transparentShader != null)
        for (int i = 0; i < earthRends.Length; i++)
        {
            earthBase[i] = earthRends[i].sharedMaterials;
            earthGhost[i] = new Material[earthBase[i].Length];
            for (int j = 0; j < earthBase[i].Length; j++)
            {
                Material src = earthBase[i][j];
                if (src == null) continue;
                Material m = new Material(transparentShader) { name = "EOSAT Runtime Transparent Earth" };
                Texture tx = null;
                foreach (string prop in new[] { "_DayMap", "DayMap", "_BaseMap", "_MainTex" })
                    if (src.HasProperty(prop) && (tx = src.GetTexture(prop)) != null) break;
                if (tx != null) m.SetTexture("_BaseMap", tx);
                m.SetFloat("_Surface", 1f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetColor("_BaseColor", new Color(1f,1f,1f,earthOpacity));
                earthGhost[i][j] = m;
            }
        }
        clouds = GameObject.Find("Earth_Clouds");
        if (clouds != null) cloudsWasActive = clouds.activeSelf;
    }

    private void SetGhost(bool enable)
    {
        if (ghostActive == enable || earthRends == null || earthBase == null) return;
        for (int i = 0; i < earthRends.Length; i++)
        {
            if (earthBase[i] == null || earthGhost[i] == null) continue;
            bool fullGhost = true;
            foreach (Material m in earthGhost[i]) if (m == null) fullGhost = false;
            if (enable && fullGhost) earthRends[i].sharedMaterials = earthGhost[i];
            else earthRends[i].sharedMaterials = earthBase[i];
        }
        if (clouds != null) clouds.SetActive(enable ? false : cloudsWasActive);
        ghostActive = enable;
    }

    void OnDisable()
    {
        if (activeOfficial) ReleaseOriginalCamera();
    }

    void OnDestroy()
    {
        SetGhost(false);
        if (earthGhost == null) return;
        foreach (Material[] arr in earthGhost)
            if (arr != null) foreach (Material m in arr) if (m != null) Destroy(m);
    }
}
