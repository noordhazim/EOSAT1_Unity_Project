using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Optional operator test, and independent health checks for the client sample replay.
// Does not edit the recording, controller bindings, camera, or existing HUD controls.
[DisallowMultipleComponent]
[DefaultExecutionOrder(2200)]
public sealed class EOSATWarningSystem : MonoBehaviour
{
    [Header("EOSAT-1 sample mission limits (not universal orbital limits)")]
    public float minimumAltitudeKm = 300f;
    public float maximumAltitudeKm = 750f;
    public float minimumSpeedKmS = 6.5f;
    public float maximumSpeedKmS = 9f;
    public float maximumPositionMismatchKm = 50f;
    public float maximumSampleGapSeconds = 20f;
    [Header("Optional test / haptics")]
    public bool enableWarningTest = true;
    public bool enableControllerHaptics = true;
    [Range(0f, 1f)] public float vibrationAmplitude = .65f;
    [Min(.2f)] public float testTransitionSeconds = 2.5f;
    [SerializeField] private bool testRequested;
    [SerializeField] private float testBlend;
    [SerializeField] private string currentWarning = "";
    [SerializeField] private int successfulHapticImpulses;
    [SerializeField] private int testButtonClicks;
    private EOSATUnifiedReplay replay;
    private string recordingWarning = "";
    private string orbitWarning = "";
    private string nominalOrbitWarning = "";
    // Capture the unmodified input using the existing replay API. No replay patch needed.
    private bool nominalPending;
    private Vector3 nominalPosition;
    private float nominalAltitude;
    private float flashStarted = -100f;
    private int lastButtonFrame = -1;
    private float nextTestAllowed;
    private string lastAlertKey = "";
    private float nextPulse;
    private int pulsesRemaining;
    private float nextBind;
    private readonly List<Hud> huds = new List<Hud>();
    private readonly List<InputDevice> devices = new List<InputDevice>();
    private sealed class Hud
    {
        public Canvas canvas;
        public RectTransform root;
        public Button button;
        public TMP_Text buttonText;
        public CanvasGroup warningGroup;
        public TMP_Text warningTitle, warningText;
        public GameObject flashRoot;
        public Image flashImage;
        public Camera flashCamera;
    }
    private static readonly Color Navy = new Color(.025f, .10f, .15f, .97f);
    private static readonly Color Red = new Color(.58f, .045f, .06f, .97f);
    private static readonly Color White = new Color(.95f, .97f, 1f);
    public bool IsTestActive => testRequested || testBlend > .0001f;
    public void Initialize(EOSATUnifiedReplay source) { replay = source; }

    public void ReportRecordingIssue(string message) { recordingWarning = message ?? ""; }

    // Called before rendering, using physical (not exaggerated display) coordinates.
    // Only an explicitly requested test changes the candidate state; file rows remain untouched.
    public Vector3 ApplyTest(Vector3 nominal, float earthRadiusUnits, float radiusKm, ref float altitudeKm)
    {
        nominalPosition = nominal;
        nominalAltitude = altitudeKm;
        nominalPending = true;
        if (!enableWarningTest) testRequested = false;
        // The next replay evaluation uses the unmodified position immediately.
        testBlend = testRequested ? Mathf.MoveTowards(testBlend, 1f,
            Time.unscaledDeltaTime / Mathf.Max(.2f, testTransitionSeconds)) : 0f;
        if (testBlend <= 0f || nominal.sqrMagnitude < .000001f || earthRadiusUnits <= 0f || radiusKm <= 0f) return nominal;
        float offsetKm = Mathf.Max(350f, maximumAltitudeKm + 100f - altitudeKm) * testBlend;
        altitudeKm += offsetKm;
        return nominal + nominal.normalized * (offsetKm * earthRadiusUnits / radiusKm);
    }

    public void ObserveNominal(Vector3 physicalPosition, float earthRadiusUnits, float radiusKm,
        float altitudeKm, float speedKmS, float sampleGap, bool inconsistentStep)
    {
        nominalOrbitWarning = CheckOrbit(physicalPosition, earthRadiusUnits, radiusKm,
            altitudeKm, speedKmS, sampleGap, inconsistentStep);
    }

