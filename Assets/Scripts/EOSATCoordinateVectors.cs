using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit.UI;
using TMPro;

// EOSAT-1: client-defined ECI and body axes, plus Earth and Sun pointing vectors.
// NON-DESTRUCTIVE: visualizes the active replay; never moves satellite, Earth, cameras, or UI.
// Client right-handed ECI -> Unity: (x,z,y). Client body +X=flight, +Y=wings, +Z=nadir.
// Identical Vector Keys in desktop and VR Dashboard tabs; shared vector state.
[DisallowMultipleComponent]
[DefaultExecutionOrder(800)]
public sealed class EOSATCoordinateVectors : MonoBehaviour
{
    [Header("Existing scene objects")]
    public Transform earth;
    public Transform satellite;
    [Tooltip("EOSATUnifiedReplay or EOSATOfficialVRBridge; provides SunDirection.")]
    public MonoBehaviour telemetrySource;

    [Header("Visibility")]
    public bool showEarthEciAxes = true;
    public bool showSpacecraftBodyAxes = true;
    public bool showEarthDirection = true;
    public bool showSunDirection = true;
    [HideInInspector] public bool showLabels = false; // Retain old scene serialization; deliberately ignored.

    [Header("Vector legend — join Noor's existing VR-ready HUD")]
    public bool showLegend = true;
    [Tooltip("Desktop SatelliteUI Canvas. Leave empty to discover by name.")]
    public Canvas existingHudCanvas;
    [Tooltip("World-space SatelliteUI_VR Canvas. Leave empty to discover by name, even if inactive.")]
    public Canvas vrHudCanvas;
    // Retained for backward compatibility with old scene files. No longer used:
    // the key ALWAYS joins the existing HUD Canvas and never follows a camera.
    [HideInInspector] public LegendPlacement legendPlacement = LegendPlacement.Auto;
    public enum LegendPlacement { Auto, DesktopOverlay, HeadsetWorldSpace }

    [Header("Visual sizes (Unity units, NOT telemetry units)")]
    [Range(1.02f, 1.5f)] public float eciAxisEndRadiusMultiplier = 1.15f;
    [Min(.05f)] public float satelliteAxisLength = .38f;
    [Min(.05f)] public float earthVectorLength = .55f;
    [Min(.05f)] public float sunVectorLength = .55f;
    [Range(.003f, .035f)] public float lineWidth = .012f;
    [Range(.1f, .4f)] public float arrowheadLengthRatio = .22f;

    [Header("Diagnostics (read-only in Play Mode)")]
    [SerializeField] private bool validTelemetryFrame;
    [SerializeField] private float nadirToEarthAngleDeg;
    public float NadirToEarthAngleDeg { get { return nadirToEarthAngleDeg; } }

    private const int EciX = 0, EciY = 1, EciZ = 2;
    private const int BodyX = 3, BodyY = 4, BodyZ = 5;
    private const int EarthVector = 6, SunVector = 7;

    private const int PaletteCount = 5;

    private sealed class Arrow
    {
        public GameObject root;
        public LineRenderer line;
        public Transform tip;
    }

    private readonly Arrow[] arrows = new Arrow[8];
    private Mesh coneMesh;
    private Material[] materials;
    private int appliedColorMode = -1;
    private PropertyInfo sunDirectionProperty;
    private PropertyInfo hasFrameProperty;
    private FieldInfo modelAlignmentField;
    private bool attemptedSourceSearch;
    private bool warnedNoSunSource;

    [Header("Dashboard placement (optional overrides)")]
    [Tooltip("The existing Dashboard tab content. Normally found automatically under SideMenuPanel.")]
    public RectTransform dashboardContentOverride;
    [Tooltip("Existing camera-view card used to position the key directly above it.")]
    public RectTransform cameraCardOverride;
    [Tooltip("Optional VR Dashboard Content override (must be inside SatelliteUI_VR).")]
    public RectTransform vrDashboardContentOverride;
    [Tooltip("Optional VR camera card override (must be inside SatelliteUI_VR).")]
    public RectTransform vrCameraCardOverride;

    private sealed class Legend
    {
        public Canvas canvas;
        public GameObject legendRoot;
        public RectTransform legendPanel;
        public RectTransform dashboardContent;
        public RectTransform cameraCard;
        public Transform dashboardVisibilityTarget;
        public readonly Image[] legendRowBackgrounds = new Image[3];
        public int lastLegendMask = -1;
        public bool warnedMissingDashboard;
    }

    private readonly Legend desktopLegend = new Legend();
    private readonly Legend vrLegend = new Legend();
    private TMP_FontAsset legendFont;
    private float nextLegendLayoutRefresh;
    private float nextLegendBindTime;
    [Header("Vector Key UI diagnostics (Play Mode)")]
    [SerializeField] private bool sharesExistingHudRaycaster;
    [SerializeField] private bool desktopLegendCreated;
    [SerializeField] private bool vrLegendCreated;
    [SerializeField] private bool vrLegendVisible;
    [SerializeField] private bool vrHudRaycasterActive;
    [SerializeField] private bool vrXRInputModuleActive;
    [SerializeField] private int vrPanelClickCount;
    [SerializeField] private string lastVRPanelClick = "None";
    private bool warnedMissingXRInputModule;
    private bool warnedVRCanvasMode;
    [SerializeField] private int vectorKeyClickCount;
    [SerializeField] private string lastVectorKeyClick = "None";

