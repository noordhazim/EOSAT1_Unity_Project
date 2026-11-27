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
        if (!enableWarningTest) testRequested = false;
        testBlend = Mathf.MoveTowards(testBlend, testRequested ? 1f : 0f,
            Time.unscaledDeltaTime / Mathf.Max(.2f, testTransitionSeconds));
        if (testBlend <= 0f || nominal.sqrMagnitude < .000001f || earthRadiusUnits <= 0f || radiusKm <= 0f) return nominal;
        float offsetKm = Mathf.Max(350f, maximumAltitudeKm + 100f - altitudeKm) * testBlend;
        altitudeKm += offsetKm;
        return nominal + nominal.normalized * (offsetKm * earthRadiusUnits / radiusKm);
    }

    public void Observe(Vector3 physicalPosition, float earthRadiusUnits, float radiusKm,
        float altitudeKm, float speedKmS, float sampleGap, bool inconsistentStep)
    {
        orbitWarning = "";
        if (!Finite(altitudeKm) || !Finite(speedKmS) || !Finite(physicalPosition.x) ||
            !Finite(physicalPosition.y) || !Finite(physicalPosition.z) || earthRadiusUnits <= 0f || radiusKm <= 0f)
            orbitWarning = "Invalid orbital telemetry.";
        else if (altitudeKm < minimumAltitudeKm || altitudeKm > maximumAltitudeKm)
            orbitWarning = "Off-course altitude: " + altitudeKm.ToString("F0") + " km (expected " + minimumAltitudeKm.ToString("F0") + "–" + maximumAltitudeKm.ToString("F0") + " km).";
        else if (speedKmS < minimumSpeedKmS || speedKmS > maximumSpeedKmS)
            orbitWarning = "Abnormal orbital speed: " + speedKmS.ToString("F2") + " km/s.";
        else if (Mathf.Abs((physicalPosition.magnitude / earthRadiusUnits - 1f) * radiusKm - altitudeKm) > maximumPositionMismatchKm)
            orbitWarning = "Position and reported altitude disagree.";
        else if (inconsistentStep) orbitWarning = "Unexpected change in orbital trajectory.";
        else if (sampleGap > maximumSampleGapSeconds) orbitWarning = "Telemetry gap: " + sampleGap.ToString("F0") + " mission seconds.";
    }
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

    public void ToggleWarningTest()
    {
        if (!enableWarningTest || replay == null || !replay.HasFrame) return;
        testRequested = !testRequested;
        testButtonClicks++;
        if (!testRequested && pulsesRemaining > 0) pulsesRemaining = 0;
        Debug.Log("EOSAT warning test: " + (testRequested ? "enabled (simulated altitude fault)" : "reset requested"), this);
    }

    private void Update()
    {
        if (replay == null || !replay.isActiveAndEnabled) return;
        if (!enableWarningTest) testRequested = false;
        if (Time.unscaledTime >= nextBind)
        {
            nextBind = Time.unscaledTime + 1f;
            BindCanvases();
        }
        bool testing = IsTestActive;
        // Prefer an actual fault over a test; a reset must never hide a real recording issue.
        currentWarning = !string.IsNullOrEmpty(recordingWarning) ? recordingWarning : orbitWarning;
        bool alert = !string.IsNullOrEmpty(currentWarning);
        bool realRecordingIssue = !string.IsNullOrEmpty(recordingWarning);
        string title = realRecordingIssue || !testing ? "WARNING / TELEMETRY" : "WARNING / TEST MODE";
        // Do not re-trigger on every changing altitude value or at every playback frame.
        string alertKey = alert ? (realRecordingIssue ? "recording" : testing ? "test" : "orbit") : "";
        if (alertKey != lastAlertKey)
        {
            lastAlertKey = alertKey;
            pulsesRemaining = alert && enableControllerHaptics ? 3 : 0;
            nextPulse = Time.unscaledTime;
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
        foreach (Hud hud in huds)
        {
            if (hud.root == null) continue;
            hud.button.gameObject.SetActive(enableWarningTest);
            hud.button.interactable = enableWarningTest && replay.HasFrame;
            hud.buttonText.text = testRequested ? "Reset Warning Test" : "Test Warning System";
            hud.button.targetGraphic.color = testRequested ? new Color(.44f,.17f,.08f,1f) : Navy;
            bool show = alert || testing;
            hud.warningTitle.text = alert ? title : testRequested ? "TEST MODE / INJECTING FAULT" : "TEST MODE / RECOVERING";
            hud.warningText.text = alert ? currentWarning + (testing && !realRecordingIssue ? "\nSimulated fault • Reset to restore orbit." : "") :
                testRequested ? "Simulated altitude deviation in progress." : "Returning to recorded orbit.";
            hud.warningGroup.alpha = Mathf.MoveTowards(hud.warningGroup.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            hud.warningGroup.gameObject.SetActive(show || hud.warningGroup.alpha > 0f);
        }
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
        huds.RemoveAll(h => h.canvas == null || h.root == null);
        // Include the inactive VR canvas: it can be enabled after desktop startup.
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (canvas == null || (canvas.name != "SatelliteUI" && canvas.name != "SatelliteUI_VR")) continue;
            if (huds.Exists(h => h.canvas == canvas)) continue;
            // Reuse the existing mouse / tracked-device raycasters and EventSystem.
            // If this Canvas was cloned at runtime, remove only a stale copy of our own panel.
            Transform stale = canvas.transform.Find("EOSAT Warning System (runtime)");
            if (stale != null) { stale.gameObject.SetActive(false); Destroy(stale.gameObject); }
            Hud hud = BuildHud(canvas);
            huds.Add(hud);
        }
    }

    private Hud BuildHud(Canvas canvas)
    {
        // Upper-right corner below the existing top telemetry bar, clear of left dashboard and timeline.
        RectTransform root = MakeRect("EOSAT Warning System (runtime)", canvas.transform,
            new Vector2(1,1), new Vector2(1,1), new Vector2(-22,-79), new Vector2(340,150));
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
        RectTransform alert = MakeRect("Warning banner", root, new Vector2(1,1), new Vector2(1,1), new Vector2(0,-47), new Vector2(340,103));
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
    private void OnDisable() { pulsesRemaining = 0; foreach (Hud h in huds) if (h.root != null) h.root.gameObject.SetActive(false); }
    private void OnEnable() { foreach (Hud h in huds) if (h.root != null) h.root.gameObject.SetActive(true); }
    private void OnDestroy() { foreach (Hud h in huds) if (h.root != null) Destroy(h.root.gameObject); }
}