    public void Observe(Vector3 physicalPosition, float earthRadiusUnits, float radiusKm,
        float altitudeKm, float speedKmS, float sampleGap, bool inconsistentStep)
    {
        orbitWarning = CheckOrbit(physicalPosition, earthRadiusUnits, radiusKm,
            altitudeKm, speedKmS, sampleGap, inconsistentStep);
        // Existing replay versions call ApplyTest then Observe. Use the captured
        // unmodified input for genuine checks, while retaining the injected check.
        if (nominalPending)
        {
            nominalOrbitWarning = CheckOrbit(nominalPosition, earthRadiusUnits, radiusKm,
                nominalAltitude, speedKmS, sampleGap, inconsistentStep);
            nominalPending = false;
        }
        else if (!IsTestActive) nominalOrbitWarning = orbitWarning;
    }

    private string CheckOrbit(Vector3 physicalPosition, float earthRadiusUnits, float radiusKm,
        float altitudeKm, float speedKmS, float sampleGap, bool inconsistentStep)
    {
        if (!Finite(altitudeKm) || !Finite(speedKmS) || !Finite(physicalPosition.x) ||
            !Finite(physicalPosition.y) || !Finite(physicalPosition.z) || earthRadiusUnits <= 0f || radiusKm <= 0f)
            return "Invalid orbital telemetry.";
        if (altitudeKm < minimumAltitudeKm || altitudeKm > maximumAltitudeKm)
            return "Off-course altitude: " + altitudeKm.ToString("F0") + " km (expected " + minimumAltitudeKm.ToString("F0") + "–" + maximumAltitudeKm.ToString("F0") + " km).";
        if (speedKmS < minimumSpeedKmS || speedKmS > maximumSpeedKmS)
            return "Abnormal orbital speed: " + speedKmS.ToString("F2") + " km/s.";
        if (Mathf.Abs((physicalPosition.magnitude / earthRadiusUnits - 1f) * radiusKm - altitudeKm) > maximumPositionMismatchKm)
            return "Position and reported altitude disagree.";
        if (inconsistentStep) return "Unexpected change in orbital trajectory.";
        if (sampleGap > maximumSampleGapSeconds) return "Telemetry gap: " + sampleGap.ToString("F0") + " mission seconds.";
        return "";
    }
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

    public void ToggleWarningTest()
    {
        if (!enableWarningTest || replay == null || !replay.isActiveAndEnabled || !replay.HasFrame ||
            lastButtonFrame == Time.frameCount) return;
        if (!IsTestActive && Time.unscaledTime < nextTestAllowed) return;
        lastButtonFrame = Time.frameCount;
        testButtonClicks++;
        if (IsTestActive)
        {
            RestoreNormalOrbit();
        }
        else
        {
            testRequested = true;
            Debug.Log("EOSAT warning test: enabled (simulated altitude fault)", this);
            RefreshAlertAndHud();
        }
    }

    private void RestoreNormalOrbit()
    {
        testRequested = false;
        testBlend = 0f;
        nextTestAllowed = Time.unscaledTime + .25f; // suppress duplicate UI submit after restore
        pulsesRemaining = 0; // let any already-started .15 s pulse finish; don't cancel other XR haptics
        flashStarted = -100f;
        // Clear the injected warning now, not a genuine fault. The existing replay
        // evaluates ApplyTest on its next update (including while paused in the
        // original replay), and immediately receives the nominal position again.
        orbitWarning = nominalOrbitWarning;
        nominalPending = false;
        Debug.Log("EOSAT warning test: restore requested; next replay evaluation is nominal", this);
        RefreshAlertAndHud();
    }

    private void Update()
    {
        if (replay == null || !replay.isActiveAndEnabled)
        {
            pulsesRemaining = 0;
            flashStarted = -100f;
            foreach (Hud hud in huds)
            {
                if (hud.root != null) hud.root.gameObject.SetActive(false);
                if (hud.flashRoot != null) hud.flashRoot.SetActive(false);
            }
            return;
        }
        if (Time.unscaledTime >= nextBind)
        {
            nextBind = Time.unscaledTime + 1f;
            BindCanvases();
        }
        if (!enableWarningTest && IsTestActive) RestoreNormalOrbit();
        else RefreshAlertAndHud();
    }

