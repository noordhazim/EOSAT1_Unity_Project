using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// GNG1103 — standalone HUD add-on for NOOR'S ORIGINAL WORKING SCENE.
// Intentionally does not create, hide, move, or rewire any of Noor's UI/cameras.
// Only two panels are generated: the TOP STATUS bar and BOTTOM PLAYBACK bar.
// Uses runtime discovery to work with either original or newer EOSAT telemetry scripts.
[DisallowMultipleComponent]
public sealed class EOSATTopPlaybackOnly : MonoBehaviour
{
    [Header("Optional: automatically detected by script name")]
    public MonoBehaviour officialBridge;
    public MonoBehaviour telemetryReceiver;
    public MonoBehaviour telemetryDisplay;
    public TMP_FontAsset fontAsset;

    private RectTransform generatedRoot;
    private TMP_Text sunLabel, contactLabel, altitudeLabel, velocityLabel, sourceLabel;
    private TMP_Text timeLabel, endLabel, playbackLabel, pauseLabel;
    private Button pauseButton;
    private readonly Button[] speedButtons = new Button[3];
    private EOSATPlaybackTimeline seekSlider;
    private EOSATUnifiedReplay heldReplay;
    private int heldTimelineId;
    // Each scrub receives its own integer token; no deprecated Unity object ID API.
    private static int nextTimelineHoldId;
    private Sprite roundedSprite;
    private float refreshAt;
    private EOSATUnifiedReplay replaySource;
    private bool hasPlayableSource;

    private static readonly Color Back = C("000B15", 1f);
    private static readonly Color ButtonBack = C("10283C");
    private static readonly Color ActiveBack = C("003C49");
    private static readonly Color Cyan = C("00D7ED");
    private static readonly Color White = C("EDF5FC");
    private static readonly Color Muted = C("A2B4C5");
    private static readonly Color Gold = C("FFC933");
    private static readonly Color Green = C("20DCC6");
    private static readonly Color Border = C("00BFE2", .55f);