    private void Start()
    {
        UpgradeLegacySettingsIfNeeded();
        AutoBind();
        CreateArrows();
        TryCreateLegends();
    }

    private void UpgradeLegacySettingsIfNeeded()
    {
        // Unity keeps Inspector values from the older add-on when scripts are replaced.
        // Only migrate its exact factory defaults; preserve user-customized settings.
        if (Mathf.Abs(eciAxisEndRadiusMultiplier - 1.32f) < .0001f &&
            Mathf.Abs(satelliteAxisLength - .75f) < .0001f &&
            Mathf.Abs(earthVectorLength - 1.3f) < .0001f &&
            Mathf.Abs(sunVectorLength - 1.3f) < .0001f &&
            Mathf.Abs(lineWidth - .024f) < .0001f)
        {
            eciAxisEndRadiusMultiplier = 1.15f;
            satelliteAxisLength = .38f;
            earthVectorLength = .55f;
            sunVectorLength = .55f;
            lineWidth = .012f;
        }
        showLabels = false;
    }

    private void AutoBind()
    {
        if (earth == null) { GameObject o = GameObject.Find("Earth"); if (o != null) earth = o.transform; }
        if (satellite == null) { GameObject o = GameObject.Find("EOSAT1_Satellite"); if (o != null) satellite = o.transform; }
        if (telemetrySource == null && !attemptedSourceSearch)
        {
            attemptedSourceSearch = true;
            MonoBehaviour fallback = null;
            foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b == null) continue;
                string type = b.GetType().Name;
                if (type == "EOSATUnifiedReplay" && b.isActiveAndEnabled) { telemetrySource = b; break; }
                if (type == "EOSATOfficialVRBridge" && b.isActiveAndEnabled) fallback = b;
            }
            if (telemetrySource == null) telemetrySource = fallback;
        }
        if (telemetrySource != null)
        {
            Type t = telemetrySource.GetType();
            sunDirectionProperty = t.GetProperty("SunDirection", BindingFlags.Public | BindingFlags.Instance);
            hasFrameProperty = t.GetProperty("HasFrame", BindingFlags.Public | BindingFlags.Instance);
            modelAlignmentField = t.GetField("modelAlignmentEuler", BindingFlags.Public | BindingFlags.Instance);
        }
    }

    private void CreateArrows()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null)
        {
            Debug.LogError("EOSAT vectors: Could not find an unlit shader.", this);
            enabled = false;
            return;
        }
        materials = new Material[PaletteCount];
        for (int i = 0; i < materials.Length; ++i)
        {
            materials[i] = new Material(shader);
            materials[i].name = "EOSAT Muted Vector " + i + " (runtime)";
            if (materials[i].HasProperty("_BaseColor")) materials[i].SetColor("_BaseColor", EOSATColorVision.Vector(i));
            if (materials[i].HasProperty("_Color")) materials[i].SetColor("_Color", EOSATColorVision.Vector(i));
        }
        coneMesh = MakeCone(14);
        string[] names = { "ECI X", "ECI Y", "ECI Z", "BODY X", "BODY Y", "BODY Z", "EARTH", "SUN" };
        for (int i = 0; i < arrows.Length; ++i)
        {
            int paletteIndex = i < 6 ? i % 3 : (i == EarthVector ? 3 : 4);
            arrows[i] = NewArrow(names[i], materials[paletteIndex]);
        }
    }

    private Arrow NewArrow(string name, Material material)
    {
        Arrow arrow = new Arrow();
        arrow.root = new GameObject("Arrow - " + name); // NO world-space text attached.
        arrow.root.transform.SetParent(transform, false);
        arrow.line = arrow.root.AddComponent<LineRenderer>();
        arrow.line.useWorldSpace = true;
        arrow.line.positionCount = 2;
        arrow.line.numCapVertices = 2;
        arrow.line.alignment = LineAlignment.View;
        arrow.line.sharedMaterial = material;
        arrow.line.startColor = Color.white;
        arrow.line.endColor = Color.white;
        arrow.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        arrow.line.receiveShadows = false;
        GameObject cone = new GameObject("Arrowhead");
        cone.transform.SetParent(arrow.root.transform, false);
        cone.AddComponent<MeshFilter>().sharedMesh = coneMesh;
        MeshRenderer renderer = cone.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        arrow.tip = cone.transform;
        return arrow;
    }

    private static Mesh MakeCone(int sides)
    {
        Vector3[] vertices = new Vector3[sides + 2];
        int[] triangles = new int[sides * 6];
        vertices[0] = Vector3.up;
        vertices[1] = Vector3.zero;
        for (int i = 0; i < sides; ++i)
        {
            float angle = i * Mathf.PI * 2f / sides;
            vertices[i + 2] = new Vector3(Mathf.Cos(angle) * .5f, 0f, Mathf.Sin(angle) * .5f);
            int next = (i + 1) % sides;
            int j = i * 6;
            triangles[j] = 0; triangles[j + 1] = next + 2; triangles[j + 2] = i + 2;
            triangles[j + 3] = 1; triangles[j + 4] = i + 2; triangles[j + 5] = next + 2;
        }
        Mesh mesh = new Mesh();
        mesh.name = "EOSAT Arrowhead (runtime)";
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        return mesh;
    }

    private void LateUpdate()
    {
        // Both canvases are maintained independently; the VR canvas may be
        // inactive at startup and enabled later when the headset connects.
        if (showLegend && Time.unscaledTime >= nextLegendBindTime)
        {
            nextLegendBindTime = Time.unscaledTime + 1f;
            TryCreateLegends();
        }
        bool refreshLayout = Time.unscaledTime >= nextLegendLayoutRefresh;
        if (refreshLayout) nextLegendLayoutRefresh = Time.unscaledTime + .5f;
        RefreshVectorColors();
        MaintainLegend(desktopLegend, refreshLayout);
        MaintainLegend(vrLegend, refreshLayout);
        desktopLegendCreated = desktopLegend.legendRoot != null;
        vrLegendCreated = vrLegend.legendRoot != null;
        vrLegendVisible = vrLegendCreated && UIGroupVisible(vrLegend.legendRoot.transform);
        sharesExistingHudRaycaster = HasActiveRaycaster(desktopLegend);
        if (refreshLayout && vrLegendVisible) EnsureVRControllerInput();
        Canvas vrInputCanvas = GetLegendInputCanvas(vrLegend);
        TrackedDeviceGraphicRaycaster tracked = vrInputCanvas != null
            ? vrInputCanvas.GetComponent<TrackedDeviceGraphicRaycaster>() : null;
        vrHudRaycasterActive = tracked != null && tracked.isActiveAndEnabled;
        EventSystem es = EventSystem.current;
        vrXRInputModuleActive = es != null && es.currentInputModule is XRUIInputModule &&
            es.currentInputModule.isActiveAndEnabled;
        UpdateLegendState();
        if (arrows[0] == null) return;
        if (earth == null || satellite == null) AutoBind();
        if (earth == null || satellite == null)
        {
            foreach (Arrow arrow in arrows) if (arrow != null) arrow.root.SetActive(false);
            return;
        }
        Vector3 earthCenter = earth.position;
        Vector3 spacecraftCenter = satellite.position;
        Vector3 toEarth = earthCenter - spacecraftCenter;
        Vector3 earthDirection = toEarth.sqrMagnitude > .000001f ? toEarth.normalized : Vector3.down;
        float earthRadius = GetEarthRadius();

        // ECI (inertial) axes stay fixed. Do NOT parent axes to the spinning Earth mesh.
        Vector3[] eciAxes = { Vector3.right, Vector3.forward, Vector3.up };
        for (int i = 0; i < 3; ++i)
            Draw(i, showEarthEciAxes, earthCenter + eciAxes[i] * earthRadius * 1.006f,
                earthCenter + eciAxes[i] * earthRadius * eciAxisEndRadiusMultiplier,
                Mathf.Min(lineWidth, .016f) * 1.35f);

        // The replay's optional modelAlignmentEuler is cosmetic; remove it for physical body axes.
        Quaternion physicalBody = satellite.rotation;
        if (telemetrySource != null && modelAlignmentField != null)
        {
            try
            {
                object alignment = modelAlignmentField.GetValue(telemetrySource);
                if (alignment is Vector3)
                    physicalBody = satellite.rotation * Quaternion.Inverse(Quaternion.Euler((Vector3)alignment));
            }
            catch (Exception) { }
        }
        Vector3[] bodyAxes = { physicalBody * Vector3.right, physicalBody * Vector3.forward, physicalBody * Vector3.up };
        float scaledLineWidth = Mathf.Min(lineWidth, .016f);
        for (int i = 0; i < 3; ++i)
            Draw(i + BodyX, showSpacecraftBodyAxes, spacecraftCenter,
                spacecraftCenter + bodyAxes[i] * satelliteAxisLength, scaledLineWidth);
        nadirToEarthAngleDeg = Vector3.Angle(bodyAxes[2], earthDirection);

        // Avoid drawing the Earth arrow through the globe, particularly at compressed VR scale.
        float freeGap = Mathf.Max(.04f, toEarth.magnitude - earthRadius - .05f);
        float safeLength = Mathf.Min(earthVectorLength, freeGap);
        Draw(EarthVector, showEarthDirection, spacecraftCenter,
            spacecraftCenter + earthDirection * safeLength, scaledLineWidth * 1.15f);

        Vector3 sunDirection;
        validTelemetryFrame = TryGetSunDirection(out sunDirection);
        Draw(SunVector, showSunDirection && validTelemetryFrame, spacecraftCenter,
            spacecraftCenter + sunDirection * sunVectorLength, scaledLineWidth * 1.15f);
        if (!validTelemetryFrame && !warnedNoSunSource)
        {
            warnedNoSunSource = true;
            Debug.LogWarning("EOSAT vectors: No valid SunDirection telemetry yet. Sun arrow hidden; a manually placed Sun is not a trustworthy fallback.", this);
        }
        UpdateLegendState();
    }

    private float GetEarthRadius()
    {
        MeshFilter filter = earth.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null)
        {
            Vector3 size = filter.sharedMesh.bounds.extents;
            Vector3 scale = earth.lossyScale;
            float radius = Mathf.Max(Mathf.Abs(size.x * scale.x), Mathf.Abs(size.y * scale.y), Mathf.Abs(size.z * scale.z));
            if (radius > .01f) return radius;
        }
        return 5f;
    }

    private bool TryGetSunDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        if (telemetrySource == null || !telemetrySource.isActiveAndEnabled || sunDirectionProperty == null) return false;
        try
        {
            if (hasFrameProperty != null)
            {
                object flag = hasFrameProperty.GetValue(telemetrySource, null);
                if (flag is bool && !(bool)flag) return false;
            }
            object value = sunDirectionProperty.GetValue(telemetrySource, null);
            if (!(value is Vector3)) return false;
            direction = (Vector3)value;
            if (float.IsNaN(direction.x) || float.IsNaN(direction.y) || float.IsNaN(direction.z)) return false;
            if (direction.sqrMagnitude < .001f) return false;
            direction.Normalize();
            return true;
        }
        catch (Exception) { return false; }
    }

    private void Draw(int index, bool visible, Vector3 from, Vector3 to, float width)
    {
        Arrow arrow = arrows[index];
        if (arrow.root.activeSelf != visible) arrow.root.SetActive(visible);
        if (!visible) return;
        Vector3 delta = to - from;
        float length = delta.magnitude;
        if (length < .0001f) { arrow.root.SetActive(false); return; }
        Vector3 direction = delta / length;
        float headLength = Mathf.Min(length * arrowheadLengthRatio, width * 7f);
        arrow.line.startWidth = width;
        arrow.line.endWidth = width;
        arrow.line.SetPosition(0, from);
        arrow.line.SetPosition(1, to - direction * headLength * .7f);
        arrow.tip.position = to - direction * headLength;
        arrow.tip.rotation = Quaternion.FromToRotation(Vector3.up, direction);
        arrow.tip.localScale = new Vector3(width * 4.2f, headLength, width * 4.2f);
    }

    // Find exact scene canvases, including a disabled VR canvas. Never create
    // a new Canvas, XR rig or EventSystem. The VR canvas gets an XRI raycaster if needed.
    private static Canvas FindHudCanvas(string objectName)
    {
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (canvas != null && canvas.gameObject.scene.isLoaded && canvas.gameObject.name == objectName)
                return canvas;
        return null;
    }

    private void TryCreateLegends()
    {
        // Handle an older Inspector assignment pointing at the VR canvas.
        if (existingHudCanvas != null && existingHudCanvas.gameObject.name == "SatelliteUI_VR")
        {
            if (vrHudCanvas == null) vrHudCanvas = existingHudCanvas;
            existingHudCanvas = null;
        }
        if (existingHudCanvas == null) existingHudCanvas = FindHudCanvas("SatelliteUI");
        if (vrHudCanvas == null) vrHudCanvas = FindHudCanvas("SatelliteUI_VR");
        TryCreateLegend(desktopLegend, existingHudCanvas, dashboardContentOverride, cameraCardOverride);
        if (vrHudCanvas != existingHudCanvas)
            TryCreateLegend(vrLegend, vrHudCanvas, vrDashboardContentOverride, vrCameraCardOverride);
    }

    private static bool BelongsToCanvas(RectTransform rect, Canvas canvas)
    {
        return rect != null && canvas != null && rect.IsChildOf(canvas.transform);
    }

    private void TryCreateLegend(Legend legend, Canvas canvas, RectTransform dashboardOverride, RectTransform cardOverride)
    {
        if (canvas == null) return;
        if (legend.legendRoot != null && legend.canvas == canvas) return;
        if (legend.legendRoot != null)
        {
            legend.legendRoot.SetActive(false);
            Destroy(legend.legendRoot);
            legend.legendRoot = null;
        }
        legend.canvas = canvas;
        Transform menu = FindNamedBelow(canvas.transform, "SideMenuPanel");
        if (menu == null) menu = canvas.transform;
        legend.dashboardContent = BelongsToCanvas(dashboardOverride, canvas) ? dashboardOverride : FindDashboardContent(menu);
        legend.cameraCard = BelongsToCanvas(cardOverride, canvas) ? cardOverride : FindCameraCard(menu);
        // Some versions keep their camera card directly under the side panel.
        if (legend.dashboardContent == null && legend.cameraCard != null)
        {
            legend.dashboardContent = legend.cameraCard.parent as RectTransform;
            legend.dashboardVisibilityTarget = legend.cameraCard;
        }
        else legend.dashboardVisibilityTarget = legend.dashboardContent;
        if (legend.dashboardContent == null)
        {
            if (!legend.warnedMissingDashboard)
            {
                Debug.LogWarning("EOSAT Vector Key: Dashboard content not found in " + canvas.name +
                    ". Assign the matching Dashboard Content Override if needed.", this);
                legend.warnedMissingDashboard = true;
            }
            return;
        }
        legend.warnedMissingDashboard = false;

        legend.legendRoot = new GameObject("EOSAT_VectorKey (Dashboard runtime)", typeof(RectTransform));
        legend.legendRoot.layer = legend.dashboardContent.gameObject.layer; // same UI layer as Noor's working controls
        legend.legendRoot.transform.SetParent(legend.dashboardContent, false);
        legend.legendPanel = legend.legendRoot.GetComponent<RectTransform>();
        legend.legendPanel.anchorMin = legend.legendPanel.anchorMax = new Vector2(0f, 1f);
        legend.legendPanel.pivot = new Vector2(0f, 1f);
        legend.legendPanel.sizeDelta = new Vector2(260f, 108f);
        legend.legendPanel.localScale = Vector3.one;
        legend.legendPanel.SetAsLastSibling();
        LayoutElement layoutIgnore = legend.legendRoot.AddComponent<LayoutElement>();
        layoutIgnore.ignoreLayout = true;
        // Do not override a parent CanvasGroup: the Dashboard tab keeps control of
        // visibility and XR interactivity just like the original Noor buttons.
        CanvasGroup ownGroup = legend.legendRoot.AddComponent<CanvasGroup>();
        ownGroup.interactable = true;
        ownGroup.blocksRaycasts = true;
        ownGroup.ignoreParentGroups = false;

        Image background = legend.legendRoot.AddComponent<Image>();
        background.color = new Color(.024f, .069f, .104f, .94f);
        background.raycastTarget = false;
        legendFont = TMP_Settings.defaultFontAsset;
        if (legendFont == null)
            legendFont = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");

        RectTransform accent = CreateRect("Cyan accent", legend.legendPanel, new Vector2(3f, 108f));
        AnchorTopLeft(accent, Vector2.zero);
        Image accentGraphic = accent.gameObject.AddComponent<Image>();
        accentGraphic.color = new Color(.14f, .75f, .85f, 1f);
        accentGraphic.raycastTarget = false;

        AddTMP("VECTOR KEY", legend.legendPanel, new Vector2(11f, -3f),
            new Vector2(235f, 23f), 15.5f, new Color(.93f,.97f,1f), true);
        RectTransform rule = CreateRect("Rule", legend.legendPanel, new Vector2(237f, 1f));
        AnchorTopLeft(rule, new Vector2(11f, -27f));
        Image ruleGraphic = rule.gameObject.AddComponent<Image>();
        ruleGraphic.color = new Color(.20f, .52f, .63f, .60f);
        ruleGraphic.raycastTarget = false;

        AddToggleRow(legend, 0, "EARTH / ECI", 30f);
        AddToggleRow(legend, 1, "SATELLITE / BODY", 54f);
        AddToggleRow(legend, 2, "DIRECTION", 78f);
        PositionLegendAboveCameraCard(legend);
        legend.lastLegendMask = -1;
        UpdateLegendState(legend);
        MaintainLegend(legend, true);
        if (legend == vrLegend && UIGroupVisible(legend.legendRoot.transform)) EnsureVRControllerInput();
        Debug.Log("EOSAT Vector Key: created in " + canvas.name + " (" + canvas.renderMode + ").", this);
    }

    private void MaintainLegend(Legend legend, bool refreshLayout)
    {
        if (legend.legendRoot == null) return;
        bool dashboardShown = UIGroupVisible(legend.dashboardVisibilityTarget) &&
            (legend.cameraCard == null || UIGroupVisible(legend.cameraCard));
        bool shouldShow = showLegend && dashboardShown;
        if (legend.legendRoot.activeSelf != shouldShow) legend.legendRoot.SetActive(shouldShow);
        if (refreshLayout) PositionLegendAboveCameraCard(legend);
    }

    private static Canvas GetLegendInputCanvas(Legend legend)
    {
        return legend.dashboardContent != null
            ? legend.dashboardContent.GetComponentInParent<Canvas>(true) : null;
    }

    // Only repair the VR UI raycaster. Do not replace Noor's EventSystem,
    // input actions, controllers, camera, or existing XR raycaster settings.
    private void EnsureVRControllerInput()
    {
        Canvas inputCanvas = GetLegendInputCanvas(vrLegend);
        if (inputCanvas == null || !inputCanvas.isActiveAndEnabled) return;
        if (inputCanvas.rootCanvas.renderMode != RenderMode.WorldSpace)
        {
            if (!warnedVRCanvasMode)
            {
                warnedVRCanvasMode = true;
                Debug.LogWarning("EOSAT Vector Key VR: expected an existing World Space canvas. Canvas configuration left unchanged.", this);
            }
            return;
        }
        warnedVRCanvasMode = false;
        TrackedDeviceGraphicRaycaster tracked = inputCanvas.GetComponent<TrackedDeviceGraphicRaycaster>();
        if (tracked == null)
        {
            tracked = inputCanvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            Debug.Log("EOSAT Vector Key VR: added tracked-device UI raycaster to " + inputCanvas.name, this);
        }
        if (!tracked.enabled)
        {
            tracked.enabled = true;
            Debug.Log("EOSAT Vector Key VR: enabled existing tracked-device UI raycaster on " + inputCanvas.name, this);
        }
        EventSystem es = EventSystem.current;
        XRUIInputModule xrModule = es != null ? es.currentInputModule as XRUIInputModule : null;
        if (xrModule == null || !xrModule.isActiveAndEnabled)
        {
            if (!warnedMissingXRInputModule)
            {
                warnedMissingXRInputModule = true;
                Debug.LogWarning("EOSAT Vector Key VR: active EventSystem is not using XR UI Input Module. " +
                    "Check the existing EventSystem and controller UI Press bindings; no input modules were replaced.", this);
            }
        }
        else warnedMissingXRInputModule = false;
    }

    private static bool HasActiveRaycaster(Legend legend)
    {
        Canvas inputCanvas = GetLegendInputCanvas(legend);
        if (inputCanvas == null) return false;
        foreach (BaseRaycaster raycaster in inputCanvas.GetComponents<BaseRaycaster>())
            if (raycaster != null && raycaster.isActiveAndEnabled) return true;
        return false;
    }

    private static bool UIGroupVisible(Transform target)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return false;
        for (Transform t = target; t != null; t = t.parent)
        {
            CanvasGroup group = t.GetComponent<CanvasGroup>();
            if (group != null && group.alpha < .1f) return false;
        }
        return true;
    }

    private static Transform FindNamedBelow(Transform root, string exactName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == exactName) return t;
        return null;
    }

    private static RectTransform FindDashboardContent(Transform root)
    {
        string[] names = { "DashboardContent", "DashboardPanel", "DashboardView", "DashboardTabContent" };
        foreach (string name in names)
        {
            Transform found = FindNamedBelow(root, name);
            if (found is RectTransform rect) return rect;
        }
        // Alternate prefab versions may give it a suffix, such as "Dashboard Content".
        foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(true))
        {
            string compact = rect.name.Replace(" ", "").ToLowerInvariant();
            if ((compact.Contains("dashboard") && compact.Contains("content")) ||
                (compact.StartsWith("dashboard") && compact.EndsWith("panel")))
                return rect;
        }
        return null;
    }

    private static RectTransform FindCameraCard(Transform root)
    {
        // Prefer the actually displayed card, not old inactive camera panels.
        for (int pass = 0; pass < 2; pass++)
        {
            bool mustBeVisible = pass == 0;
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (mustBeVisible && !text.gameObject.activeInHierarchy) continue;
                string value = (text.text ?? "").Trim();
                if (value.IndexOf("CAMERA", StringComparison.OrdinalIgnoreCase) < 0 ||
                    value.IndexOf("VIEW", StringComparison.OrdinalIgnoreCase) < 0) continue;
                RectTransform card = CameraCardAncestor(text.transform, root);
                if (card != null) return card;
            }
            foreach (Text text in root.GetComponentsInChildren<Text>(true))
            {
                if (mustBeVisible && !text.gameObject.activeInHierarchy) continue;
                string value = (text.text ?? "").Trim();
                if (value.IndexOf("CAMERA", StringComparison.OrdinalIgnoreCase) < 0 ||
                    value.IndexOf("VIEW", StringComparison.OrdinalIgnoreCase) < 0) continue;
                RectTransform card = CameraCardAncestor(text.transform, root);
                if (card != null) return card;
            }
        }
        foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(true))
        {
            string name = rect.name.Replace(" ", "").ToLowerInvariant();
            if ((name.Contains("camera") && (name.Contains("card") || name.Contains("panel"))) &&
                rect.rect.width > 160f && rect.rect.height > 70f)
                return rect;
        }
        return null;
    }

    private static RectTransform CameraCardAncestor(Transform text, Transform root)
    {
        for (Transform t = text.parent; t != null && t != root; t = t.parent)
        {
            RectTransform rect = t as RectTransform;
            if (rect == null) continue;
            if (rect.rect.width >= 165f && rect.rect.height >= 85f &&
                rect.rect.height <= 310f &&
                (rect.GetComponent<Image>() != null ||
                 t.name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0))
                return rect;
        }
        return null;
    }

    private void PositionLegendAboveCameraCard(Legend legend)
    {
        if (legend.legendPanel == null || legend.dashboardContent == null) return;
        float width = 260f;
        float height = 108f;
        float x = 12f;
        float y = -44f;
        if (legend.cameraCard != null)
        {
            Vector3[] corners = new Vector3[4];
            legend.cameraCard.GetWorldCorners(corners);
            Vector3 topLeft = legend.dashboardContent.InverseTransformPoint(corners[1]);
            Vector3 topRight = legend.dashboardContent.InverseTransformPoint(corners[2]);
            width = Mathf.Clamp(topRight.x - topLeft.x, 225f, 330f);
            x = topLeft.x - legend.dashboardContent.rect.xMin;
            // Align the bottom of the Vector Key just above the camera card.
            y = topLeft.y - legend.dashboardContent.rect.yMax + height + 6f;
        }
        legend.legendPanel.sizeDelta = new Vector2(width, height);
        legend.legendPanel.anchoredPosition = new Vector2(x, y);
    }

    private void AddToggleRow(Legend legend, int index, string caption, float top)
    {
        // Each whole row is one conventional Unity UI Button. It receives tracked
        // controller pointer events from the EXISTING SatelliteUI XR UI raycaster.
        // All decorative text and swatches are raycastTarget=false.
        RectTransform row = CreateRect("Vector group - " + caption, legend.legendPanel,
            new Vector2(243f, 23f));
        row.anchorMin = new Vector2(0f, 1f);
        row.anchorMax = new Vector2(1f, 1f);
        row.pivot = new Vector2(0f, 1f);
        row.anchoredPosition = new Vector2(6f, -top);
        row.offsetMin = new Vector2(6f, row.offsetMin.y);
        row.offsetMax = new Vector2(-6f, row.offsetMax.y);

        // The persistent on/off state and the hover/press feedback are SEPARATE
        // graphics. Otherwise Unity's Button tint overrides the selected state.
        Image bg = row.gameObject.AddComponent<Image>();
        bg.raycastTarget = true; // the entire row is the XR/UI pointer target
        legend.legendRowBackgrounds[index] = bg;

        Button button = row.gameObject.AddComponent<Button>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.transition = Selectable.Transition.ColorTint;
        button.interactable = true;

        RectTransform hoverRect = CreateRect("Hover and press highlight", row, Vector2.zero);
        hoverRect.anchorMin = Vector2.zero;
        hoverRect.anchorMax = Vector2.one;
        hoverRect.offsetMin = Vector2.zero;
        hoverRect.offsetMax = Vector2.zero;
        Image hover = hoverRect.gameObject.AddComponent<Image>();
        hover.raycastTarget = false; // root background handles XR raycasts
        hover.color = Color.clear;
        button.targetGraphic = hover;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.clear;
        colors.highlightedColor = new Color(.21f, .64f, .79f, .23f);
        colors.selectedColor = new Color(.21f, .64f, .79f, .16f);
        colors.pressedColor = new Color(.22f, .73f, .85f, .4f);
        colors.disabledColor = Color.clear;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = .06f;
        button.colors = colors;

        // One callback for each mouse or tracked-device UI click. No separate
        // raw trigger listener: a single press must not toggle twice.
        button.onClick.AddListener(() =>
        {
            if (index == 0) ToggleEciAxes();
            else if (index == 1) ToggleBodyAxes();
            else ToggleDirectionVectors();
            if (legend == vrLegend)
            {
                vrPanelClickCount++;
                lastVRPanelClick = lastVectorKeyClick;
                Debug.Log("EOSAT Vector Key VR panel: " + lastVRPanelClick +
                    " (VR panel click " + vrPanelClickCount + ")", this);
            }
        });

        AddTMP(caption, row, new Vector2(6f, -1f), new Vector2(128f, 20f),
            index == 1 ? 10.3f : 11.3f, new Color(.86f,.93f,.97f), false);
        if (index < 2)
        {
            AddKeyRight(row, "X", EOSATColorVision.Vector(0), 107f, 14f);
            AddKeyRight(row, "Y", EOSATColorVision.Vector(1), 72f, 14f);
            AddKeyRight(row, "Z", EOSATColorVision.Vector(2), 37f, 14f);
        }
        else
        {
            AddKeyRight(row, "Earth", EOSATColorVision.Vector(3), 116f, 11.8f);
            AddKeyRight(row, "Sun", EOSATColorVision.Vector(4), 45f, 11.8f);
        }
    }

    // Markers remain attached to the right edge as the side-menu resizes.
    private void RefreshVectorColors()
    {
        if (appliedColorMode == EOSATColorVision.Mode) return;
        appliedColorMode = EOSATColorVision.Mode;
        if (materials != null)
            for (int i = 0; i < materials.Length; i++)
            {
                Material m = materials[i];
                if (m == null) continue;
                Color c = EOSATColorVision.Vector(i);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            }
        RefreshLegendColors(desktopLegend);
        RefreshLegendColors(vrLegend);
    }

    private static void RefreshLegendColors(Legend legend)
    {
        if (legend.legendRoot == null) return;
        foreach (Image image in legend.legendRoot.GetComponentsInChildren<Image>(true))
        {
            int index = image.name == "Marker - X" ? 0 : image.name == "Marker - Y" ? 1 :
                image.name == "Marker - Z" ? 2 : image.name == "Marker - Earth" ? 3 :
                image.name == "Marker - Sun" ? 4 : -1;
            if (index >= 0) image.color = EOSATColorVision.Vector(index);
        }
    }

    private void AddKeyRight(RectTransform parent, string value, Color color,
        float fromRight, float fontSize)
    {
        RectTransform marker = CreateRect("Marker - " + value, parent, new Vector2(6f, 4f));
        marker.anchorMin = marker.anchorMax = new Vector2(1f, 1f);
        marker.pivot = new Vector2(1f, 1f);
        marker.anchoredPosition = new Vector2(-fromRight + 4f, -9f);
        Image image = marker.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;

        RectTransform textRect = CreateRect("Key - " + value, parent,
            new Vector2(value == "Earth" ? 36f : value == "Sun" ? 24f : 15f, 20f));
        textRect.anchorMin = textRect.anchorMax = new Vector2(1f, 1f);
        textRect.pivot = new Vector2(0f, 1f);
        textRect.anchoredPosition = new Vector2(-fromRight + 8f, -1f);
        TextMeshProUGUI t = textRect.gameObject.AddComponent<TextMeshProUGUI>();
        if (legendFont != null) t.font = legendFont;
        t.text = value;
        t.fontSize = fontSize;
        t.fontStyle = FontStyles.Bold;
        t.color = new Color(.96f,.98f,1f);
        t.alignment = TextAlignmentOptions.MidlineLeft;
        t.enableAutoSizing = false;
        t.overflowMode = TextOverflowModes.Truncate;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
    }

    private static RectTransform CreateRect(string name, Transform parent, Vector2 size)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.layer = parent.gameObject.layer; // consistent with the existing VR UI hierarchy
        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        return rect;
    }

    private static void AnchorTopLeft(RectTransform rect, Vector2 position)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
    }

    private TextMeshProUGUI AddTMP(string value, RectTransform parent, Vector2 position,
        Vector2 size, float fontSize, Color color, bool bold)
    {
        RectTransform rect = CreateRect("Text - " + value, parent, size);
        AnchorTopLeft(rect, position);
        TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (legendFont != null) label.font = legendFont;
        label.text = value;
        label.fontSize = fontSize;
        label.enableAutoSizing = false;
        label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.color = color;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.overflowMode = TextOverflowModes.Truncate;
        label.textWrappingMode = TextWrappingModes.NoWrap; // Unity 6.6 TMP API
        label.raycastTarget = false; // Button row below receives XR UI events
        label.margin = Vector4.zero;
        return label;
    }

    private void UpdateLegendState()
    {
        UpdateLegendState(desktopLegend);
        UpdateLegendState(vrLegend);
    }

    private void UpdateLegendState(Legend legend)
    {
        if (legend.legendRoot == null) return;
        int mask = (showEarthEciAxes ? 1 : 0) |
                   (showSpacecraftBodyAxes ? 2 : 0) |
                   ((showEarthDirection || showSunDirection) ? 4 : 0);
        if (mask == legend.lastLegendMask) return;
        legend.lastLegendMask = mask;
        for (int i = 0; i < legend.legendRowBackgrounds.Length; i++)
        {
            if (legend.legendRowBackgrounds[i] == null) continue;
            bool active = (mask & (1 << i)) != 0;
            legend.legendRowBackgrounds[i].color = active
                ? new Color(.07f, .19f, .29f, .83f)
                : new Color(.035f, .08f, .12f, .67f);
        }
    }

    private void RecordUiClick(string group, bool visible)
    {
        vectorKeyClickCount++;
        lastVectorKeyClick = group + (visible ? " ON" : " OFF");
        Debug.Log("EOSAT Vector Key UI: " + lastVectorKeyClick +
            " (click " + vectorKeyClickCount + ")", this);
    }

    public void ToggleEciAxes()
    {
        showEarthEciAxes = !showEarthEciAxes;
        RecordUiClick("ECI axes", showEarthEciAxes);
        UpdateLegendState();
    }
    public void ToggleBodyAxes()
    {
        showSpacecraftBodyAxes = !showSpacecraftBodyAxes;
        RecordUiClick("Body axes", showSpacecraftBodyAxes);
        UpdateLegendState();
    }

    public void ToggleAllVectors()
    {
        bool any = showEarthEciAxes || showSpacecraftBodyAxes || showEarthDirection || showSunDirection;
        SetAllVectorsVisible(!any);
    }
    public void SetAllVectorsVisible(bool visible)
    {
        showEarthEciAxes = showSpacecraftBodyAxes = showEarthDirection = showSunDirection = visible;
    }
    public void ToggleAxes()
    {
        bool enable = !(showEarthEciAxes || showSpacecraftBodyAxes);
        showEarthEciAxes = showSpacecraftBodyAxes = enable;
    }
    public void ToggleDirectionVectors()
    {
        bool enable = !(showEarthDirection || showSunDirection);
        showEarthDirection = showSunDirection = enable;
        RecordUiClick("Direction vectors", enable);
        UpdateLegendState();
    }

    private void OnDestroy()
    {
        if (desktopLegend.legendRoot != null) Destroy(desktopLegend.legendRoot);
        if (vrLegend.legendRoot != null) Destroy(vrLegend.legendRoot);
        if (materials != null) foreach (Material material in materials) if (material != null) Destroy(material);
        if (coneMesh != null) Destroy(coneMesh);
    }
}