    private void RefreshAlertAndHud()
    {
        bool testing = IsTestActive;
        // A simulated fault must never conceal a genuine fault in the original recording.
        string actual = !string.IsNullOrEmpty(recordingWarning) ? recordingWarning : nominalOrbitWarning;
        bool realIssue = !string.IsNullOrEmpty(actual);
        currentWarning = realIssue ? actual : testing
            ? (string.IsNullOrEmpty(orbitWarning) ? "Simulated altitude deviation in progress." : orbitWarning)
            : orbitWarning;
        bool alert = testing || !string.IsNullOrEmpty(currentWarning);
        string title = realIssue || !testing ? "WARNING / TELEMETRY" : "WARNING / TEST MODE";
        string alertKey = testing ? "test" : alert ? (!string.IsNullOrEmpty(recordingWarning) ? "recording" : "orbit") : "";
        if (alertKey != lastAlertKey)
        {
            lastAlertKey = alertKey;
            pulsesRemaining = alert && enableControllerHaptics ? 3 : 0;
            nextPulse = Time.unscaledTime;
            flashStarted = alert ? Time.unscaledTime : -100f;
            if (alert) Debug.LogWarning("EOSAT " + title + ": " + currentWarning, this);
        }
        if (!enableControllerHaptics || !alert) pulsesRemaining = 0;
        if (pulsesRemaining > 0 && Time.unscaledTime >= nextPulse)
        {
            Pulse(XRNode.LeftHand);
            Pulse(XRNode.RightHand);
            pulsesRemaining--;
            nextPulse = Time.unscaledTime + .30f;
        }
        // Repeat the original soft flash at a fixed real-time cadence.
        // Smooth attack and decay; no abrupt strobe or playback-speed scaling.
        float age = Time.unscaledTime - flashStarted;
        float phase = Mathf.Repeat(Mathf.Max(0f, age), 1.25f);
        float attack = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(phase / .10f));
        float decay = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((.85f - phase) / .65f));
        float flashAlpha = !alert || age < 0f || phase >= .85f ? 0f : .18f * Mathf.Min(attack, decay);
        foreach (Hud hud in huds)
        {
            if (hud.root == null) continue;
            hud.root.gameObject.SetActive(true);
            hud.button.gameObject.SetActive(enableWarningTest);
            hud.button.interactable = enableWarningTest && replay.HasFrame && (testing || Time.unscaledTime >= nextTestAllowed);
            hud.buttonText.text = testing ? "Restore Normal Orbit" : "Test Warning System";
            hud.button.targetGraphic.color = testing ? new Color(.12f,.38f,.30f,1f) : Navy;
            hud.warningTitle.text = title;
            hud.warningText.text = currentWarning + (testing ? "\nSelect Restore Normal Orbit to clear the test." : "");
            // No lingering test banner on reset. A genuine warning stays visible.
            hud.warningGroup.alpha = alert ? Mathf.MoveTowards(hud.warningGroup.alpha, 1f, Time.unscaledDeltaTime * 5f) : 0f;
            hud.warningGroup.gameObject.SetActive(alert);
            UpdateFlash(hud, flashAlpha);
        }
    }

    private static Camera FindVrCamera(Canvas canvas)
    {
        // The VR dashboard lives below XR Origin. Prefer the actual tracked camera,
        // not the desktop Main Camera sometimes assigned as the Canvas event camera.
        for (Transform parent = canvas.transform.parent; parent != null; parent = parent.parent)
        {
            if (!parent.name.StartsWith("XR Origin", System.StringComparison.OrdinalIgnoreCase)) continue;
            Camera fallback = null;
            foreach (Camera camera in parent.GetComponentsInChildren<Camera>(true))
            {
                if (!camera.isActiveAndEnabled) continue;
                if (camera.stereoEnabled) return camera;
                if (fallback == null) fallback = camera;
            }
            if (fallback != null) return fallback;
            break;
        }
        Camera eventCamera = canvas.worldCamera;
        return eventCamera != null && eventCamera.isActiveAndEnabled && eventCamera.stereoEnabled ? eventCamera : null;
    }

    private void UpdateFlash(Hud hud, float alpha)
    {
        if (alpha <= 0f || hud.canvas == null || !hud.canvas.isActiveAndEnabled)
        {
            if (hud.flashRoot != null) hud.flashRoot.SetActive(false);
            return;
        }
        bool vr = hud.canvas.name == "SatelliteUI_VR" && hud.canvas.renderMode == RenderMode.WorldSpace;
        Camera camera = vr ? FindVrCamera(hud.canvas) : null;
        if (hud.flashRoot == null || hud.flashCamera != camera)
        {
            DestroyFlash(hud);
            hud.flashCamera = camera;
            if (camera != null)
            {
                // A head-tracked, near-camera world-space Canvas covers both eyes.
                // It is purely visual: no raycaster, collider or input handler is added.
                GameObject plane = new GameObject("EOSAT Warning Flash (VR runtime)", typeof(RectTransform), typeof(Canvas));
                plane.layer = hud.canvas.gameObject.layer;
                RectTransform rect = plane.GetComponent<RectTransform>();
                rect.SetParent(camera.transform, false);
                rect.pivot = new Vector2(.5f,.5f);
                rect.sizeDelta = new Vector2(1000f,1000f);
                Canvas overlay = plane.GetComponent<Canvas>();
                overlay.renderMode = RenderMode.WorldSpace;
                overlay.worldCamera = camera;
                overlay.sortingLayerID = hud.canvas.sortingLayerID;
                overlay.overrideSorting = true;
                overlay.sortingOrder = 30000;
                hud.flashRoot = plane;
                hud.flashImage = MakeFlashImage(rect);
            }
            else
            {
                // Desktop screen tint, or dashboard-only fallback if the XR camera isn't available.
                hud.flashImage = MakeFlashImage((RectTransform)hud.canvas.transform);
                hud.flashRoot = hud.flashImage.gameObject;
                hud.flashRoot.transform.SetAsFirstSibling();
            }
        }
        if (hud.flashCamera != null)
        {
            float distance = Mathf.Max(.30f, hud.flashCamera.nearClipPlane + .06f);
            Transform plane = hud.flashRoot.transform;
            plane.localPosition = new Vector3(0f,0f,distance);
            plane.localRotation = Quaternion.identity;
            // Oversized relative to the view frustum to cover both stereo eye offsets.
            plane.localScale = Vector3.one * (distance * 6f / 1000f);
        }
        hud.flashImage.color = new Color(1f,.23f,.23f,alpha);
        hud.flashRoot.SetActive(true);
    }

    private static Image MakeFlashImage(RectTransform parent)
    {
        RectTransform rect = MakeRect("EOSAT Warning Flash (runtime)", parent,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Image image = rect.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.color = Color.clear;
        return image;
    }

    private void DestroyFlash(Hud hud)
    {
        if (hud.flashRoot != null)
        {
            hud.flashRoot.SetActive(false);
            Destroy(hud.flashRoot);
        }
        hud.flashRoot = null;
        hud.flashImage = null;
        hud.flashCamera = null;
    }

    private void Pulse(XRNode node)
    {
        devices.Clear();
        InputDevices.GetDevicesAtXRNode(node, devices);
        foreach (InputDevice device in devices)
        {
            if (!device.isValid || !device.TryGetHapticCapabilities(out HapticCapabilities caps) || !caps.supportsImpulse) continue;
            if (device.SendHapticImpulse(0u, Mathf.Clamp01(vibrationAmplitude), .15f)) successfulHapticImpulses++;
        }
    }

    private void BindCanvases()
    {
        for (int i = huds.Count - 1; i >= 0; i--)
        {
            if (huds[i].canvas != null && huds[i].root != null) continue;
            DestroyFlash(huds[i]);
            huds.RemoveAt(i);
        }
        // Include the inactive VR canvas: it can be enabled after desktop startup.
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (canvas == null || (canvas.name != "SatelliteUI" && canvas.name != "SatelliteUI_VR")) continue;
            if (huds.Exists(h => h.canvas == canvas)) continue;
            // Reuse the existing mouse / tracked-device raycasters and EventSystem.
            // If this Canvas was cloned at runtime, remove only a stale copy of our own panel.
            Transform stale = canvas.transform.Find("EOSAT Warning System (runtime)");
            if (stale != null) { stale.gameObject.SetActive(false); Destroy(stale.gameObject); }
            Transform staleFlash = canvas.transform.Find("EOSAT Warning Flash (runtime)");
            if (staleFlash != null) { staleFlash.gameObject.SetActive(false); Destroy(staleFlash.gameObject); }
            Hud hud = BuildHud(canvas);
            huds.Add(hud);
        }
    }

    private Hud BuildHud(Canvas canvas)
    {
        // Upper-right corner below the existing top telemetry bar, clear of left dashboard and timeline.
        RectTransform root = MakeRect("EOSAT Warning System (runtime)", canvas.transform,
            new Vector2(1,1), new Vector2(1,1), new Vector2(-22,-79), new Vector2(340,184));
        root.SetAsLastSibling();
        Hud hud = new Hud { canvas = canvas, root = root };
        RectTransform buttonRect = MakeRect("Test Warning System", root, new Vector2(1,1), new Vector2(1,1), Vector2.zero, new Vector2(224,38));
        Image image = buttonRect.gameObject.AddComponent<Image>(); image.color = Navy; image.raycastTarget = true;
        Outline outline = buttonRect.gameObject.AddComponent<Outline>(); outline.effectColor = new Color(.30f,.65f,.76f,.8f); outline.effectDistance = new Vector2(1,-1);
        hud.button = buttonRect.gameObject.AddComponent<Button>();
        hud.button.targetGraphic = image;
        hud.button.navigation = new Navigation { mode = Navigation.Mode.None };
        hud.button.onClick.AddListener(ToggleWarningTest);
        hud.buttonText = Label("Button label", buttonRect, "Test Warning System", 17, TextAlignmentOptions.Center, true);
        RectTransform alert = MakeRect("Warning banner", root, new Vector2(1,1), new Vector2(1,1), new Vector2(0,-47), new Vector2(340,137));
        Image red = alert.gameObject.AddComponent<Image>(); red.color = Red; red.raycastTarget = false;
        hud.warningGroup = alert.gameObject.AddComponent<CanvasGroup>();
        hud.warningGroup.alpha = 0f; hud.warningGroup.interactable = false; hud.warningGroup.blocksRaycasts = false;
        RectTransform title = MakeRect("Title", alert, new Vector2(0,1), new Vector2(1,1), new Vector2(0,-6), new Vector2(-20,26));
        title.pivot = new Vector2(.5f,1f);
        hud.warningTitle = Label("Heading", title, "WARNING", 17, TextAlignmentOptions.MidlineLeft, true);
        RectTransform body = MakeRect("Body", alert, new Vector2(0,0), new Vector2(1,1), Vector2.zero, Vector2.zero);
        body.offsetMin = new Vector2(10,7); body.offsetMax = new Vector2(-10,-32);
        hud.warningText = Label("Message", body, "", 15, TextAlignmentOptions.TopLeft, false);
        alert.gameObject.SetActive(false);
        return hud;
    }

    private static RectTransform MakeRect(string name, Transform parent, Vector2 min, Vector2 max, Vector2 pos, Vector2 size)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.layer = parent.gameObject.layer;
        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.SetParent(parent, false); rect.anchorMin = min; rect.anchorMax = max;
        rect.pivot = new Vector2(1,1); rect.anchoredPosition = pos; rect.sizeDelta = size;
        return rect;
    }
    private static TMP_Text Label(string name, RectTransform parent, string value, float size, TextAlignmentOptions alignment, bool bold)
    {
        RectTransform rect = MakeRect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        rect.offsetMin = new Vector2(5,0); rect.offsetMax = new Vector2(-5,0);
        TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = TMP_Settings.defaultFontAsset; label.text = value; label.fontSize = size;
        label.color = White; label.alignment = alignment; label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.raycastTarget = false; label.enableAutoSizing = false;
        return label;
    }
    private void OnDisable()
    {
        pulsesRemaining = 0;
        flashStarted = -100f;
        lastAlertKey = "";
        testRequested = false;
        testBlend = 0f;
        nominalPending = false;
        orbitWarning = nominalOrbitWarning;
        foreach (Hud h in huds)
        {
            if (h.root != null) h.root.gameObject.SetActive(false);
            if (h.flashRoot != null) h.flashRoot.SetActive(false);
        }
    }
    private void OnEnable() { foreach (Hud h in huds) if (h.root != null) h.root.gameObject.SetActive(true); }
    private void OnDestroy()
    {
        foreach (Hud h in huds)
        {
            DestroyFlash(h);
            if (h.root != null) Destroy(h.root.gameObject);
        }
    }
}