    private static Color C(string hex, float alpha = 1f)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out Color color);
        color.a = alpha;
        return color;
    }

    private void Start()
    {
        Canvas canvas = GetComponent<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("EOSAT Top+Playback: attach this component to Noor's SatelliteUI Canvas.");
            enabled = false;
            return;
        }
        if (GetComponent<GraphicRaycaster>() == null)
            gameObject.AddComponent<GraphicRaycaster>();
        if (fontAsset == null) fontAsset = TMP_Settings.defaultFontAsset;
        FindSources();
        roundedSprite = MakeRoundedSprite();
        generatedRoot = Rect("EOSAT Top + Playback ONLY (Generated)", transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        generatedRoot.SetAsLastSibling();
        BuildTop();
        BuildBottom();
        UpdateDisplay();
        Debug.Log("EOSAT Top+Playback: generated ONLY top and bottom bars. Noor's camera buttons and side panel are untouched.");
    }

    private void FindSources()
    {
        replaySource = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (officialBridge == null) officialBridge = replaySource;
        if (officialBridge == null) officialBridge = FindByClassName("EOSATOfficialVRBridge");
        if (telemetryReceiver == null) telemetryReceiver = FindByClassName("TelemetryReceiver");
        if (telemetryDisplay == null) telemetryDisplay = FindByClassName("TelemetryDisplay");
    }

    private static MonoBehaviour FindByClassName(string className)
    {
        // Inactive objects are included so a component can be found before its UI opens.
        foreach (MonoBehaviour component in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
            if (component != null && component.GetType().Name == className)
                return component;
        return null;
    }

    private static bool Read<T>(MonoBehaviour component, string name, out T value)
    {
        value = default(T);
        if (component == null) return false;
        Type type = component.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        try
        {
            PropertyInfo property = type.GetProperty(name, flags);
            object raw = property != null ? property.GetValue(component, null) : null;
            if (property == null)
            {
                FieldInfo field = type.GetField(name, flags);
                if (field == null) return false;
                raw = field.GetValue(component);
            }
            if (raw == null) return false;
            if (raw is T typed) { value = typed; return true; }
            value = (T)Convert.ChangeType(raw, typeof(T));
            return true;
        }
        catch { return false; }
    }

    private static bool Run(MonoBehaviour component, string method, params object[] args)
    {
        if (component == null) return false;
        try
        {
            MethodInfo found = component.GetType().GetMethod(method,
                BindingFlags.Public | BindingFlags.Instance, null,
                Array.ConvertAll(args, arg => arg.GetType()), null);
            if (found == null) return false;
            found.Invoke(component, args);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("EOSAT playback: " + method + " could not run: " + e.Message);
            return false;
        }
    }

    private MonoBehaviour PlaybackSource()
    {
        if (replaySource != null && replaySource.isActiveAndEnabled && replaySource.HasFrame) return replaySource;
        if (officialBridge != null && Read(officialBridge, "IsOfficial", out bool official) && official)
            return officialBridge;
        return telemetryReceiver;
    }

    private void LateUpdate()
    {
        if (generatedRoot == null) return;
        // Replay has already applied this frame, including any timeline seek.
        if (replaySource != null && replaySource.HasFrame && replaySource.isActiveAndEnabled)
        {
            UpdateDisplay();
            return;
        }
        if (Time.unscaledTime >= refreshAt)
        {
            refreshAt = Time.unscaledTime + .08f;
            UpdateDisplay();
        }
    }

    private void UpdateDisplay()
    {
        MonoBehaviour source = PlaybackSource();
        bool official = source != null && (source == officialBridge || source is EOSATUnifiedReplay);
        bool hasFrame = false;
        if (source != null)
        {
            if (official) Read(source, "HasFrame", out hasFrame);
            else Read(source, "HasTelemetry", out hasFrame);
        }
        bool groundContact = Read(source, "GroundContact", out bool gc) && gc;
        bool paused = Read(source, "IsPaused", out bool pausedValue) && pausedValue;
        bool canControl = official
            ? Read(source, "CanControlPlayback", out bool mayControl) && mayControl
            : source != null && (HasMethod(source, "TogglePause") || HasMethod(source, "SetPaused"));
        bool live = official && Read(source, "IsLive", out bool liveValue) && liveValue;
        bool currentSky = official && Read(source, "IsAstronomyMode", out bool skyMode) && skyMode;
        hasPlayableSource = canControl;

        contactLabel.text = !hasFrame ? "WAITING FOR TELEMETRY" :
            (groundContact ? "GROUND CONTACT" : "NO GROUND LINK");
        contactLabel.color = hasFrame && groundContact ? EOSATColorVision.Positive(Green) : Muted;
        sourceLabel.text = official ? (live ? "SIMULATOR LIVE" : "CLIENT SAMPLE") : "CSV TELEMETRY";

        // Prefer official, measured state. Never use a made-up altitude or velocity.
        bool haveAlt = Read(telemetryDisplay, "altitude", out float alt);
        bool haveVel = Read(telemetryDisplay, "velocity", out float vel);
        bool eclipsed = Read(telemetryDisplay, "inEclipse", out bool eclipse) && eclipse;
        if (official)
        {
            if (Read(source, "AltitudeKm", out float measuredAlt)) { alt = measuredAlt; haveAlt = true; }
            if (Read(source, "VelocityKmS", out float measuredVel)) { vel = measuredVel; haveVel = true; }
            if (Read(source, "InEclipse", out bool measuredEclipse)) eclipsed = measuredEclipse;
            // Offline sample rows arrive every 5 mission seconds. Between rows,
            // determine whether the EARTH actually blocks the ray toward the SUN.
            // Do not override the authoritative live simulator telemetry.
            if (currentSky && source is EOSATUnifiedReplay skyReplay)
                eclipsed = skyReplay.SkyInEclipse;
            else if (!(source is EOSATUnifiedReplay) && !live && hasFrame && TryVisualEclipse(source, out bool shadowed))
                eclipsed = shadowed;
        }
        altitudeLabel.text = hasFrame && haveAlt ? "ALT  " + alt.ToString("F1") + " km" : "ALT  -- km";
        velocityLabel.text = hasFrame && haveVel ? "VEL  " + vel.ToString("F2") + " km/s" : "VEL  -- km/s";
        sunLabel.text = hasFrame ? (currentSky ? (eclipsed ? "SKY ECLIPSE" : "SKY SUNLIT") : (eclipsed ? "REC ECLIPSE" : "REC SUNLIT")) : "SUN / ECLIPSE";
        sunLabel.color = hasFrame && !eclipsed ? EOSATColorVision.Caution(Gold) : Muted;

        if (hasFrame && Read(source, "CurrentMET", out double met))
            timeLabel.text = "T+ " + Clock(met);
        else timeLabel.text = "T+ --:--:--";

        double end = 0d;
        bool haveEnd = Read(source, official ? "EndMET" : "BufferedEndMET", out end);
        endLabel.text = live ? "LIVE" : (haveEnd && end > 0d ? "of " + Clock(end) : "of --:--:--");
        playbackLabel.text = live ? "LIVE SIMULATOR · READ ONLY" : !canControl ?
            "NO PLAYBACK" : currentSky ? (paused ? "PAUSED / SKY" : "REPLAY / SKY") : (paused ? "PAUSED" : "REPLAY");
        pauseLabel.text = live ? "LIVE" : paused ? "PLAY" : "PAUSE";
        pauseButton.interactable = canControl;

        float rate = Read(source, "PlaybackSpeed", out float s) ? s : 1f;
        float[] speeds = { 1f, 20f, 40f };
        for (int i = 0; i < speedButtons.Length; i++)
        {
            if (speedButtons[i] == null) continue;
            speedButtons[i].interactable = canControl && HasMethod(source, "SetPlaybackSpeed", typeof(float));
            if (speedButtons[i].targetGraphic != null)
                speedButtons[i].targetGraphic.color = Mathf.Abs(rate - speeds[i]) < .01f ? EOSATColorVision.Selection(ActiveBack) : ButtonBack;
        }
        bool seekAvailable = canControl && HasMethod(source, "SeekNormalized", typeof(float));
        seekSlider.interactable = seekAvailable;
        if (!seekSlider.IsScrubbing && Read(source, "PlaybackNormalized", out float fraction))
            seekSlider.SetValueWithoutNotify(Mathf.Clamp01(fraction));
    }

    // This refines only the HUD display at the eclipse edge. It never edits the
    // simulator state or the replay's InEclipse field. Approximation: point Sun,
    // spherical Earth (umbra). Used only when the current source is an offline sample.
    private static bool TryVisualEclipse(MonoBehaviour source, out bool shadowed)
    {
        shadowed = false;
        if (source == null) return false;
        if (!Read(source, "SunDirection", out Vector3 sun) || sun.sqrMagnitude < .25f)
            return false;
        if (!Read(source, "satellite", out Transform satellite) || satellite == null ||
            !Read(source, "earth", out Transform earth) || earth == null)
            return false;
        Vector3 radial = satellite.position - earth.position;
        bool hasPhysicalRadial = Read(source, "PhysicalRadialPosition", out Vector3 physicalRadial);
        if (hasPhysicalRadial) radial = physicalRadial;
        if (radial.sqrMagnitude < .0001f) return false;
        float radius = 0f;
        if (hasPhysicalRadial) Read(source, "PhysicalEarthRadius", out radius);
        MeshFilter mesh = earth.GetComponent<MeshFilter>();
        if (radius <= 0f && mesh != null && mesh.sharedMesh != null)
        {
            Vector3 ext = mesh.sharedMesh.bounds.extents;
            Vector3 scale = earth.lossyScale;
            radius = Mathf.Max(Mathf.Abs(ext.x * scale.x),
                Mathf.Abs(ext.y * scale.y), Mathf.Abs(ext.z * scale.z));
        }
        if (radius <= 0f)
        {
            Renderer renderer = earth.GetComponent<Renderer>();
            if (renderer == null) return false;
            Vector3 ext = renderer.bounds.extents;
            radius = Mathf.Max(ext.x, ext.y, ext.z);
        }
        sun.Normalize();
        float radialTowardSun = Vector3.Dot(radial, sun);
        float distanceSquaredFromAxis =
            Mathf.Max(0f, radial.sqrMagnitude - radialTowardSun * radialTowardSun);
        shadowed = radialTowardSun < 0f && distanceSquaredFromAxis < radius * radius;
        return true;
    }

    private static bool HasMethod(MonoBehaviour component, string name, params Type[] args)
    {
        if (component == null) return false;
        return component.GetType().GetMethod(name,
            BindingFlags.Public | BindingFlags.Instance, null, args, null) != null;
    }

    private static string Clock(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0d, Math.Min(seconds, 3599999d)));
        return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
    }

    private Sprite MakeRoundedSprite()
    {
        const int size = 64, radius = 12;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "EOSAT Top+Playback rounded corners (runtime)";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x < radius ? radius - x - .5f : x > size - radius - 1 ? x - (size - radius - .5f) : 0f;
            float dy = y < radius ? radius - y - .5f : y > size - radius - 1 ? y - (size - radius - .5f) : 0f;
            float alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + .5f);
            pixels[y * size + x] = new Color(1, 1, 1, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply(false, false);
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
            100f, 0, SpriteMeshType.FullRect, new Vector4(15, 15, 15, 15));
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max,
        Vector2 offsetMin, Vector2 offsetMax)
    {
        var obj = new GameObject(name, typeof(RectTransform));
        obj.layer = parent.gameObject.layer; // preserve the XR UI raycast layer
        obj.transform.SetParent(parent, false);
        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
        return rect;
    }

    private RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max,
        Vector2 oMin, Vector2 oMax, Color color, bool outlined = false)
    {
        RectTransform rect = Rect(name, parent, min, max, oMin, oMax);
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = roundedSprite;
        image.type = Image.Type.Sliced;
        image.color = color;
        image.raycastTarget = false;
        if (outlined)
        {
            Outline outline = rect.gameObject.AddComponent<Outline>();
            outline.effectColor = Border;
            outline.effectDistance = new Vector2(1, -1);
            outline.useGraphicAlpha = false;
        }
        return rect;
    }

    private TMP_Text Label(string name, Transform parent, string value, float size, Color color,
        Vector2 min, Vector2 max, Vector2 oMin, Vector2 oMax,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft, bool bold = false)
    {
        RectTransform rect = Rect(name, parent, min, max, oMin, oMax);
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (fontAsset != null) text.font = fontAsset;
        text.text = value;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private Button Button(string name, Transform parent, string value,
        Vector2 oMin, Vector2 oMax, Action onClick, bool active = false)
    {
        RectTransform rect = Box(name, parent, Vector2.zero, new Vector2(0, 1),
            oMin, oMax, active ? ActiveBack : ButtonBack);
        Image image = rect.GetComponent<Image>();
        image.raycastTarget = true;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => onClick?.Invoke());
        Label(name + " label", rect, value, 13, White,
            Vector2.zero, Vector2.one, new Vector2(5, 0), new Vector2(-5, 0),
            TextAlignmentOptions.Center);
        return button;
    }

    private void BuildTop()
    {
        RectTransform panel = Box("TOP TELEMETRY BAR", generatedRoot,
            new Vector2(0, 1), new Vector2(1, 1),
            new Vector2(22, -67), new Vector2(-22, -17), Back, true);
        Box("Accent", panel, new Vector2(0, .24f), new Vector2(0, .76f),
            new Vector2(14, 0), new Vector2(17, 0), Cyan);
        Label("Brand", panel, "EOSAT-1", 24, White,
            new Vector2(0, 0), new Vector2(.15f, 1), new Vector2(29, 0), Vector2.zero, bold: true);
        sunLabel = Label("Sun status", panel, "SUN / ECLIPSE", 14, Gold,
            new Vector2(.15f, 0), new Vector2(.29f, 1), Vector2.zero, Vector2.zero, bold: true);
        contactLabel = Label("Ground contact", panel, "WAITING FOR TELEMETRY", 14, Muted,
            new Vector2(.29f, 0), new Vector2(.49f, 1), Vector2.zero, Vector2.zero, bold: true);
        altitudeLabel = Label("Altitude", panel, "ALT -- km", 15, White,
            new Vector2(.49f, 0), new Vector2(.65f, 1), Vector2.zero, Vector2.zero);
        velocityLabel = Label("Velocity", panel, "VEL -- km/s", 15, White,
            new Vector2(.65f, 0), new Vector2(.82f, 1), Vector2.zero, Vector2.zero);
        sourceLabel = Label("Source", panel, "CSV TELEMETRY", 14, Cyan,
            new Vector2(.82f, 0), Vector2.one, Vector2.zero,
            new Vector2(-14, 0), TextAlignmentOptions.Center, true);
    }

    private void BuildBottom()
    {
        RectTransform panel = Box("BOTTOM PLAYBACK BAR", generatedRoot,
            Vector2.zero, new Vector2(1, 0),
            new Vector2(22, 17), new Vector2(-22, 84), Back, true);
        pauseButton = Button("Play Pause", panel, "PLAY",
            new Vector2(17, 11), new Vector2(77, -11), () =>
            {
                MonoBehaviour src = PlaybackSource();
                if (!Run(src, "TogglePause"))
                {
                    bool paused = Read(src, "IsPaused", out bool value) && value;
                    Run(src, "SetPaused", !paused);
                }
                UpdateDisplay();
            });
        pauseLabel = pauseButton.GetComponentInChildren<TMP_Text>();
        float[] speeds = { 1, 20, 40 };
        for (int i = 0; i < 3; i++)
        {
            float speed = speeds[i];
            string label = ((int)speed).ToString() + "x";
            speedButtons[i] = Button("Speed " + label, panel, label,
                new Vector2(87 + i * 55, 11), new Vector2(134 + i * 55, -11),
                () => Run(PlaybackSource(), "SetPlaybackSpeed", speed), i == 0);
        }
        timeLabel = Label("Mission elapsed time", panel, "T+ --:--:--", 15, White,
            Vector2.zero, new Vector2(0, 1), new Vector2(256, 0), new Vector2(379, 0));
        RectTransform sliderRect = Rect("Mission timeline", panel, Vector2.zero, Vector2.one,
            new Vector2(389, 12), new Vector2(-168, -12));
        // Full-height transparent target: the visible thin track is not the hit area.
        Image hitArea = sliderRect.gameObject.AddComponent<Image>();
        hitArea.color = new Color(0f, 0f, 0f, .008f);
        hitArea.canvasRenderer.cullTransparentMesh = false;
        hitArea.raycastTarget = true;
        seekSlider = sliderRect.gameObject.AddComponent<EOSATPlaybackTimeline>();
        seekSlider.direction = Slider.Direction.LeftToRight;
        seekSlider.navigation = new Navigation { mode = Navigation.Mode.None };
        seekSlider.ScrubStarted = () =>
        {
            heldReplay = PlaybackSource() as EOSATUnifiedReplay;
            heldTimelineId = ++nextTimelineHoldId;
            if (heldReplay != null) heldReplay.BeginTimelineHold(heldTimelineId);
        };
        seekSlider.ScrubEnded = ReleaseTimelineHold;
        seekSlider.minValue = 0;
        seekSlider.maxValue = 1;
        RectTransform track = Box("Track", sliderRect, new Vector2(0, .5f),
            new Vector2(1, .5f), new Vector2(0, -3), new Vector2(0, 3), C("1B354B"));
        RectTransform fill = Box("Fill", sliderRect, new Vector2(0, .5f),
            new Vector2(0, .5f), new Vector2(0, -3), new Vector2(0, 3), Cyan);
        RectTransform handle = Box("Handle", sliderRect, new Vector2(0, .5f),
            new Vector2(0, .5f), new Vector2(-6, -9), new Vector2(6, 9), White);
        seekSlider.fillRect = fill;
        seekSlider.handleRect = handle;
        seekSlider.targetGraphic = handle.GetComponent<Image>();
        // All slider input goes to its parent hit area, not the moving handle.
        seekSlider.targetGraphic.raycastTarget = false;
        seekSlider.onValueChanged.AddListener(value =>
        {
            Run(PlaybackSource(), "SeekNormalized", value);
            UpdateDisplay();
        });
        endLabel = Label("End time", panel, "of --:--:--", 14, Muted,
            new Vector2(1, 0), Vector2.one, new Vector2(-157, 0),
            new Vector2(-16, 0), TextAlignmentOptions.Center);
        playbackLabel = Label("Playback mode", panel, "WAITING FOR TELEMETRY", 11, Muted,
            new Vector2(.5f, 0), new Vector2(.5f, 1),
            new Vector2(-75, 20), new Vector2(75, 36), TextAlignmentOptions.Center);
    }

    private void ReleaseTimelineHold()
    {
        if (heldReplay != null) heldReplay.EndTimelineHold(heldTimelineId);
        heldReplay = null;
    }

    private void OnDisable()
    {
        if (seekSlider != null) seekSlider.CancelScrub();
        ReleaseTimelineHold();
    }

    private void OnDestroy()
    {
        ReleaseTimelineHold();
        if (roundedSprite == null) return;
        Texture2D texture = roundedSprite.texture;
        Destroy(roundedSprite);
        if (texture != null) Destroy(texture);
    }
}
