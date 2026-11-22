using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// ADD-ON for the current EOSAT-1 Unity prototype.
// Does not replace the existing HUD, receiver, camera controller or CSV server.
// Put this component on SatelliteUI alongside EOSATDashboardBuilder.
public class EOSATInterfaceExtension : MonoBehaviour
{
    [Header("Existing prototype references (auto-detected if empty)")]
    public EOSATDashboardBuilder dashboard;
    public TelemetryReceiver telemetry;
    public EOSATOfficialVRBridge officialVR;
    public FourViewCameraController cameras;
    public SolarPanelController solarPanels;
    public Transform satellite;
    public Transform earth;
    public GameObject orbitPath;
    public TMP_FontAsset fontAsset;

    [Header("UI startup")]
    public bool showMainMenuOnLaunch = true;
    public string csvFileName = "sample_vr_frames.csv";

    [Header("Audio")]
    public bool interfaceAudioEnabled = true;
    public bool ambientAudioEnabled = true;
    [Range(0f, 1f)] public float interfaceVolume = 0.25f;

    [Header("Visualization")]
    [Range(0.1f, 2f)] public float axisLength = 0.8f;
    [Range(0.1f, 3f)] public float directionVectorLength = 1.4f;

    private RectTransform interfaceRoot;
    private RectTransform originalDashboardRoot;
    private RectTransform leftPanel;
    private RectTransform rightPanel;
    private GameObject mainMenu;
    private GameObject tutorialScreen;
    private GameObject settingsScreen;
    private GameObject overviewContent;
    private GameObject telemetryContent;
    private RectTransform telemetryRows;
    private TMP_Text telemetryInfo;
    private TMP_Text telemetryDetail;
    private TMP_Text overviewInfo;
    private TMP_Text tutorialCopy;
    private TMP_Text tutorialCounter;
    private TMP_Text qualityLabel;
    private TMP_Text soundLabel;
    private TMP_Text ambientLabel;
    private TMP_Text scaleLabel;
    private TMP_Text earthScaleLabel;
    private TMP_Text axesLabel;
    private TMP_Text vectorsLabel;
    private TMP_Text timestampText;
    private Button[] leftTabs = new Button[3];
    private Button[] telemetryTabs = new Button[3];
    private Button firstMenuButton;
    private Transform[] existingSatelliteElements;
    private GameObject visualAids;
    private readonly LineRenderer[] axisLines = new LineRenderer[3];
    private LineRenderer earthLine;
    private LineRenderer sunLine;
    private Material lineMaterial;
    private AudioSource effectsSource;
    private AudioSource ambientSource;
    private AudioClip clickClip;
    private AudioClip ambienceClip;
    private Vector3 originalEarthScale;
    private bool axesVisible;
    private bool vectorsVisible;
    private bool leftExpanded = true;
    private bool rightExpanded = true;
    private bool pauseSentWhileMenu;
    private bool settingsReturnToMenu;
    private bool tutorialReturnToMenu;
    private int leftTabIndex = 1; // Existing Satellite panel is the initial dashboard content.
    private int telemetryTabIndex;
    private int tutorialPage;
    private float uiScale = 1f;
    private float earthScale = 1f;
    private readonly List<double> csvMet = new List<double>();
    private readonly List<DateTimeOffset> csvDates = new List<DateTimeOffset>();
    private readonly List<CsvDetail> csvDetails = new List<CsvDetail>();
    private bool hasGroundLinkColumn;
    private bool hasLatitudeColumn;
    private bool hasLongitudeColumn;
    private bool hasWingPyColumn;
    private bool hasWingMyColumn;
    private bool hasAntennaColumn;
    private bool hasAttitudeRateColumns;
    private bool hasAocsModeColumn;

    private class CsvDetail
    {
        public double met;
        public double latitude;
        public double longitude;
        public float wingPyFraction;
        public float wingMyFraction;
        public bool antennaDeployed;
        public Vector3 rateDegS;
        public string aocsMode;
    }

    private static readonly Color Navy = Hex("011422");
    private static readonly Color NavyDeep = Hex("000B15");
    private static readonly Color Card = Hex("071D30");
    private static readonly Color ButtonColor = Hex("10283C");
    private static readonly Color SelectedColor = Hex("003C49");
    private static readonly Color Cyan = Hex("00D7ED");
    private static readonly Color TextColor = Hex("EDF5FC");
    private static readonly Color Muted = Hex("A2B4C5");
    private static readonly Color Teal = Hex("20DCC6");

    private static Color Hex(string value)
    {
        ColorUtility.TryParseHtmlString("#" + value, out Color result);
        return result;
    }

    private IEnumerator Start()
    {
        // The existing dashboard creates its runtime UI in Start().
        // Wait one frame instead of changing script execution order.
        yield return null;
        BuildExtension();
    }

    private void BuildExtension()
    {
        if (GetComponent<Canvas>() == null)
        {
            Debug.LogError("EOSATInterfaceExtension belongs on SatelliteUI (Canvas).");
            return;
        }

        if (dashboard == null) dashboard = GetComponent<EOSATDashboardBuilder>();
        if (telemetry == null) telemetry = GetComponent<TelemetryReceiver>();
        if (officialVR == null) officialVR = GetComponent<EOSATOfficialVRBridge>();
        if (cameras == null) cameras = FindFirstObjectByType<FourViewCameraController>();
        if (solarPanels == null) solarPanels = FindFirstObjectByType<SolarPanelController>();
        if (satellite == null && telemetry != null) satellite = telemetry.satellite;
        if (earth == null && cameras != null) earth = cameras.earth;
        if (orbitPath == null && dashboard != null) orbitPath = dashboard.orbitPath;
        if (fontAsset == null && dashboard != null) fontAsset = dashboard.fontAsset;
        if (fontAsset == null) fontAsset = TMP_Settings.defaultFontAsset;
        if (earth != null) originalEarthScale = earth.localScale;

        Transform built = transform.Find("EOSAT Dashboard (Generated)");
        if (built == null)
        {
            Debug.LogError("EOSATInterfaceExtension requires EOSATDashboardBuilder to create its HUD first.");
            return;
        }
        originalDashboardRoot = built as RectTransform;
        leftPanel = built.Find("Left satellite controls") as RectTransform;
        rightPanel = built.Find("Right camera controls") as RectTransform;

        // Remove an older runtime-generated extension if Play Mode script reloads.
        Transform old = transform.Find("EOSAT Interface Extension (Generated)");
        if (old != null) Destroy(old.gameObject);
        interfaceRoot = Rect("EOSAT Interface Extension (Generated)", transform, Vector2.zero,
            Vector2.one, Vector2.zero, Vector2.zero);
        interfaceRoot.SetAsLastSibling();

        ReadCsvTimestamps();
        SetupAudio();
        BuildVisualAids();
        BuildExistingPanelEnhancements();
        BuildMenu();
        BuildTutorial();
        BuildSettings();
        BuildTopLevelButtons();
        // Add gentle click feedback to the original playback/camera/wing controls too.
        foreach (Button existing in originalDashboardRoot.GetComponentsInChildren<Button>(true))
            existing.onClick.AddListener(PlayClick);

        mainMenu.SetActive(showMainMenuOnLaunch);
        if (showMainMenuOnLaunch) mainMenu.transform.SetAsLastSibling();
        tutorialScreen.SetActive(false);
        settingsScreen.SetActive(false);
        ShowLeftTab(1);
        ShowTelemetryTab(0);
        if (showMainMenuOnLaunch) Select(firstMenuButton);
        Debug.Log("EOSAT interface extension loaded; original CSV, camera, and HUD systems retained.");
    }

