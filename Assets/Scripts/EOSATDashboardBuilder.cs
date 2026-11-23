using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Integration version: generate ONLY the top telemetry bar and bottom playback bar.
// The left navigation, solar wings, camera controls and flight-path UI belong to
// Noor's editable SideMenuPanel prefab (a child of SatelliteUI).
// Existing telemetry, camera and flight mechanics are not changed.
public class EOSATDashboardBuilder : MonoBehaviour
{
    [Header("Existing components")]
    public TelemetryDisplay telemetryDisplay;
    public SolarPanelController solarPanels;
    public FourViewCameraController fourViewController;
    public Transform satellite;
    public Transform earth;
    public GameObject orbitPath;

    [Header("Playback")]
    public TelemetryReceiver telemetryReceiver;
    [Header("Client smo-vr/1 source (optional)")]
    public EOSATOfficialVRBridge officialVR;

    [Header("Optional font: assign an Inter / similar TMP Font Asset")]
    public TMP_FontAsset fontAsset;
    public bool hideLegacyPanels = true;

    private RectTransform root;
    private TMP_Text altitudeText, velocityText, sunText, connectionText;
    private TMP_Text currentTimeText, endTimeText, playText, replayStatus;
    private Button[] speedButtons = new Button[3];
    private TMP_Text replayChip;
    private Slider timeline;
    private Sprite roundedSprite;

    // Sampled to match the supplied final-product image: near-black navy,
    // dark indigo cards, cyan accents only on outlines and active controls.
    private static readonly Color Back = Hex("000B15", .96f);
    private static readonly Color ButtonBack = Hex("10283C", .99f);
    private static readonly Color Active = Hex("003C49", 1f);
    private static readonly Color Border = Hex("00BFE2", .55f);
    private static readonly Color Cyan = Hex("00D7ED");
    private static readonly Color White = Hex("EDF5FC");
    private static readonly Color Muted = Hex("A2B4C5");
    private static readonly Color Green = Hex("20DCC6");
    private static readonly Color Gold = Hex("FFC933");

    private static Color Hex(string value, float alpha = 1f)
    {
        ColorUtility.TryParseHtmlString("#" + value, out Color c);
        c.a = alpha;
        return c;
    }