    private RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max,
        Vector2 offsetMin, Vector2 offsetMax)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform r = go.GetComponent<RectTransform>();
        r.anchorMin = min;
        r.anchorMax = max;
        r.offsetMin = offsetMin;
        r.offsetMax = offsetMax;
        return r;
    }

    private RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max,
        Vector2 lower, Vector2 upper, Color color, bool receivesInput = false)
    {
        RectTransform r = Rect(name, parent, min, max, lower, upper);
        Image image = r.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = receivesInput;
        return r;
    }

    private TMP_Text Label(string name, Transform parent, string content, float size,
        Color color, Vector2 min, Vector2 max, Vector2 lower, Vector2 upper,
        bool wrap = false, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        RectTransform r = Rect(name, parent, min, max, lower, upper);
        TextMeshProUGUI label = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (fontAsset != null) label.font = fontAsset;
        label.text = content;
        label.fontSize = size;
        label.color = color;
        label.alignment = align;
        label.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        return label;
    }

    private Button ButtonAt(string name, Transform parent, string title,
        Vector2 min, Vector2 max, Vector2 lower, Vector2 upper,
        Action pressed, bool active = false, float fontSize = 13f)
    {
        RectTransform r = Box(name, parent, min, max, lower, upper,
            active ? SelectedColor : ButtonColor, true);
        Button b = r.gameObject.AddComponent<Button>();
        b.targetGraphic = r.GetComponent<Image>();
        b.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        ColorBlock cb = b.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = Hex("C3F5FF");
        cb.pressedColor = Hex("83B8C5");
        cb.selectedColor = Color.white;
        b.colors = cb;
        Label("Text", r, title, fontSize, TextColor, Vector2.zero, Vector2.one,
            new Vector2(4f, 0f), new Vector2(-4f, 0f), false,
            TextAlignmentOptions.Center);
        b.onClick.AddListener(() => { PlayClick(); if (pressed != null) pressed(); });
        return b;
    }

    private static void SetButtonText(Button button, string newText)
    {
        if (button == null) return;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = newText;
    }

    private static void Highlight(Button button, bool selected)
    {
        if (button != null && button.targetGraphic != null)
            button.targetGraphic.color = selected ? SelectedColor : ButtonColor;
    }

    private void BuildExistingPanelEnhancements()
    {
        if (leftPanel != null)
        {
            Transform fake = leftPanel.Find("Tabs");
            if (fake != null) fake.gameObject.SetActive(false);
            string[] labels = { "Dashboard", "Satellite", "Telemetry" };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                leftTabs[i] = ButtonAt("HUD Tab " + labels[i], leftPanel, labels[i],
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(12f + i * 97f, -47f),
                    new Vector2(104f + i * 97f, -9f), () => ShowLeftTab(index), i == 1, 12f);
            }
            Transform[] content = {
                leftPanel.Find("Solar wings"), leftPanel.Find("Solar wing card"),
                leftPanel.Find("Antenna heading"), leftPanel.Find("Antenna card"),
                leftPanel.Find("Wing controls note")
            };
            existingSatelliteElements = content;

            RectTransform overview = Box("Dashboard overview", leftPanel,
                Vector2.zero, Vector2.one, new Vector2(14f, 16f),
                new Vector2(-14f, -64f), Card);
            Label("Overview heading", overview, "MISSION OVERVIEW", 16f, Teal,
                new Vector2(0f, 1f), Vector2.one, new Vector2(12f, -55f),
                new Vector2(-12f, -12f));
            overviewInfo = Label("Overview details", overview, "Waiting for CSV telemetry...", 14f,
                TextColor, Vector2.zero, Vector2.one, new Vector2(12f, 18f),
                new Vector2(-12f, -75f), true, TextAlignmentOptions.TopLeft);
            overviewContent = overview.gameObject;

            RectTransform telem = Box("Telemetry tabs view", leftPanel,
                Vector2.zero, Vector2.one, new Vector2(14f, 16f),
                new Vector2(-14f, -64f), Card);
            string[] subtabs = { "Orbit", "Attitude", "Status" };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                telemetryTabs[i] = ButtonAt("Telemetry " + subtabs[i], telem, subtabs[i],
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(8f + i * 94f, -52f),
                    new Vector2(95f + i * 94f, -13f), () => ShowTelemetryTab(index), i == 0, 12f);
            }
            telemetryInfo = Label("Telemetry connection", telem, "Waiting for CSV", 13f, Teal,
                new Vector2(0f, 1f), Vector2.one,
                new Vector2(12f, -91f), new Vector2(-12f, -63f));
            telemetryDetail = Label("Telemetry values", telem, "", 14f, TextColor,
                Vector2.zero, Vector2.one, new Vector2(12f, 43f),
                new Vector2(-12f, -100f), true, TextAlignmentOptions.TopLeft);
            timestampText = Label("UTC timestamp", telem, "", 12f, Muted,
                Vector2.zero, new Vector2(1f, 0f), new Vector2(12f, 11f),
                new Vector2(-12f, 40f));
            telemetryContent = telem.gameObject;
        }

        if (rightPanel != null)
        {
            Transform oldAxes = rightPanel.Find("Axes status");
            if (oldAxes != null)
            {
                Button b = oldAxes.GetComponent<Button>();
                if (b != null)
                {
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => { PlayClick(); ToggleAxes(); });
                    axesLabel = b.GetComponentInChildren<TMP_Text>();
                    if (axesLabel != null) axesLabel.text = "SPACECRAFT AXES: OFF";
                }
            }
            // Keep the existing orbit path button; share its row with a vectors toggle.
            Transform orbitButton = rightPanel.Find("Orbit toggle");
            if (orbitButton != null)
            {
                RectTransform r = orbitButton as RectTransform;
                if (r != null)
                {
                    r.anchorMin = new Vector2(0f, 1f);
                    r.anchorMax = new Vector2(.5f, 1f);
                    r.offsetMin = new Vector2(16f, -258f);
                    r.offsetMax = new Vector2(-5f, -217f);
                    Button b = r.GetComponent<Button>();
                    SetButtonText(b, "ORBIT ON/OFF");
                }
            }
            Button vectorsButton = ButtonAt("Directional vectors toggle", rightPanel,
                "VECTORS OFF", new Vector2(.5f, 1f), Vector2.one,
                new Vector2(5f, -258f), new Vector2(-16f, -217f), ToggleVectors, false, 12f);
            vectorsLabel = vectorsButton.GetComponentInChildren<TMP_Text>();
        }

        RectTransform bottom = originalDashboardRoot != null
            ? originalDashboardRoot.Find("Bottom playback bar") as RectTransform : null;
        if (bottom != null)
        {
            RectTransform timeline = bottom.Find("Seek timeline") as RectTransform;
            if (timeline != null)
                timeline.offsetMin = new Vector2(460f, timeline.offsetMin.y);
            ButtonAt("Restart CSV Playback", bottom, "RESTART",
                Vector2.zero, new Vector2(0f, 1f), new Vector2(386f, 11f),
                new Vector2(452f, -11f), () =>
                {
                    if (officialVR != null && officialVR.IsOfficial) officialVR.RestartPlayback();
                    else if (telemetry != null) telemetry.RestartPlayback();
                }, false, 11f);
        }
    }

    private void BuildTopLevelButtons()
    {
        ButtonAt("Menu shortcut", interfaceRoot, "MENU", Vector2.one, Vector2.one,
            new Vector2(-100f, -110f), new Vector2(-26f, -77f), OpenMainMenu, false, 12f);
        ButtonAt("Help shortcut", interfaceRoot, "?", Vector2.one, Vector2.one,
            new Vector2(-122f, -75f), new Vector2(-96f, -48f), () => OpenTutorial(false), false, 15f);
        ButtonAt("Settings shortcut", interfaceRoot, "SETTINGS",
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(21f, -557f), new Vector2(144f, -521f),
            () => OpenSettings(false), false, 12f);
        ButtonAt("Zoom minus", interfaceRoot, "ZOOM -",
            Vector2.one, Vector2.one, new Vector2(-333f, -517f),
            new Vector2(-222f, -482f), () => { if (cameras != null) cameras.ZoomOut(); });
        ButtonAt("Zoom plus", interfaceRoot, "ZOOM +",
            Vector2.one, Vector2.one, new Vector2(-212f, -517f),
            new Vector2(-101f, -482f), () => { if (cameras != null) cameras.ZoomIn(); });
        ButtonAt("Toggle left panel", interfaceRoot, "<",
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(339f, -123f), new Vector2(369f, -92f),
            () => { leftExpanded = !leftExpanded; if (leftPanel != null) leftPanel.gameObject.SetActive(leftExpanded); });
        ButtonAt("Toggle right panel", interfaceRoot, ">",
            Vector2.one, Vector2.one,
            new Vector2(-369f, -123f), new Vector2(-339f, -92f),
            () => { rightExpanded = !rightExpanded; if (rightPanel != null) rightPanel.gameObject.SetActive(rightExpanded); });
    }

    private void ShowLeftTab(int index)
    {
        leftTabIndex = index;
        bool satelliteTab = index == 1;
        if (existingSatelliteElements != null)
            foreach (Transform child in existingSatelliteElements)
                if (child != null) child.gameObject.SetActive(satelliteTab);
        if (overviewContent != null) overviewContent.SetActive(index == 0);
        if (telemetryContent != null) telemetryContent.SetActive(index == 2);
        for (int i = 0; i < leftTabs.Length; i++) Highlight(leftTabs[i], i == index);
    }

    private void ShowTelemetryTab(int index)
    {
        telemetryTabIndex = index;
        for (int i = 0; i < telemetryTabs.Length; i++) Highlight(telemetryTabs[i], i == index);
        RefreshTelemetryText();
    }

    private void BuildMenu()
    {
        RectTransform cover = Box("EOSAT Main Menu", interfaceRoot,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(.002f, .012f, .03f, .96f), true);
        mainMenu = cover.gameObject;
        RectTransform card = Box("Main menu content", cover,
            new Vector2(.5f, .5f), new Vector2(.5f, .5f),
            new Vector2(-255f, -258f), new Vector2(255f, 258f), Navy);
        Label("Main Title", card, "EOSAT-1", 40f, TextColor,
            new Vector2(0f, 1f), Vector2.one, new Vector2(20f, -98f),
            new Vector2(-20f, -40f), false, TextAlignmentOptions.Center);
        Label("Main Subtitle", card, "SATELLITE ATTITUDE VISUALIZER", 16f, Cyan,
            new Vector2(0f, 1f), Vector2.one, new Vector2(20f, -141f),
            new Vector2(-20f, -105f), false, TextAlignmentOptions.Center);
        string[] titles = { "START SIMULATION", "TUTORIAL", "SETTINGS", "EXIT" };
        Action[] actions = { StartSimulation, () => OpenTutorial(true),
            () => OpenSettings(true), ExitSimulation };
        for (int i = 0; i < titles.Length; i++)
        {
            Button b = ButtonAt("Main " + titles[i], card, titles[i],
                new Vector2(.5f, 1f), new Vector2(.5f, 1f),
                new Vector2(-178f, -198f - i * 68f),
                new Vector2(178f, -148f - i * 68f), actions[i], i == 0, 16f);
            if (i == 0) firstMenuButton = b;
        }
        Label("Menu footer", card, "Client smo-vr/1 or local CSV  |  Four views  |  VR-ready controls",
            12f, Muted, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(12f, 12f), new Vector2(-12f, 45f),
            false, TextAlignmentOptions.Center);
    }

    private readonly string[] tutorialPages =
    {
        "WELCOME TO EOSAT-1\n\nChoose the original CSV replay, the client's supplied sample or a live simulator connection in the inspector. The headset visualises simulator truth; it does not command the satellite directly.\n\nChoose START SIMULATION to begin.",
        "PLAYBACK CONTROLS\n\nIn either local replay mode: Play/Pause, Restart, 1x/20x/40x and the timeline operate on the recorded mission. T+ is mission elapsed time.\n\nOfficial live simulator mode is READ ONLY: the real flight director controls the clock, not the headset.",
        "FOUR CAMERA VIEWS\n\nEARTH is the imager-facing +Z body deck; it turns with spacecraft attitude and points at Earth in nominal mode. SUN follows the simulated Sun. PAYLOAD views the body externally. SOLAR PANELS uses the fixed panel face.\n\nIn official mode the spacecraft pose follows the client quaternion, not an invented animation.",
        "DATA AND VISUAL AIDS\n\nOrbit / Attitude / Satellite Status read the current source. +Y and -Y wings use separate fractions and stay fixed once deployed; never animate the SADA angle. Antenna and ground-link states come from the simulator. Toggle AXES, VECTORS and ORBIT; use ZOOM +/-.\n\nDeployment requests on channel 3 require flight-director approval.",
        "CONTROLLER GUIDE\n\nDESKTOP: click a button or use Tab + Enter; Space = pause, R = restart, keys 1-4 = camera views, M = menu, H = help, Escape = back.\n\nVR: use the controller's pointer and Select/Trigger for UI buttons once the scene has an XR UI input module and tracked-device raycasters. Suggested bindings: primary trigger = select, B/secondary = back, stick = navigate. Actual VR bindings still require the project's XR setup and headset testing."
    };

    private void BuildTutorial()
    {
        RectTransform cover = Box("EOSAT Tutorial Overlay", interfaceRoot,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(.002f, .010f, .026f, .96f), true);
        tutorialScreen = cover.gameObject;
        RectTransform card = Box("Tutorial content", cover,
            new Vector2(.5f, .5f), new Vector2(.5f, .5f),
            new Vector2(-390f, -275f), new Vector2(390f, 275f), Navy);
        Label("Help heading", card, "EOSAT-1  |  QUICK TUTORIAL", 23f, Cyan,
            new Vector2(0f, 1f), Vector2.one, new Vector2(24f, -66f), new Vector2(-24f, -22f));
        tutorialCopy = Label("Instructions", card, tutorialPages[0], 21f, TextColor,
            Vector2.zero, Vector2.one, new Vector2(30f, 110f),
            new Vector2(-30f, -95f), true, TextAlignmentOptions.TopLeft);
        tutorialCounter = Label("Page number", card, "1 / 5", 14f, Muted,
            new Vector2(.45f, 0f), new Vector2(.55f, 0f),
            new Vector2(0f, 40f), new Vector2(0f, 83f),
            false, TextAlignmentOptions.Center);
        ButtonAt("Previous tutorial page", card, "BACK", Vector2.zero, new Vector2(0f, 0f),
            new Vector2(30f, 24f), new Vector2(150f, 77f), PrevTutorial);
        ButtonAt("Next tutorial page", card, "NEXT", new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-150f, 24f), new Vector2(-30f, 77f), NextTutorial);
        ButtonAt("Close tutorial", card, "CLOSE", new Vector2(1f, 1f), Vector2.one,
            new Vector2(-135f, -67f), new Vector2(-25f, -22f), CloseTutorial);
    }

    private void OpenTutorial(bool fromMenu)
    {
        tutorialReturnToMenu = fromMenu || (mainMenu != null && mainMenu.activeSelf);
        tutorialPage = 0;
        RefreshTutorial();
        tutorialScreen.SetActive(true);
        tutorialScreen.transform.SetAsLastSibling();
    }
    private void RefreshTutorial()
    {
        if (tutorialCopy != null) tutorialCopy.text = tutorialPages[Mathf.Clamp(tutorialPage, 0, tutorialPages.Length - 1)];
        if (tutorialCounter != null) tutorialCounter.text = (tutorialPage + 1) + " / " + tutorialPages.Length;
    }
    private void PrevTutorial() { tutorialPage = Mathf.Max(0, tutorialPage - 1); RefreshTutorial(); }
    private void NextTutorial()
    {
        if (tutorialPage >= tutorialPages.Length - 1) CloseTutorial();
        else { tutorialPage++; RefreshTutorial(); }
    }
    private void CloseTutorial()
    {
        if (tutorialScreen != null) tutorialScreen.SetActive(false);
        if (tutorialReturnToMenu && mainMenu != null)
        {
            mainMenu.SetActive(true);
            mainMenu.transform.SetAsLastSibling();
        }
    }

    private void BuildSettings()
    {
        RectTransform cover = Box("EOSAT Settings Overlay", interfaceRoot,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(.002f, .010f, .026f, .95f), true);
        settingsScreen = cover.gameObject;
        RectTransform card = Box("Settings content", cover,
            new Vector2(.5f, .5f), new Vector2(.5f, .5f),
            new Vector2(-345f, -315f), new Vector2(345f, 315f), Navy);
        Label("Settings title", card, "SETTINGS", 24f, Cyan,
            new Vector2(0f, 1f), Vector2.one, new Vector2(25f, -67f), new Vector2(-25f, -15f));
        qualityLabel = Label("Graphics quality", card, "Graphics quality", 17f, TextColor,
            new Vector2(0f, 1f), Vector2.one,
            new Vector2(26f, -116f), new Vector2(-26f, -77f));
        ButtonAt("Previous quality", card, "-", Vector2.one, Vector2.one,
            new Vector2(-154f, -115f), new Vector2(-111f, -79f), () => ChangeQuality(-1));
        ButtonAt("Next quality", card, "+", Vector2.one, Vector2.one,
            new Vector2(-101f, -115f), new Vector2(-58f, -79f), () => ChangeQuality(1));

        soundLabel = Label("Sound toggle label", card, "Audio: ON", 17f, TextColor,
            new Vector2(0f, 1f), Vector2.one, new Vector2(26f, -174f),
            new Vector2(-200f, -135f));
        ButtonAt("Toggle sound", card, "ON / OFF", Vector2.one, Vector2.one,
            new Vector2(-185f, -169f), new Vector2(-32f, -135f),
            () => { interfaceAudioEnabled = !interfaceAudioEnabled; ApplyAudio(); });
        Label("Volume title", card, "Interface volume", 15f, Muted,
            new Vector2(0f, 1f), Vector2.one, new Vector2(27f, -218f),
            new Vector2(-30f, -185f));
        CreateSlider("Volume slider", card, new Vector2(30f, -258f),
            new Vector2(-30f, -230f), 0f, 1f, interfaceVolume,
            value => { interfaceVolume = value; ApplyAudio(); });
        ambientLabel = Label("Ambient status", card, "Ambient sound: ON", 16f, TextColor,
            new Vector2(0f, 1f), Vector2.one, new Vector2(26f, -310f),
            new Vector2(-210f, -269f));
        ButtonAt("Toggle ambient sound", card, "ON / OFF", Vector2.one, Vector2.one,
            new Vector2(-185f, -307f), new Vector2(-32f, -272f),
            () => { ambientAudioEnabled = !ambientAudioEnabled; ApplyAudio(); });
        scaleLabel = Label("UI scale", card, "UI size: 100%", 16f, TextColor,
            new Vector2(0f, 1f), Vector2.one, new Vector2(26f, -372f),
            new Vector2(-210f, -330f));
        ButtonAt("UI smaller", card, "-", Vector2.one, Vector2.one,
            new Vector2(-153f, -371f), new Vector2(-110f, -336f), () => AdjustUiScale(-.05f));
        ButtonAt("UI larger", card, "+", Vector2.one, Vector2.one,
            new Vector2(-99f, -371f), new Vector2(-56f, -336f), () => AdjustUiScale(.05f));
        earthScaleLabel = Label("Earth visual size", card, "Earth visual size: 100%", 16f,
            TextColor, new Vector2(0f, 1f), Vector2.one,
            new Vector2(26f, -434f), new Vector2(-210f, -391f));
        ButtonAt("Earth smaller", card, "-", Vector2.one, Vector2.one,
            new Vector2(-153f, -433f), new Vector2(-110f, -397f), () => AdjustEarthScale(-.025f));
        ButtonAt("Earth larger", card, "+", Vector2.one, Vector2.one,
            new Vector2(-99f, -433f), new Vector2(-56f, -397f), () => AdjustEarthScale(.025f));
        Label("Settings note", card,
            "Earth size changes only the displayed globe, not CSV coordinates.\nUse 100% for physically representative orbit geometry.",
            13f, Muted, new Vector2(0f, 1f), Vector2.one,
            new Vector2(26f, -512f), new Vector2(-26f, -451f), true);
        ButtonAt("Close settings", card, "BACK", new Vector2(.5f, 0f),
            new Vector2(.5f, 0f), new Vector2(-100f, 24f), new Vector2(100f, 77f), CloseSettings);
        RefreshSettings();
    }

    private Slider CreateSlider(string name, Transform parent,
        Vector2 lower, Vector2 upper, float min, float max, float initial, Action<float> changed)
    {
        RectTransform r = Rect(name, parent, new Vector2(0f, 1f), Vector2.one, lower, upper);
        Slider slider = r.gameObject.AddComponent<Slider>();
        RectTransform track = Box("Track", r, new Vector2(0f, .5f), new Vector2(1f, .5f),
            new Vector2(0f, -3f), new Vector2(0f, 3f), ButtonColor);
        RectTransform fill = Box("Fill", r, new Vector2(0f, .5f), new Vector2(0f, .5f),
            new Vector2(0f, -3f), new Vector2(0f, 3f), Cyan);
        RectTransform knob = Box("Handle", r, new Vector2(0f, .5f),
            new Vector2(0f, .5f), new Vector2(-7f, -10f), new Vector2(7f, 10f), TextColor, true);
        slider.fillRect = fill;
        slider.handleRect = knob;
        slider.targetGraphic = knob.GetComponent<Image>();
        slider.minValue = min;
        slider.maxValue = max;
        slider.SetValueWithoutNotify(initial);
        slider.onValueChanged.AddListener(value => { if (changed != null) changed(value); });
        return slider;
    }

    private void OpenSettings(bool fromMenu)
    {
        settingsReturnToMenu = fromMenu || (mainMenu != null && mainMenu.activeSelf);
        RefreshSettings();
        settingsScreen.SetActive(true);
        settingsScreen.transform.SetAsLastSibling();
    }
    private void CloseSettings()
    {
        if (settingsScreen != null) settingsScreen.SetActive(false);
        if (settingsReturnToMenu && mainMenu != null)
        {
            mainMenu.SetActive(true);
            mainMenu.transform.SetAsLastSibling();
        }
    }
    private void RefreshSettings()
    {
        string[] names = QualitySettings.names;
        if (qualityLabel != null)
            qualityLabel.text = "Graphics: " + (names.Length == 0 ? "Default" :
                names[Mathf.Clamp(QualitySettings.GetQualityLevel(), 0, names.Length - 1)]);
        if (soundLabel != null) soundLabel.text = "Interface audio: " + (interfaceAudioEnabled ? "ON" : "OFF");
        if (ambientLabel != null) ambientLabel.text = "Ambient sound: " + (ambientAudioEnabled ? "ON" : "OFF");
        if (scaleLabel != null) scaleLabel.text = "UI size: " + Mathf.RoundToInt(uiScale * 100f) + "%";
        if (earthScaleLabel != null) earthScaleLabel.text = "Earth visual size: " + Mathf.RoundToInt(earthScale * 100f) + "%";
    }
    private void ChangeQuality(int delta)
    {
        string[] names = QualitySettings.names;
        if (names.Length == 0) return;
        int index = (QualitySettings.GetQualityLevel() + delta + names.Length) % names.Length;
        QualitySettings.SetQualityLevel(index, true);
        RefreshSettings();
    }
    private void AdjustUiScale(float change)
    {
        uiScale = Mathf.Clamp(uiScale + change, .85f, 1.15f);
        if (originalDashboardRoot != null) originalDashboardRoot.localScale = Vector3.one * uiScale;
        RefreshSettings();
    }
    private void AdjustEarthScale(float change)
    {
        earthScale = Mathf.Clamp(earthScale + change, .9f, 1.05f);
        if (earth != null) earth.localScale = originalEarthScale * earthScale;
        RefreshSettings();
    }

    private void StartSimulation()
    {
        if (mainMenu != null) mainMenu.SetActive(false);
        pauseSentWhileMenu = false;
        if (officialVR != null && officialVR.IsOfficial && officialVR.CanControlPlayback)
            officialVR.SetPaused(false);
        else if (telemetry != null && telemetry.IsConnected) telemetry.SetPaused(false);
        if (!leftExpanded && leftPanel != null) leftPanel.gameObject.SetActive(false);
    }
    private void OpenMainMenu()
    {
        if (mainMenu == null) return;
        if (settingsScreen != null) settingsScreen.SetActive(false);
        if (tutorialScreen != null) tutorialScreen.SetActive(false);
        mainMenu.SetActive(true);
        mainMenu.transform.SetAsLastSibling();
        pauseSentWhileMenu = false;
        Select(firstMenuButton);
    }
    private void ExitSimulation()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
    private void Select(Button button)
    {
        if (EventSystem.current != null && button != null)
            EventSystem.current.SetSelectedGameObject(button.gameObject);
    }

    private void SetupAudio()
    {
        effectsSource = gameObject.AddComponent<AudioSource>();
        effectsSource.playOnAwake = false;
        effectsSource.spatialBlend = 0f;
        ambientSource = gameObject.AddComponent<AudioSource>();
        ambientSource.playOnAwake = false;
        ambientSource.spatialBlend = 0f;
        ambientSource.loop = true;
        clickClip = MakeTone("EOSAT UI click", 660f, .075f);
        ambienceClip = MakeAmbient();
        ambientSource.clip = ambienceClip;
        ambientSource.Play();
        ApplyAudio();
    }
    private AudioClip MakeTone(string name, float frequency, float duration)
    {
        const int hz = 22050;
        int length = Mathf.RoundToInt(hz * duration);
        AudioClip clip = AudioClip.Create(name, length, 1, hz, false);
        float[] pcm = new float[length];
        for (int i = 0; i < length; i++)
        {
            float t = (float)i / hz;
            float envelope = Mathf.Pow(1f - (float)i / length, 2f);
            pcm[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * .22f * envelope;
        }
        clip.SetData(pcm, 0);
        return clip;
    }
    private AudioClip MakeAmbient()
    {
        const int hz = 11025;
        int length = hz * 4;
        AudioClip clip = AudioClip.Create("EOSAT original soft ambient", length, 1, hz, false);
        float[] pcm = new float[length];
        for (int i = 0; i < length; i++)
        {
            float t = (float)i / hz;
            // Integer-cycle components make this 4-second drone loop seamlessly.
            pcm[i] = .045f * Mathf.Sin(2f * Mathf.PI * 55f * t)
                   + .018f * Mathf.Sin(2f * Mathf.PI * 82.5f * t)
                   + .01f * Mathf.Sin(2f * Mathf.PI * 110f * t);
        }
        clip.SetData(pcm, 0);
        return clip;
    }
    private void ApplyAudio()
    {
        if (effectsSource != null) effectsSource.volume = interfaceAudioEnabled ? interfaceVolume : 0f;
        if (ambientSource != null)
            ambientSource.volume = interfaceAudioEnabled && ambientAudioEnabled ? interfaceVolume * .22f : 0f;
        RefreshSettings();
    }
    private void PlayClick()
    {
        if (interfaceAudioEnabled && effectsSource != null && clickClip != null)
            effectsSource.PlayOneShot(clickClip);
    }

    private void BuildVisualAids()
    {
        if (satellite == null) return;
        visualAids = new GameObject("EOSAT UI Coordinate Aids");
        visualAids.transform.SetParent(satellite, false);
        Shader lineShader = Shader.Find("Sprites/Default");
        if (lineShader == null) lineShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (lineShader != null) lineMaterial = new Material(lineShader);
        Color[] colors = { Color.red, Color.green, Color.blue };
        for (int i = 0; i < 3; i++)
        {
            Vector3 end = i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
            axisLines[i] = MakeLine("Axis " + "XYZ"[i], visualAids.transform, colors[i], .018f, false);
            axisLines[i].SetPosition(0, Vector3.zero);
            axisLines[i].SetPosition(1, end * axisLength);
            axisLines[i].gameObject.SetActive(false);
        }
        earthLine = MakeLine("Earth direction", visualAids.transform, Cyan, .017f, true);
        sunLine = MakeLine("Sun direction", visualAids.transform, Hex("FFC933"), .017f, true);
        earthLine.gameObject.SetActive(false);
        sunLine.gameObject.SetActive(false);
    }
    private LineRenderer MakeLine(string name, Transform parent, Color color, float width, bool worldSpace)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        LineRenderer line = obj.AddComponent<LineRenderer>();
        line.useWorldSpace = worldSpace;
        line.positionCount = 2;
        line.startWidth = width;
        line.endWidth = width;
        line.startColor = color;
        line.endColor = color;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (lineMaterial != null) line.sharedMaterial = lineMaterial;
        return line;
    }
    private void ToggleAxes()
    {
        axesVisible = !axesVisible;
        foreach (LineRenderer line in axisLines)
            if (line != null) line.gameObject.SetActive(axesVisible);
        if (axesLabel != null) axesLabel.text = "SPACECRAFT AXES: " + (axesVisible ? "ON" : "OFF");
    }
    private void ToggleVectors()
    {
        vectorsVisible = !vectorsVisible;
        if (earthLine != null) earthLine.gameObject.SetActive(vectorsVisible);
        if (sunLine != null) sunLine.gameObject.SetActive(vectorsVisible);
        if (vectorsLabel != null) vectorsLabel.text = vectorsVisible ? "VECTORS ON" : "VECTORS OFF";
    }
    private void UpdateVectors()
    {
        if (!vectorsVisible || satellite == null) return;
        Vector3 p = satellite.position;
        if (earthLine != null && earth != null)
        {
            Vector3 dir = (earth.position - p).normalized;
            earthLine.SetPosition(0, p);
            earthLine.SetPosition(1, p + dir * directionVectorLength);
        }
        Vector3 actualSun = officialVR != null && officialVR.IsOfficial ? officialVR.SunDirection :
            telemetry != null ? telemetry.SunDirection : Vector3.zero;
        if (sunLine != null && actualSun.sqrMagnitude > .001f)
        {
            sunLine.gameObject.SetActive(true);
            sunLine.SetPosition(0, p);
            sunLine.SetPosition(1, p + actualSun.normalized * directionVectorLength);
        }
        else if (sunLine != null) sunLine.gameObject.SetActive(false);
    }

    private void ReadCsvTimestamps()
    {
        csvMet.Clear();
        csvDates.Clear();
        csvDetails.Clear();
        try
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Telemetry", csvFileName));
            if (!File.Exists(path)) return;
            using (StreamReader reader = new StreamReader(path))
            {
                string header = reader.ReadLine();
                if (header == null) return;
                string[] names = header.Split(',');
                int metCol = Array.IndexOf(names, "met_s");
                int timeCol = Array.IndexOf(names, "sim_time");
                int latCol = Array.IndexOf(names, "orbit_lat_deg");
                int lonCol = Array.IndexOf(names, "orbit_lon_deg");
                int pyCol = Array.IndexOf(names, "deploy_wing_py_fraction");
                int myCol = Array.IndexOf(names, "deploy_wing_my_fraction");
                int antCol = Array.IndexOf(names, "deploy_antenna_deployed");
                int rxCol = Array.IndexOf(names, "attitude_rate_body_deg_s_x");
                int ryCol = Array.IndexOf(names, "attitude_rate_body_deg_s_y");
                int rzCol = Array.IndexOf(names, "attitude_rate_body_deg_s_z");
                int aocsCol = Array.IndexOf(names, "attitude_aocs_mode");
                hasGroundLinkColumn = Array.IndexOf(names, "mission_in_contact") >= 0;
                hasLatitudeColumn = latCol >= 0;
                hasLongitudeColumn = lonCol >= 0;
                hasWingPyColumn = pyCol >= 0;
                hasWingMyColumn = myCol >= 0;
                hasAntennaColumn = antCol >= 0;
                hasAttitudeRateColumns = rxCol >= 0 && ryCol >= 0 && rzCol >= 0;
                hasAocsModeColumn = aocsCol >= 0;
                if (metCol < 0 || timeCol < 0) return;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] fields = line.Split(',');
                    if (fields.Length <= Mathf.Max(metCol, timeCol)) continue;
                    if (!double.TryParse(fields[metCol], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out double met)) continue;
                    if (!DateTimeOffset.TryParse(fields[timeCol], CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal, out DateTimeOffset stamp)) continue;
                    csvMet.Add(met);
                    csvDates.Add(stamp.ToUniversalTime());
                    CsvDetail detail = new CsvDetail();
                    detail.met = met;
                    detail.latitude = ReadCsvNumber(fields, latCol);
                    detail.longitude = ReadCsvNumber(fields, lonCol);
                    detail.wingPyFraction = (float)ReadCsvNumber(fields, pyCol);
                    detail.wingMyFraction = (float)ReadCsvNumber(fields, myCol);
                    detail.antennaDeployed = ReadCsvBool(fields, antCol);
                    detail.rateDegS = new Vector3((float)ReadCsvNumber(fields, rxCol),
                        (float)ReadCsvNumber(fields, ryCol), (float)ReadCsvNumber(fields, rzCol));
                    detail.aocsMode = aocsCol >= 0 && aocsCol < fields.Length ? fields[aocsCol] : "";
                    csvDetails.Add(detail);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("EOSAT timestamp read skipped: " + ex.Message);
        }
    }
    private static double ReadCsvNumber(string[] fields, int index)
    {
        if (index < 0 || index >= fields.Length) return 0d;
        return double.TryParse(fields[index], NumberStyles.Float, CultureInfo.InvariantCulture,
            out double result) ? result : 0d;
    }
    private static bool ReadCsvBool(string[] fields, int index)
    {
        if (index < 0 || index >= fields.Length) return false;
        string v = fields[index].Trim().ToLowerInvariant();
        return v == "1" || v == "true" || v == "yes" || v == "1.0";
    }
    private CsvDetail GetCsvDetail(double missionTime)
    {
        if (csvMet.Count == 0 || csvDetails.Count != csvMet.Count) return null;
        int position = csvMet.BinarySearch(missionTime);
        if (position < 0) position = Math.Max(0, Math.Min(csvMet.Count - 1, (~position) - 1));
        return csvDetails[position];
    }

    private string CsvTimestamp(double missionTime)
    {
        if (csvMet.Count == 0 || csvMet.Count != csvDates.Count) return null;
        int i = csvMet.BinarySearch(missionTime);
        if (i >= 0) return csvDates[i].UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        int next = ~i;
        if (next == 0) return csvDates[0].UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        if (next >= csvMet.Count) return csvDates[csvDates.Count - 1].UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        int prev = next - 1;
        double duration = csvMet[next] - csvMet[prev];
        double fraction = duration <= 0.0 ? 0.0 : (missionTime - csvMet[prev]) / duration;
        double tickDelta = csvDates[next].UtcDateTime.Ticks - csvDates[prev].UtcDateTime.Ticks;
        long tick = csvDates[prev].UtcDateTime.Ticks + (long)Math.Round(tickDelta * fraction);
        return new DateTime(tick, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
    }

    private void LateUpdate()
    {
        // The existing builder runs in Update and can display demo ALT / VEL / SUN
        // while no CSV packet is present. Keep those fields hidden until real data arrives.
        if (originalDashboardRoot == null || telemetry == null) return;
        Transform top = originalDashboardRoot.Find("Top telemetry bar");
        if (top == null) return;
        bool available = officialVR != null && officialVR.IsOfficial ? officialVR.HasFrame :
            telemetry.HasTelemetry && telemetry.IsConnected;
        foreach (string fieldName in new[] { "Altitude", "Velocity", "Sunlight" })
        {
            Transform row = top.Find(fieldName);
            if (row != null && row.gameObject.activeSelf != available)
                row.gameObject.SetActive(available);
        }
    }

    private void Update()
    {
        if (interfaceRoot == null) return;
        if (mainMenu != null && mainMenu.activeSelf)
        {
            if (officialVR != null && officialVR.IsOfficial && officialVR.CanControlPlayback && !pauseSentWhileMenu)
            {
                officialVR.SetPaused(true);
                pauseSentWhileMenu = true;
            }
            else if (telemetry != null && telemetry.IsConnected && !pauseSentWhileMenu)
            {
                telemetry.SetPaused(true);
                pauseSentWhileMenu = true;
            }
        }
        else pauseSentWhileMenu = false;
        RefreshTelemetryText();
        UpdateVectors();

        // Keyboard/gamepad desktop fallback. XR tracked controllers still need XR UI bindings.
        if (Input.GetKeyDown(KeyCode.M)) OpenMainMenu();
        if (Input.GetKeyDown(KeyCode.H)) OpenTutorial(false);
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.JoystickButton1)) Back();
        if (IsModalOpen()) return;
        if (Input.GetKeyDown(KeyCode.Space))
        {
            if (officialVR != null && officialVR.IsOfficial) officialVR.TogglePause();
            else if (telemetry != null) telemetry.TogglePause();
        }
        if (Input.GetKeyDown(KeyCode.R))
        {
            if (officialVR != null && officialVR.IsOfficial) officialVR.RestartPlayback();
            else if (telemetry != null) telemetry.RestartPlayback();
        }
        if (cameras != null)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) cameras.ShowEarth();
            if (Input.GetKeyDown(KeyCode.Alpha2)) cameras.ShowSun();
            if (Input.GetKeyDown(KeyCode.Alpha3)) cameras.ShowPayload();
            if (Input.GetKeyDown(KeyCode.Alpha4)) cameras.ShowSolarPanels();
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) cameras.ZoomIn();
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) cameras.ZoomOut();
        }
    }

    private bool IsModalOpen()
    {
        return (mainMenu != null && mainMenu.activeSelf) ||
               (settingsScreen != null && settingsScreen.activeSelf) ||
               (tutorialScreen != null && tutorialScreen.activeSelf);
    }
    private void Back()
    {
        if (settingsScreen != null && settingsScreen.activeSelf) CloseSettings();
        else if (tutorialScreen != null && tutorialScreen.activeSelf) CloseTutorial();
        else OpenMainMenu();
    }
    public void VRSelect()
    {
        if (EventSystem.current == null || EventSystem.current.currentSelectedGameObject == null) return;
        Button selectedButton = EventSystem.current.currentSelectedGameObject.GetComponent<Button>();
        if (selectedButton != null && selectedButton.interactable) selectedButton.onClick.Invoke();
    }
    public void VRBack() { Back(); }
    public void VRNextCamera() { if (cameras != null) cameras.NextView(); }
    public void VRTogglePause()
    {
        if (officialVR != null && officialVR.IsOfficial) officialVR.TogglePause();
        else if (telemetry != null) telemetry.TogglePause();
    }
    public void VROpenMenu() { OpenMainMenu(); }

    private void RefreshTelemetryText()
    {
        if (telemetryInfo == null || telemetryDetail == null || overviewInfo == null || telemetry == null) return;
        if (officialVR != null && officialVR.IsOfficial)
        {
            bool ready = officialVR.HasFrame;
            telemetryInfo.text = officialVR.IsLive ? "LIVE CLIENT STATE · smo-vr/1" : "CLIENT SAMPLE REPLAY";
            telemetryInfo.color = ready ? Teal : Muted;
            if (!ready)
            {
                telemetryDetail.text = "Waiting for the client's valid smo-vr/1 state messages.";
                overviewInfo.text = "Client interface source selected; no valid frames yet.";
                if (timestampText != null) timestampText.gameObject.SetActive(false);
                return;
            }
            System.Text.StringBuilder detail = new System.Text.StringBuilder();
            if (telemetryTabIndex == 0)
            {
                detail.AppendLine("ORBIT · CLIENT STATE").AppendLine();
                detail.AppendLine("MET: " + FormatMET(officialVR.CurrentMET));
                detail.AppendLine("ALT: " + officialVR.AltitudeKm.ToString("F1") + " km");
                detail.AppendLine("VEL: " + officialVR.VelocityKmS.ToString("F2") + " km/s");
                detail.AppendLine("LAT/LON: " + officialVR.Latitude.ToString("F2") + " / " + officialVR.Longitude.ToString("F2"));
                detail.AppendLine("CONTACT: " + (officialVR.GroundContact ? officialVR.GroundStation : "NO LINK"));
            }
            else if (telemetryTabIndex == 1)
            {
                detail.AppendLine("ATTITUDE · CLIENT STATE").AppendLine();
                detail.AppendLine("AOCS: " + officialVR.AocsMode);
                detail.AppendLine("PHASE: " + officialVR.MissionPhase);
                detail.AppendLine("SUN: " + (officialVR.InEclipse ? "ECLIPSE" : "SUNLIGHT"));
                detail.AppendLine("CAMERA: BODY +Z / NADIR");
            }
            else
            {
                detail.AppendLine("SATELLITE · CLIENT STATE").AppendLine();
                detail.AppendLine("WING +Y: " + officialVR.WingPyState + " " + (officialVR.WingPyFraction * 100f).ToString("F0") + "%");
                detail.AppendLine("WING -Y: " + officialVR.WingMyState + " " + (officialVR.WingMyFraction * 100f).ToString("F0") + "%");
                detail.AppendLine("ANTENNA: " + officialVR.AntennaState);
                if (officialVR.HasPower)
                {
                    detail.AppendLine("BUS: " + officialVR.BusVoltageV.ToString("F1") + " V");
                    detail.AppendLine("POWER: " + officialVR.GeneratedWatts.ToString("F1") + " / " +
                        officialVR.ConsumedWatts.ToString("F1") + " W");
                    if (officialVR.HasBatteryCharge)
                        detail.AppendLine("BATTERY: " + officialVR.BatteryPercent.ToString("F1") + "%");
                }
                if (!string.IsNullOrEmpty(officialVR.RequestStatus)) detail.AppendLine("REQUEST: " + officialVR.RequestStatus);
            }
            telemetryDetail.text = detail.ToString();
            overviewInfo.text = "smo-vr/1 CLIENT\n" +
                "MET: " + FormatMET(officialVR.CurrentMET) + "\n" +
                "MODE: " + officialVR.MissionPhase + "\n" +
                "ANTENNA: " + officialVR.AntennaState;
            if (timestampText != null)
            {
                timestampText.gameObject.SetActive(!string.IsNullOrEmpty(officialVR.SimTimestamp));
                timestampText.text = officialVR.SimTimestamp;
            }
            return;
        }
        bool connected = telemetry.IsConnected && telemetry.HasTelemetry;
        telemetryInfo.text = connected ? "LIVE CSV TELEMETRY" : "WAITING FOR CSV DATA";
        telemetryInfo.color = connected ? Teal : Muted;
        if (!connected)
        {
            telemetryDetail.text = "Start the telemetry server and select\nStart Simulation to see mission data.";
            overviewInfo.text = "Start the telemetry server to view\nreal-time mission values.";
            if (timestampText != null) timestampText.gameObject.SetActive(false);
            return;
        }
        TelemetryDisplay display = telemetry.telemetryDisplay;
        float altitude = 0f, velocity = 0f;
        bool hasAltitude = ReadPrivateFloat(display, "altitude", out altitude);
        bool hasVelocity = ReadPrivateFloat(display, "velocity", out velocity);
        bool eclipse = ReadPrivateBool(display, "inEclipse", out bool eclipsed) && eclipsed;
        CsvDetail record = GetCsvDetail(telemetry.CurrentMET);
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        if (telemetryTabIndex == 0)
        {
            text.AppendLine("MISSION ORBIT");
            text.AppendLine();
            text.AppendLine("MET  " + FormatMET(telemetry.CurrentMET));
            if (hasAltitude) text.AppendLine("ALT  " + altitude.ToString("F1", CultureInfo.InvariantCulture) + " km");
            if (hasVelocity) text.AppendLine("VEL  " + velocity.ToString("F2", CultureInfo.InvariantCulture) + " km/s");
            if (record != null && hasLatitudeColumn)
                text.AppendLine("LAT  " + record.latitude.ToString("F2", CultureInfo.InvariantCulture) + " deg");
            if (record != null && hasLongitudeColumn)
                text.AppendLine("LON  " + record.longitude.ToString("F2", CultureInfo.InvariantCulture) + " deg");
            text.AppendLine("CSV SAMPLES  " + telemetry.BufferedFrames);
            if (hasGroundLinkColumn)
                text.AppendLine("GROUND LINK  " + (telemetry.GroundContact ? "YES" : "NO"));
        }
        else if (telemetryTabIndex == 1)
        {
            text.AppendLine("SPACECRAFT ORIENTATION");
            text.AppendLine();
            if (satellite != null)
            {
                Quaternion q = satellite.rotation;
                Vector3 euler = satellite.rotation.eulerAngles;
                text.AppendLine("Quaternion (Unity frame):");
                text.AppendLine("X  " + q.x.ToString("F3", CultureInfo.InvariantCulture) +
                    "    Y  " + q.y.ToString("F3", CultureInfo.InvariantCulture));
                text.AppendLine("Z  " + q.z.ToString("F3", CultureInfo.InvariantCulture) +
                    "    W  " + q.w.ToString("F3", CultureInfo.InvariantCulture));
                text.AppendLine();
                text.AppendLine("Euler angles (Unity XYZ):");
                text.AppendLine(euler.x.ToString("F1", CultureInfo.InvariantCulture) + " / " +
                    euler.y.ToString("F1", CultureInfo.InvariantCulture) + " / " +
                    euler.z.ToString("F1", CultureInfo.InvariantCulture) + " deg");
            }
            if (record != null && hasAttitudeRateColumns)
            {
                text.AppendLine();
                text.AppendLine("CSV body rate (deg/s):");
                text.AppendLine(record.rateDegS.x.ToString("F2", CultureInfo.InvariantCulture) + " / " +
                    record.rateDegS.y.ToString("F2", CultureInfo.InvariantCulture) + " / " +
                    record.rateDegS.z.ToString("F2", CultureInfo.InvariantCulture));
            }
        }
        else
        {
            text.AppendLine("SATELLITE STATUS");
            text.AppendLine();
            text.AppendLine("CSV LINK  CONNECTED");
            text.AppendLine("SUNLIGHT  " + (eclipse ? "ECLIPSE" : "YES"));
            if (record != null && hasWingPyColumn)
                text.AppendLine("WING +Y CSV  " + (record.wingPyFraction * 100f).ToString("F0", CultureInfo.InvariantCulture) + "%");
            if (record != null && hasWingMyColumn)
                text.AppendLine("WING -Y CSV  " + (record.wingMyFraction * 100f).ToString("F0", CultureInfo.InvariantCulture) + "%");
            if (record != null && hasAntennaColumn)
                text.AppendLine("ANTENNA CSV  " + (record.antennaDeployed ? "DEPLOYED" : "STOWED"));
            if (record != null && hasAocsModeColumn)
                text.AppendLine("AOCS MODE  " + record.aocsMode);
            if (solarPanels != null)
                text.AppendLine("MODEL WINGS (MANUAL)  " +
                    (solarPanels.panelsDeployed ? "DEPLOYED" : "STOWED"));
        }
        telemetryDetail.text = text.ToString();
        overviewInfo.text = "MISSION ELAPSED\n" + FormatMET(telemetry.CurrentMET) +
            (hasAltitude ? "\n\nALTITUDE\n" + altitude.ToString("F1", CultureInfo.InvariantCulture) + " km" : "") +
            (hasVelocity ? "\n\nVELOCITY\n" + velocity.ToString("F2", CultureInfo.InvariantCulture) + " km/s" : "") +
            "\n\n" + (eclipse ? "EARTH ECLIPSE" : "IN SUNLIGHT");
        if (timestampText != null)
        {
            string utc = CsvTimestamp(telemetry.CurrentMET);
            timestampText.gameObject.SetActive(!string.IsNullOrEmpty(utc));
            if (!string.IsNullOrEmpty(utc)) timestampText.text = utc;
        }
    }

    private static bool ReadPrivateFloat(TelemetryDisplay display, string name, out float value)
    {
        value = 0f;
        if (display == null) return false;
        var field = typeof(TelemetryDisplay).GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (field == null) return false;
        value = (float)field.GetValue(display);
        return true;
    }
    private static bool ReadPrivateBool(TelemetryDisplay display, string name, out bool value)
    {
        value = false;
        if (display == null) return false;
        var field = typeof(TelemetryDisplay).GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (field == null) return false;
        value = (bool)field.GetValue(display);
        return true;
    }
    private static string FormatMET(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0d, seconds));
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
            (int)t.TotalHours, t.Minutes, t.Seconds);
    }

    private void OnDestroy()
    {
        if (lineMaterial != null) Destroy(lineMaterial);
        if (clickClip != null) Destroy(clickClip);
        if (ambienceClip != null) Destroy(ambienceClip);
    }
}