    private void Start()
    {
        if (GetComponent<Canvas>() == null)
        {
            Debug.LogError("EOSATDashboardBuilder must be attached to SatelliteUI (Canvas).");
            return;
        }
        if (telemetryDisplay == null) telemetryDisplay = GetComponent<TelemetryDisplay>();
        if (telemetryReceiver == null) telemetryReceiver = GetComponent<TelemetryReceiver>();
        if (officialVR == null) officialVR = GetComponent<EOSATOfficialVRBridge>();
        if (fourViewController == null) fourViewController = FindFirstObjectByType<FourViewCameraController>();
        if (solarPanels == null && telemetryDisplay != null) solarPanels = telemetryDisplay.solarPanelController;
        if (solarPanels == null) solarPanels = FindFirstObjectByType<SolarPanelController>();
        if (fontAsset == null) fontAsset = TMP_Settings.defaultFontAsset;

        roundedSprite = BuildRoundedSprite();
        if (hideLegacyPanels)
        {
            foreach (string name in new[] { "SatelliteInfoPanel", "SwitchCameraButton", "SatelliteControlPanel", "CameraControlPanel" })
            {
                Transform legacy = transform.Find(name);
                if (legacy == null) continue;
                if (name == "SatelliteControlPanel")
                {
                    // Keep the deployment animation MonoBehaviour running.
                    CanvasGroup g = legacy.GetComponent<CanvasGroup>();
                    if (g == null) g = legacy.gameObject.AddComponent<CanvasGroup>();
                    g.alpha = 0f;
                    g.interactable = false;
                    g.blocksRaycasts = false;
                }
                else legacy.gameObject.SetActive(false);
            }
        }
        root = Rect("EOSAT Dashboard (Generated)", transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        root.SetAsLastSibling();
        // The imported prefab must stay enabled even if a previous version of
        // this dashboard disabled it during Play Mode. No duplicate side UI.
        Transform noorPanel = transform.Find("SideMenuPanel");
        if (noorPanel != null)
        {
            noorPanel.gameObject.SetActive(true);
            BindNoorCameraButtons(noorPanel);
        }
        else Debug.LogWarning("EOSAT dashboard: SideMenuPanel not found under SatelliteUI. The top and playback bars will still work.");

        BuildTop();
        BuildBottom();
    }

    private void Update()
    {
        if (root == null) return;
        if (officialVR != null && officialVR.IsOfficial)
        {
            bool ready = officialVR.HasFrame;
            connectionText.text = ready ? (officialVR.GroundContact ? "GROUND CONTACT" : "NO GROUND LINK") : "WAITING FOR VR";
            connectionText.color = ready && officialVR.GroundContact ? Green : Muted;
            currentTimeText.text = ready ? "T+ " + Clock(officialVR.CurrentMET) : "T+ --:--:--";
            endTimeText.text = officialVR.IsLive ? "LIVE" : (ready ? "of " + Clock(officialVR.EndMET) : "of --:--:--");
            replayStatus.text = officialVR.IsLive ? "LIVE SIMULATOR · READ ONLY" :
                (officialVR.IsPaused ? "PAUSED · CLIENT SAMPLE" : "CLIENT SAMPLE REPLAY");
            if (replayChip != null) replayChip.text = officialVR.IsLive ? "SIMULATOR LIVE" : "CLIENT SAMPLE";
            playText.text = officialVR.IsLive ? "LIVE" : (officialVR.IsPaused ? "PLAY" : "PAUSE");
            if (timeline != null)
            {
                timeline.interactable = officialVR.CanControlPlayback;
                timeline.SetValueWithoutNotify(officialVR.PlaybackNormalized);
            }
            float[] speeds = { 1f, 20f, 40f };
            for (int i = 0; i < speedButtons.Length; i++)
            {
                speedButtons[i].interactable = officialVR.CanControlPlayback;
                Tint(speedButtons[i], Mathf.Abs(officialVR.PlaybackSpeed - speeds[i]) < .01f);
            }

        }
        else if (telemetryReceiver != null)
        {
            bool connected = telemetryReceiver.IsConnected && telemetryReceiver.HasTelemetry;
            connectionText.text = connected
                ? (telemetryReceiver.GroundContact ? "GROUND CONTACT" : "NO GROUND LINK")
                : "WAITING FOR CSV";
            connectionText.color = connected && telemetryReceiver.GroundContact ? Green : Muted;
            if (telemetryReceiver.HasTelemetry)
            {
                currentTimeText.text = "T+ " + Clock(telemetryReceiver.CurrentMET);
                endTimeText.text = "of " + Clock(telemetryReceiver.BufferedEndMET);
                replayStatus.text = telemetryReceiver.IsAtLiveEdge ? "END OF CSV" :
                    (telemetryReceiver.IsPaused ? "PAUSED" : "CSV REPLAY");
                if (timeline != null) timeline.SetValueWithoutNotify(telemetryReceiver.PlaybackNormalized);
            }
            else
            {
                currentTimeText.text = "T+ --:--:--";
                endTimeText.text = "of --:--:--";
                replayStatus.text = "WAITING FOR CSV";
            }
            playText.text = telemetryReceiver.IsPaused ? "PLAY" : "PAUSE";
            float[] speeds = { 1f, 20f, 40f };
            for (int i = 0; i < speedButtons.Length; i++)
                Tint(speedButtons[i], Mathf.Abs(telemetryReceiver.PlaybackSpeed - speeds[i]) < .01f);
        }
        if (telemetryDisplay != null)
        {
            altitudeText.text = "ALT  " + ReadFloat("altitude", 501f).ToString("F1") + " km";
            velocityText.text = "VEL  " + ReadFloat("velocity", 7.6f).ToString("F2") + " km/s";
            bool eclipsed = ReadBool("inEclipse", false);
            sunText.text = eclipsed ? "ECLIPSE" : "SUNLIGHT";
            sunText.color = eclipsed ? Muted : Gold;
        }

    }

    private float ReadFloat(string property, float fallback)
    {
        FieldInfo f = typeof(TelemetryDisplay).GetField(property,
            BindingFlags.Instance | BindingFlags.NonPublic);
        return f == null ? fallback : (float)f.GetValue(telemetryDisplay);
    }
    private bool ReadBool(string property, bool fallback)
    {
        FieldInfo f = typeof(TelemetryDisplay).GetField(property,
            BindingFlags.Instance | BindingFlags.NonPublic);
        return f == null ? fallback : (bool)f.GetValue(telemetryDisplay);
    }
    private static string Clock(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0d, seconds));
        return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
    }
    private Sprite BuildRoundedSprite()
    {
        const int size = 64, radius = 12;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = "EOSAT rounded UI mask (runtime)";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float px = x < radius ? radius - x - .5f : x > size - radius - 1 ? x - (size - radius - .5f) : 0f;
            float py = y < radius ? radius - y - .5f : y > size - radius - 1 ? y - (size - radius - .5f) : 0f;
            float a = Mathf.Clamp01(radius - Mathf.Sqrt(px * px + py * py) + .5f);
            pixels[y * size + x] = new Color(1f, 1f, 1f, a);
        }
        tex.SetPixels(pixels);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100f,
            0, SpriteMeshType.FullRect, new Vector4(15f, 15f, 15f, 15f));
    }
    private RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
        return rect;
    }
    private RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max, Vector2 omin, Vector2 omax, Color background, bool outlined = false)
    {
        RectTransform r = Rect(name, parent, min, max, omin, omax);
        Image im = r.gameObject.AddComponent<Image>();
        im.sprite = roundedSprite;
        im.type = Image.Type.Sliced;
        im.color = background;
        im.raycastTarget = false;
        if (outlined)
        {
            Outline outline = r.gameObject.AddComponent<Outline>();
            outline.effectColor = Border;
            outline.effectDistance = new Vector2(1f, -1f);
            outline.useGraphicAlpha = false;
        }
        return r;
    }
    private TMP_Text Text(string name, Transform parent, string label, float fontSize, Color color,
        Vector2 min, Vector2 max, Vector2 omin, Vector2 omax, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft,
        bool bold = false)
    {
        RectTransform rect = Rect(name, parent, min, max, omin, omax);
        TextMeshProUGUI labelObject = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (fontAsset != null) labelObject.font = fontAsset;
        labelObject.text = label;
        labelObject.fontSize = fontSize;
        labelObject.color = color;
        labelObject.alignment = alignment;
        labelObject.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        labelObject.characterSpacing = bold ? .15f : 0f;
        labelObject.textWrappingMode = TextWrappingModes.NoWrap;
        labelObject.overflowMode = TextOverflowModes.Ellipsis;
        labelObject.raycastTarget = false;
        return labelObject;
    }
    private Button Btn(string name, Transform parent, string label, Vector2 min, Vector2 max,
        Vector2 omin, Vector2 omax, Action action, bool selected = false)
    {
        RectTransform r = Box(name, parent, min, max, omin, omax, selected ? Active : ButtonBack, selected);
        Image image = r.GetComponent<Image>();
        image.raycastTarget = true;
        Button button = r.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(.75f, .98f, 1f, 1f);
        colors.pressedColor = new Color(.55f, .86f, .91f, 1f);
        colors.selectedColor = Color.white;
        button.colors = colors;
        button.onClick.AddListener(() => { if (action != null) action(); });
        Text(name + " text", r, label, 13f, White, Vector2.zero, Vector2.one,
            new Vector2(5f, 0f), new Vector2(-5f, 0f), TextAlignmentOptions.Center);
        return button;
    }
    private static void Tint(Button b, bool selected)
    {
        if (b != null && b.targetGraphic != null)
            b.targetGraphic.color = selected ? Active : ButtonBack;
    }

    private void BuildTop()
    {
        RectTransform p = Box("Top telemetry bar", root, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(22f, -67f), new Vector2(-22f, -17f), Back, true);
        // Thin cyan signature bar as in reference.
        Box("Brand accent", p, new Vector2(0f, .24f), new Vector2(0f, .76f),
            new Vector2(14f, 0f), new Vector2(17f, 0f), Cyan);
        Text("Brand", p, "EOSAT-1", 24f, White, new Vector2(0f, 0f), new Vector2(.15f, 1f),
            new Vector2(29f, 0f), Vector2.zero, bold: true);
        sunText = Text("Sunlight", p, "SUNLIGHT", 14f, Gold, new Vector2(.15f, 0f),
            new Vector2(.29f, 1f), Vector2.zero, Vector2.zero, bold: true);
        connectionText = Text("Ground contact", p, "WAITING FOR CSV", 14f, Green,
            new Vector2(.29f, 0f), new Vector2(.49f, 1f), Vector2.zero, Vector2.zero, bold: true);
        altitudeText = Text("Altitude", p, "ALT  -- km", 15f, White,
            new Vector2(.49f, 0f), new Vector2(.65f, 1f), Vector2.zero, Vector2.zero);
        velocityText = Text("Velocity", p, "VEL  -- km/s", 15f, White,
            new Vector2(.65f, 0f), new Vector2(.82f, 1f), Vector2.zero, Vector2.zero);
        replayChip = Text("Replay chip", p, "CSV REPLAY", 14f, Cyan,
            new Vector2(.82f, 0f), Vector2.one, Vector2.zero,
            new Vector2(-14f, 0f), TextAlignmentOptions.Center, true);
    }

    private void BuildBottom()
    {
        RectTransform p = Box("Bottom playback bar", root, Vector2.zero, new Vector2(1f, 0f),
            new Vector2(22f, 17f), new Vector2(-22f, 84f), Back, true);
        Button playButton = Btn("Play pause", p, "PAUSE", Vector2.zero, new Vector2(0f, 1f),
            new Vector2(17f, 11f), new Vector2(77f, -11f),
            () =>
            {
                if (officialVR != null && officialVR.IsOfficial) officialVR.TogglePause();
                else if (telemetryReceiver != null) telemetryReceiver.TogglePause();
            });
        playText = playButton.GetComponentInChildren<TMP_Text>();
        float[] speeds = { 1f, 20f, 40f };
        string[] labels = { "1x", "20x", "40x" };
        for (int i = 0; i < speeds.Length; i++)
        {
            int index = i;
            speedButtons[i] = Btn("Speed " + labels[i], p, labels[i], Vector2.zero, new Vector2(0f, 1f),
                new Vector2(87f + i * 55f, 11f), new Vector2(134f + i * 55f, -11f),
                () =>
                {
                    if (officialVR != null && officialVR.IsOfficial) officialVR.SetPlaybackSpeed(speeds[index]);
                    else if (telemetryReceiver != null) telemetryReceiver.SetPlaybackSpeed(speeds[index]);
                }, i == 0);
        }
        currentTimeText = Text("Current mission time", p, "T+ --:--:--", 15f, White,
            Vector2.zero, new Vector2(0f, 1f), new Vector2(256f, 0f), new Vector2(379f, 0f));

        RectTransform sliderRect = Rect("Seek timeline", p, Vector2.zero, Vector2.one,
            new Vector2(389f, 12f), new Vector2(-168f, -12f));
        timeline = sliderRect.gameObject.AddComponent<Slider>();
        timeline.direction = Slider.Direction.LeftToRight;
        timeline.minValue = 0f;
        timeline.maxValue = 1f;
        RectTransform track = Box("Timeline track", sliderRect,
            new Vector2(0f, .5f), new Vector2(1f, .5f),
            new Vector2(0f, -3f), new Vector2(0f, 3f), Hex("1B354B"));
        RectTransform fill = Box("Timeline fill", sliderRect,
            new Vector2(0f, .5f), new Vector2(0f, .5f),
            new Vector2(0f, -3f), new Vector2(0f, 3f), Cyan);
        RectTransform handle = Box("Timeline handle", sliderRect,
            new Vector2(0f, .5f), new Vector2(0f, .5f),
            new Vector2(-6f, -9f), new Vector2(6f, 9f), White);
        timeline.fillRect = fill;
        timeline.handleRect = handle;
        timeline.targetGraphic = handle.GetComponent<Image>();
        // Unlike the display time, this sends a real seek command to Python.
        timeline.onValueChanged.AddListener(value =>
        {
            if (officialVR != null && officialVR.IsOfficial) officialVR.SeekNormalized(value);
            else if (telemetryReceiver != null) telemetryReceiver.SeekNormalized(value);
        });
        endTimeText = Text("End mission time", p, "of --:--:--", 14f, Muted,
            new Vector2(1f, 0f), Vector2.one, new Vector2(-157f, 0f),
            new Vector2(-16f, 0f), TextAlignmentOptions.Center);
        replayStatus = Text("Playback status", p, "WAITING FOR CSV", 11f, Muted,
            new Vector2(.5f, 0f), new Vector2(.5f, 1f),
            new Vector2(-75f, 20f), new Vector2(75f, 36f), TextAlignmentOptions.Center);
    }


    // Noor's manually edited UI lives in the scene, but prefab export does not
    // preserve callbacks targeting components elsewhere in that scene. Bind
    // camera view buttons by their existing names/visible labels without
    // generating or replacing her UI.
    private void BindNoorCameraButtons(Transform panel)
    {
        if (fourViewController == null && Camera.main != null)
            fourViewController = Camera.main.GetComponent<FourViewCameraController>();
        if (fourViewController == null)
            fourViewController = FindFirstObjectByType<FourViewCameraController>(FindObjectsInactive.Include);
        if (fourViewController == null)
        {
            Debug.LogWarning("EOSAT Noor camera integration: FourViewCameraController was not found on Main Camera. The top and playback bars still work.");
            return;
        }

        int count = 0;
        foreach (Button button in panel.GetComponentsInChildren<Button>(true))
        {
            if (button == null) continue;
            string label = "";
            TMP_Text tmp = button.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null) label = tmp.text;
            else
            {
                UnityEngine.UI.Text legacy = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (legacy != null) label = legacy.text;
            }

            string key = (button.name + " " + label).ToLowerInvariant();
            string visibleLabel = label.Trim().ToLowerInvariant();
            string normalized = key.Replace("_", " ").Replace("-", " ");
            bool inCameraSection = false;
            for (Transform t = button.transform.parent; t != null && t != panel.parent; t = t.parent)
            {
                if (t.name.ToLowerInvariant().Contains("camera"))
                {
                    inCameraSection = true;
                    break;
                }
            }
            bool isViewControl = normalized.Contains("view") || normalized.Contains("camera") || inCameraSection;
            FourViewCameraController.View view;
            if (normalized.Contains("payload") && (isViewControl || visibleLabel == "payload"))
                view = FourViewCameraController.View.Payload;
            else if (normalized.Contains("solar") && normalized.Contains("panel") &&
                     (isViewControl || visibleLabel == "solar panels" || visibleLabel == "solar panel"))
                view = FourViewCameraController.View.SolarPanels;
            else if (normalized.Contains("earth") && (isViewControl || visibleLabel == "earth"))
                view = FourViewCameraController.View.Earth;
            else if (normalized.Contains("sun") && !normalized.Contains("sunlight") &&
                     (isViewControl || visibleLabel == "sun"))
                view = FourViewCameraController.View.Sun;
            else
                continue;

            // Runtime listeners execute after any serialized OnClick events.
            // Existing valid Noor events remain untouched; we simply provide
            // the connection lost by moving her controls into a prefab.
            FourViewCameraController.View requested = view;
            button.onClick.AddListener(() => SelectCameraView(requested));
            count++;
        }
        // Noor's compact Camera Views control may be a TMP dropdown rather
        // than four separate buttons. Its visible selected value is "Earth view".
        // Prefab export often loses the scene-component OnValueChanged link.
        foreach (TMP_Dropdown dropdown in panel.GetComponentsInChildren<TMP_Dropdown>(true))
        {
            if (!IsCameraDropdown(dropdown.options)) continue;
            TMP_Dropdown captured = dropdown;
            captured.onValueChanged.AddListener(index =>
            {
                if (index < 0 || index >= captured.options.Count) return;
                FourViewCameraController.View requested;
                if (ParseViewOption(captured.options[index].text, out requested)) SelectCameraView(requested);
            });
            count++;
        }
        foreach (UnityEngine.UI.Dropdown dropdown in panel.GetComponentsInChildren<UnityEngine.UI.Dropdown>(true))
        {
            if (!IsCameraDropdown(dropdown.options)) continue;
            UnityEngine.UI.Dropdown captured = dropdown;
            captured.onValueChanged.AddListener(index =>
            {
                if (index < 0 || index >= captured.options.Count) return;
                FourViewCameraController.View requested;
                if (ParseViewOption(captured.options[index].text, out requested)) SelectCameraView(requested);
            });
            count++;
        }
        Debug.Log("EOSAT Noor camera integration: connected " + count +
                  " camera button(s)/dropdown(s). The physical satellite attitude is unchanged.");
        if (count == 0)
            Debug.LogWarning("EOSAT Noor camera integration: no camera controls identified inside SideMenuPanel. Check whether the camera buttons/dropdown were included in the exported prefab.");
    }

    private static bool ParseViewOption(string label, out FourViewCameraController.View view)
    {
        string text = (label ?? "").Trim().ToLowerInvariant();
        if (text.Contains("solar") && (text.Contains("panel") || text.Contains("wing")))
            { view = FourViewCameraController.View.SolarPanels; return true; }
        if (text.Contains("earth"))
            { view = FourViewCameraController.View.Earth; return true; }
        if (text.Contains("sun") && !text.Contains("sunlight"))
            { view = FourViewCameraController.View.Sun; return true; }
        if (text.Contains("payload") || text.Contains("spacecraft"))
            { view = FourViewCameraController.View.Payload; return true; }
        view = FourViewCameraController.View.Earth;
        return false;
    }

    private static bool IsCameraDropdown(System.Collections.Generic.IList<TMP_Dropdown.OptionData> options)
    {
        if (options == null || options.Count < 2) return false;
        int cameraViewCount = 0;
        foreach (TMP_Dropdown.OptionData option in options)
        {
            FourViewCameraController.View view;
            if (option != null && ParseViewOption(option.text, out view)) cameraViewCount++;
        }
        return cameraViewCount >= 2;
    }

    private static bool IsCameraDropdown(System.Collections.Generic.IList<UnityEngine.UI.Dropdown.OptionData> options)
    {
        if (options == null || options.Count < 2) return false;
        int cameraViewCount = 0;
        foreach (UnityEngine.UI.Dropdown.OptionData option in options)
        {
            FourViewCameraController.View view;
            if (option != null && ParseViewOption(option.text, out view)) cameraViewCount++;
        }
        return cameraViewCount >= 2;
    }

    private void SelectCameraView(FourViewCameraController.View view)
    {
        if (fourViewController == null) return;
        switch (view)
        {
            case FourViewCameraController.View.Earth: fourViewController.ShowEarth(); break;
            case FourViewCameraController.View.Sun: fourViewController.ShowSun(); break;
            case FourViewCameraController.View.Payload: fourViewController.ShowPayload(); break;
            case FourViewCameraController.View.SolarPanels: fourViewController.ShowSolarPanels(); break;
        }
        // If a legacy serialized button callback hid Main Camera, restore it.
        Camera camera = fourViewController.GetComponent<Camera>();
        if (camera != null) camera.enabled = true;
    }

    private void OnDestroy()
    {
        if (roundedSprite != null)
        {
            Texture2D tex = roundedSprite.texture;
            Destroy(roundedSprite);
            if (tex != null) Destroy(tex);
        }
    }
}
