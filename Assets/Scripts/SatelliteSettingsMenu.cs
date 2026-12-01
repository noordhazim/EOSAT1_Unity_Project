using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Builds the Settings tab at runtime. Attach this to SatelliteUI (or another
/// always-active UI object), then assign Settings Content and the scene objects.
/// </summary>
[DefaultExecutionOrder(32000)]
public class SatelliteSettingsMenu : MonoBehaviour
{
    [Header("Existing UI")]
    [SerializeField] private RectTransform settingsContent;
    [SerializeField] private Canvas uiCanvas;

    [Header("Earth visuals")]
    [SerializeField] private Transform earth;
    [SerializeField] private Renderer[] earthRenderers;
    [SerializeField] private GameObject cloudLayer;
    [SerializeField] private GameObject atmosphereGlow;

    [Header("Defaults")]
    [SerializeField, Range(0.6f, 1.5f)] private float defaultEarthScale = 1f;
    [SerializeField, Range(0f, 80f)] private float defaultTransparencyPercent = 0f;
    [SerializeField, HideInInspector] private bool defaultCloudsOn = true;
    [SerializeField] private bool defaultAtmosphereOn = true;

    private static readonly Color PanelColor = Hex("081321");
    private static readonly Color CardColor = Hex("10243A");
    private static readonly Color TrackColor = Hex("20364F");
    private static readonly Color TextColor = Hex("E7EEF7");
    private static readonly Color MutedColor = Hex("AABBD0");
    private static readonly Color CyanColor = Hex("45D7E8");
    private static readonly Color TealColor = Hex("64E2BE");

    private Vector3 earthInitialScale;
    private Vector3 cloudsInitialScale;
    private Vector3 atmosphereInitialScale;
    private bool orbitPathOn = true;
    private bool syncingOrbitToggle;
    private int textSizeChoice = 2;
    private readonly List<TMP_Text> appTexts = new List<TMP_Text>();
    private readonly List<float> initialFontSizes = new List<float>();
    private readonly List<float> initialMinFontSizes = new List<float>();
    private readonly List<float> initialMaxFontSizes = new List<float>();
    private readonly List<bool> initialAutoSizingStates = new List<bool>();
    private readonly List<Text> legacyAppTexts = new List<Text>();
    private readonly List<float> initialLegacyFontSizes = new List<float>();
    private readonly List<Material> earthMaterials = new List<Material>();
    private readonly Dictionary<string, System.Action<bool>> toggleSetters =
        new Dictionary<string, System.Action<bool>>();
    private TMP_Text colorVisionLabel;
    private int displayedColorMode = -1;
    private bool built;
    private string selectedContentName;
    private RectTransform[] contentPanels;
    private static readonly string[] ContentPanelNames =
        { "DashboardContent", "SatelliteContent", "TelemetryContent", "SettingsContent" };

    private void Start()
    {
        if (settingsContent == null)
            settingsContent = FindRectTransform("SettingsContent");

        if (settingsContent == null)
        {
            settingsContent = CreateSettingsContent();
        }

        if (settingsContent == null)
        {
            Debug.LogError("SatelliteSettingsMenu: couldn't find SideMenuPanel to create SettingsContent.", this);
            return;
        }

        // Content panels must render below the tab buttons, which are siblings
        // under SideMenuPanel. Otherwise the generated viewport can cover them.
        settingsContent.SetAsFirstSibling();

        if (uiCanvas == null)
            uiCanvas = settingsContent.GetComponentInParent<Canvas>();

        // Remove only the old comfort overlay, never the separate warning effect.
        if (uiCanvas != null)
        {
            Transform oldOverlay = uiCanvas.transform.Find("ComfortVignette");
            if (oldOverlay != null)
            {
                oldOverlay.gameObject.SetActive(false);
                Destroy(oldOverlay.gameObject);
            }
        }

        if (earth == null)
            earth = FindTransform("Earth");
        if (earth != null)
            earthInitialScale = earth.localScale;

        bool hasEarthRenderer = false;
        if (earthRenderers != null)
            foreach (Renderer item in earthRenderers)
                if (item != null) { hasEarthRenderer = true; break; }
        if (!hasEarthRenderer && earth != null)
            earthRenderers = earth.GetComponentsInChildren<Renderer>(true);

        if (cloudLayer == null)
            cloudLayer = FindGameObject("Earth_Clouds");
        if (atmosphereGlow == null)
            atmosphereGlow = FindGameObject("Earth_Atmosphere");

        if (cloudLayer != null)
            cloudsInitialScale = cloudLayer.transform.localScale;
        if (atmosphereGlow != null)
            atmosphereInitialScale = atmosphereGlow.transform.localScale;

        if (earthRenderers != null)
        {
            foreach (Renderer renderer in earthRenderers)
            {
                if (renderer == null) continue;
                foreach (Material material in renderer.materials)
                    if (material != null) earthMaterials.Add(material);
            }
        }

        CacheAppText();
        BuildMenu();
        ResetSettingsValues();
        WireTabs();
        CacheContentPanels();
        ShowContent("DashboardContent");
    }

    private RectTransform CreateSettingsContent()
    {
        RectTransform sideMenu = FindRectTransform("SideMenuPanel");
        if (sideMenu == null) return null;

        RectTransform panel = CreateRect("SettingsContent", sideMenu);
        RectTransform template = FindRectTransform("DashboardContent");
        if (template == null) template = FindRectTransform("SatelliteContent");
        if (template != null)
        {
            panel.anchorMin = template.anchorMin;
            panel.anchorMax = template.anchorMax;
            panel.pivot = template.pivot;
            panel.anchoredPosition = template.anchoredPosition;
            panel.sizeDelta = template.sizeDelta;
            panel.localScale = template.localScale;
        }
        panel.gameObject.SetActive(false);
        return panel;
    }

    private void WireTabs()
    {
        RectTransform sideMenu = FindRectTransform("SideMenuPanel");
        if (sideMenu == null) return;

        WireTab(sideMenu, "TabDashboard", "DashboardContent");
        WireTab(sideMenu, "TabSatellite", "SatelliteContent");
        WireTab(sideMenu, "TabTelemetry", "TelemetryContent");
        WireTab(sideMenu, "TabSettings", "SettingsContent");
    }

    private void WireTab(Transform sideMenu, string tabName, string contentName)
    {
        Transform tab = sideMenu.Find(tabName);
        Button button = tab != null ? tab.GetComponent<Button>() : null;
        if (button == null && tab != null)
            button = tab.GetComponentInChildren<Button>(true);
        if (button == null)
        {
            Debug.LogWarning($"SatelliteSettingsMenu: couldn't find Button on {tabName}.", this);
            return;
        }

        // Let any existing click handlers finish first, then enforce one active
        // page. This prevents SettingsContent from remaining visible behind the
        // newly selected tab when another script also handles tab clicks.
        button.onClick.AddListener(() => StartCoroutine(ShowContentAfterClick(contentName)));
    }

    private IEnumerator ShowContentAfterClick(string contentName)
    {
        yield return null;
        ShowContent(contentName);
    }

    private void LateUpdate()
    {
        RefreshColorVisionLabel();
        RefreshAstronomyLabel();
        // Other UI scripts can reactivate their own panel during Update. Enforce
        // the selected page after those handlers have finished for this frame.
        if (!string.IsNullOrEmpty(selectedContentName))
            ApplyContentVisibility(selectedContentName);
        // Keep the two HUD instances in agreement if a second canvas is used.
        if (settingsContent != null && settingsContent.gameObject.activeInHierarchy)
        {
            TelemetryOrbitPath path = FindFirstObjectByType<TelemetryOrbitPath>();
            if (path != null && path.IsVisible != orbitPathOn)
            {
                syncingOrbitToggle = true;
                SetToggleValue("OrbitpathToggle", path.IsVisible);
                syncingOrbitToggle = false;
            }
        }
    }

    private void ShowContent(string contentName)
    {
        selectedContentName = contentName;
        ApplyContentVisibility(contentName);
        Debug.Log($"SatelliteSettingsMenu: switched to {contentName}.", this);
    }

    private void ApplyContentVisibility(string contentName)
    {
        Transform contentParent = settingsContent != null ? settingsContent.parent : null;
        if (contentParent == null)
        {
            Debug.LogError("SatelliteSettingsMenu: SettingsContent has no SideMenuPanel parent.", this);
            return;
        }

        if (contentPanels == null)
            CacheContentPanels();

        if (contentPanels == null) return;
        foreach (RectTransform panel in contentPanels)
        {
            if (panel == null) continue;
            bool isContentPanel = false;
            foreach (string name in ContentPanelNames)
                if (panel.name == name) { isContentPanel = true; break; }
            if (!isContentPanel) continue;

            bool shouldBeActive = panel.name == contentName;
            if (panel.gameObject.activeSelf != shouldBeActive)
                panel.gameObject.SetActive(shouldBeActive);
        }
    }

    private void CacheContentPanels()
    {
        Transform contentParent = settingsContent != null ? settingsContent.parent : null;
        if (contentParent == null) return;

        List<RectTransform> found = new List<RectTransform>();
        RectTransform[] descendants = contentParent.GetComponentsInChildren<RectTransform>(true);
        foreach (RectTransform item in descendants)
        {
            if (item == null) continue;
            foreach (string name in ContentPanelNames)
            {
                if (item.name != name) continue;
                found.Add(item);
                break;
            }
        }
        contentPanels = found.ToArray();
    }

    // Public Unity Button hook in case the project's existing tab handler
    // doesn't expose the newly generated SettingsContent panel.
    public void ShowSettings()
    {
        if (settingsContent == null)
        {
            settingsContent = FindRectTransform("SettingsContent");
        }
        ShowContent("SettingsContent");
    }

    private void CacheAppText()
    {
        // Use the whole UI canvas as the search root. The settings component
        // can be attached to a nested object, while Dashboard and camera-view
        // labels may live elsewhere under the same canvas.
        Transform searchRoot = uiCanvas != null ? uiCanvas.transform : transform;

        TMP_Text[] allTmpTexts = searchRoot.GetComponentsInChildren<TMP_Text>(true);
        foreach (TMP_Text text in allTmpTexts)
        {
            if (text == null || text.transform.IsChildOf(settingsContent)) continue;
            appTexts.Add(text);
            initialFontSizes.Add(text.fontSize);
            initialMinFontSizes.Add(text.fontSizeMin);
            initialMaxFontSizes.Add(text.fontSizeMax);
            initialAutoSizingStates.Add(text.enableAutoSizing);
        }

        // Some older panels (notably Dashboard camera-view buttons) use the
        // legacy uGUI Text component instead of TextMeshPro. Include those too
        // so the global size setting affects every page consistently.
        Text[] allLegacyTexts = searchRoot.GetComponentsInChildren<Text>(true);
        foreach (Text text in allLegacyTexts)
        {
            if (text == null || text.transform.IsChildOf(settingsContent)) continue;
            legacyAppTexts.Add(text);
            initialLegacyFontSizes.Add(text.fontSize);
        }
    }

    private void BuildMenu()
    {
        if (built) return;
        built = true;

        Transform previous = settingsContent.Find("GeneratedSettingsMenu");
        if (previous != null)
        {
            if (Application.isPlaying) Destroy(previous.gameObject);
            else DestroyImmediate(previous.gameObject);
        }

        RectTransform root = CreateRect("GeneratedSettingsMenu", settingsContent);
        Stretch(root);
        Image rootImage = root.gameObject.AddComponent<Image>();
        rootImage.color = PanelColor;
        rootImage.raycastTarget = false;

        ScrollRect scroll = root.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        // Do not let a previous scroll gesture move buttons during a new press.
        scroll.inertia = false;
        scroll.scrollSensitivity = 30f;

        RectTransform viewport = CreateRect("Viewport", root);
        Stretch(viewport);
        Image viewportImage = viewport.gameObject.AddComponent<Image>();
        viewportImage.color = Color.white;
        viewportImage.raycastTarget = true;
        viewport.gameObject.AddComponent<Mask>().showMaskGraphic = false;

        RectTransform content = CreateRect("SettingsList", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        VerticalLayoutGroup list = content.gameObject.AddComponent<VerticalLayoutGroup>();
        // Leave room for the four tab buttons above the generated settings list.
        list.padding = new RectOffset(12, 12, 68, 8);
        list.spacing = 4f;
        list.childControlWidth = true;
        list.childControlHeight = true;
        list.childForceExpandWidth = true;
        list.childForceExpandHeight = false;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll.viewport = viewport;
        scroll.content = content;

        AddSectionLabel(content, "CONTROLS");
        AddButton(content, "Controller controls", OpenControllerHelp, CardColor, TextColor, 38f);
        if (EOSATHeadsetHud.IsHeadsetCanvas(uiCanvas))
            AddButton(content, "Hide full HUD (Y / H)", EOSATHeadsetHud.HideHud, CardColor, TextColor, 38f);

        AddSectionLabel(content, "ENVIRONMENT");
        AddAstronomyCard(content);
        AddSectionLabel(content, "EARTH");
        AddSliderCard(content, "Earth size", "1.0×", 0.6f, 1.5f, defaultEarthScale,
            value =>
            {
                ApplyEarthScale(value);
            }, value => value.ToString("F1") + "×");
        AddSliderCard(content, "Earth transparency", "0%", 0f, 80f, defaultTransparencyPercent,
            SetEarthTransparency, value => Mathf.RoundToInt(value) + "%");
        AddToggleCard(content, "Orbit path", true, SetOrbitPathVisible);

        AddSectionLabel(content, "ACCESSIBILITY");
        AddTextSizeCard(content);
        AddColorVisionCard(content);
        AddButton(content, "Reset to defaults", ResetToDefaults, CardColor, TextColor, 38f);
    }

    private void OpenControllerHelp()
    {
        VRFeatureControls controls = FindFirstObjectByType<VRFeatureControls>();
        if (controls != null)
            controls.ShowControlsHelp();
        else
            Debug.LogWarning("SatelliteSettingsMenu: VRFeatureControls is not present in the scene.", this);
    }

    private void AddSectionLabel(Transform parent, string title)
    {
        TMP_Text label = CreateText("Section_" + title, parent, title, 12f, MutedColor);
        label.fontStyle = FontStyles.Bold;
        LayoutElement layout = label.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 23f;
    }

    private void AddSliderCard(Transform parent, string title, string initialValue,
        float min, float max, float initial, UnityEngine.Events.UnityAction<float> changed,
        System.Func<float, string> format)
    {
        RectTransform card = CreateCard(parent, title.Replace(" ", "") + "Card", 66f);
        VerticalLayoutGroup vertical = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vertical.padding = new RectOffset(10, 10, 7, 6);
        vertical.spacing = 3f;
        vertical.childControlWidth = true;
        vertical.childControlHeight = true;
        vertical.childForceExpandWidth = true;
        vertical.childForceExpandHeight = false;

        RectTransform heading = CreateRect("Heading", card);
        heading.gameObject.AddComponent<LayoutElement>().preferredHeight = 25f;
        HorizontalLayoutGroup row = heading.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = true;
        TMP_Text titleText = CreateText("Title", heading, title, 13f, TextColor);
        titleText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        TMP_Text valueText = CreateText("Value", heading, initialValue, 13f, CyanColor);
        valueText.alignment = TextAlignmentOptions.Right;

        Slider slider = CreateSlider(card);
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = initial;
        slider.onValueChanged.AddListener(value =>
        {
            valueText.text = format(value);
            changed(value);
        });
        valueText.text = format(initial);
        changed(initial);
    }

    private Slider CreateSlider(Transform parent)
    {
        RectTransform sliderRect = CreateRect("Slider", parent);
        sliderRect.gameObject.AddComponent<LayoutElement>().preferredHeight = 14f;

        RectTransform background = CreateRect("Background", sliderRect);
        Stretch(background);
        Image backgroundImage = background.gameObject.AddComponent<Image>();
        backgroundImage.color = TrackColor;
        backgroundImage.sprite = BuiltinUISprite();
        backgroundImage.type = Image.Type.Sliced;

        RectTransform fillArea = CreateRect("Fill Area", sliderRect);
        fillArea.anchorMin = new Vector2(0f, 0f);
        fillArea.anchorMax = new Vector2(1f, 1f);
        fillArea.offsetMin = new Vector2(0f, 3f);
        fillArea.offsetMax = new Vector2(-7f, -3f);
        RectTransform fill = CreateRect("Fill", fillArea);
        Stretch(fill);
        Image fillImage = fill.gameObject.AddComponent<Image>();
        fillImage.color = CyanColor;
        fillImage.sprite = BuiltinUISprite();
        fillImage.type = Image.Type.Sliced;

        RectTransform handleArea = CreateRect("Handle Slide Area", sliderRect);
        Stretch(handleArea);
        RectTransform handle = CreateRect("Handle", handleArea);
        handle.sizeDelta = new Vector2(16f, 16f);
        Image handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = TextColor;
        handleImage.sprite = BuiltinUISprite();
        handleImage.type = Image.Type.Sliced;

        Slider slider = sliderRect.gameObject.AddComponent<Slider>();
        slider.direction = Slider.Direction.LeftToRight;
        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImage;
        return slider;
    }

    private void AddToggleCard(Transform parent, string title, bool initial,
        UnityEngine.Events.UnityAction<bool> changed)
    {
        RectTransform card = CreateCard(parent, title.Replace(" ", "") + "Toggle", 43f);
        HorizontalLayoutGroup row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(10, 10, 4, 4);
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = true;

        TMP_Text label = CreateText("Title", card, title, 13f, TextColor);
        label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        Button toggle = AddButton(card, initial ? "ON" : "OFF", null,
            initial ? new Color(CyanColor.r, CyanColor.g, CyanColor.b, 0.20f) : TrackColor,
            initial ? CyanColor : MutedColor, 27f);
        LayoutElement buttonLayout = toggle.gameObject.GetComponent<LayoutElement>();
        buttonLayout.preferredWidth = 56f;
        buttonLayout.minWidth = 56f;
        bool state = initial;
        string key = title.Replace(" ", "") + "Toggle";
        System.Action<bool> setState = value =>
        {
            state = value;
            TMP_Text buttonText = toggle.GetComponentInChildren<TMP_Text>();
            if (buttonText != null) buttonText.text = state ? "ON" : "OFF";
            Image image = toggle.GetComponent<Image>();
            if (image != null) image.color = state
                ? new Color(CyanColor.r, CyanColor.g, CyanColor.b, 0.20f)
                : TrackColor;
            if (buttonText != null) buttonText.color = state ? CyanColor : MutedColor;
            changed(state);
        };
        toggleSetters[key] = setState;
        toggle.onClick.AddListener(() =>
        {
            setState(!state);
        });
        setState(initial);
    }

    // Same native Unity Button as the orbit toggle, with explicit fitting.
    // The replay owns the mode, so desktop and XR canvases never diverge.
    private TMP_Text astronomyModeLabel;
    private Button astronomyModeButton;
    private EOSATUnifiedReplay astronomyReplay;
    private void AddAstronomyCard(Transform parent)
    {
        RectTransform card = CreateCard(parent, "AstronomyModeCard", 43f);
        HorizontalLayoutGroup row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(10, 10, 4, 4);
        row.spacing = 6f;
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = true;
        TMP_Text title = CreateText("Title", card, "Environment date", 13f, TextColor);
        title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        FitSkyLabel(title, 17f);
        astronomyModeButton = AddButton(card, "Today", () =>
        {
            if (astronomyReplay == null) astronomyReplay = FindFirstObjectByType<EOSATUnifiedReplay>();
            if (astronomyReplay != null) astronomyReplay.ToggleAstronomyMode();
            RefreshAstronomyLabel();
        }, TrackColor, CyanColor, 27f);
        astronomyModeButton.gameObject.name = "AstronomyModeButton";
        LayoutElement layout = astronomyModeButton.GetComponent<LayoutElement>();
        layout.minWidth = 116f;
        layout.preferredWidth = 116f;
        astronomyModeLabel = astronomyModeButton.GetComponentInChildren<TMP_Text>(true);
        FitSkyLabel(astronomyModeLabel, 17f);
        RefreshAstronomyLabel();
    }

    private static void FitSkyLabel(TMP_Text label, float size)
    {
        if (label == null) return;
        label.fontSize = size;
        label.fontSizeMin = 10f;
        label.fontSizeMax = size;
        label.enableAutoSizing = true;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.margin = new Vector4(2f, 0f, 2f, 0f);
        label.raycastTarget = false;
    }

    private void RefreshAstronomyLabel()
    {
        if (astronomyModeButton == null || astronomyModeLabel == null) return;
        if (astronomyReplay == null) astronomyReplay = FindFirstObjectByType<EOSATUnifiedReplay>();
        bool ready = astronomyReplay != null && astronomyReplay.HasFrame && astronomyReplay.isActiveAndEnabled;
        bool active = ready && astronomyReplay.IsAstronomyMode;
        string value = !ready ? "Loading" : active ? "Today" : "Mission date";
        if (astronomyModeLabel.text != value) astronomyModeLabel.text = value;
        astronomyModeLabel.color = active ? EOSATColorVision.Positive(CyanColor) : TextColor;
        astronomyModeButton.interactable = ready;
        Image background = astronomyModeButton.targetGraphic as Image;
        if (background != null) background.color = active ? EOSATColorVision.Selection(Hex("124C5D")) : TrackColor;
    }

    private void AddColorVisionCard(Transform parent)
    {
        RectTransform card = CreateCard(parent, "ColorVisionCard", 43f);
        HorizontalLayoutGroup row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(10, 10, 4, 4);
        row.spacing = 6f;
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = true;
        TMP_Text title = CreateText("Title", card, "Colorblind mode", 13f, TextColor);
        title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        FitSkyLabel(title, 17f);
        Button choice = AddButton(card, EOSATColorVision.Mode == 0 ? "Off" : EOSATColorVision.Name, () =>
        {
            EOSATColorVision.Next();
            RefreshColorVisionLabel();
        }, TrackColor, CyanColor, 30f);
        choice.gameObject.name = "ColorVisionModeButton";
        LayoutElement layout = choice.GetComponent<LayoutElement>();
        layout.minWidth = 148f;
        layout.preferredWidth = 148f;
        colorVisionLabel = choice.GetComponentInChildren<TMP_Text>(true);
        colorVisionLabel.enableAutoSizing = true;
        colorVisionLabel.fontSizeMin = 10f;
        colorVisionLabel.fontSizeMax = 17f;
        colorVisionLabel.textWrappingMode = TextWrappingModes.NoWrap;
        colorVisionLabel.overflowMode = TextOverflowModes.Truncate;
        colorVisionLabel.margin = new Vector4(4f, 1f, 4f, 1f);
        RefreshColorVisionLabel();
    }

    private void RefreshColorVisionLabel()
    {
        if (colorVisionLabel == null || displayedColorMode == EOSATColorVision.Mode) return;
        displayedColorMode = EOSATColorVision.Mode;
        colorVisionLabel.text = EOSATColorVision.Mode == 0 ? "Off" : EOSATColorVision.Name;
        colorVisionLabel.color = EOSATColorVision.Positive(CyanColor);
    }

    private void AddTextSizeCard(Transform parent)
    {
        RectTransform card = CreateCard(parent, "TextSizeCard", 74f);
        VerticalLayoutGroup vertical = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vertical.padding = new RectOffset(10, 10, 5, 5);
        vertical.spacing = 3f;
        vertical.childControlWidth = true;
        vertical.childControlHeight = true;
        vertical.childForceExpandWidth = true;
        vertical.childForceExpandHeight = false;
        TMP_Text label = CreateText("Title", card, "Text size", 13f, TextColor);
        label.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

        RectTransform buttons = CreateRect("Choices", card);
        buttons.gameObject.AddComponent<LayoutElement>().preferredHeight = 37f;
        HorizontalLayoutGroup row = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.spacing = 6f;
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = true;
        row.childForceExpandHeight = true;

        string[] names = { "Small", "Medium", "Large" };
        Button[] choices = new Button[3];
        for (int i = 0; i < names.Length; i++)
        {
            int choice = i;
            choices[i] = AddButton(buttons, names[i], () => SetTextSize(choice),
                choice == textSizeChoice ? new Color(CyanColor.r, CyanColor.g, CyanColor.b, 0.18f) : CardColor,
                choice == textSizeChoice ? CyanColor : TextColor, 32f);
        }
    }

    private void SetTextSize(int choice)
    {
        textSizeChoice = Mathf.Clamp(choice, 0, 2);
        float[] factors = { 0.9f, 1f, 1.1f };
        for (int i = 0; i < appTexts.Count && i < initialFontSizes.Count; i++)
        {
            TMP_Text text = appTexts[i];
            if (text == null) continue;

            float factor = factors[textSizeChoice];
            // Preserve the selected original size as the upper limit. Only
            // labels that need more room will render smaller.
            bool wasAuto = i < initialAutoSizingStates.Count && initialAutoSizingStates[i];
            float requested = initialFontSizes[i] * factor;
            float limit = wasAuto && i < initialMaxFontSizes.Count
                ? initialMaxFontSizes[i] * factor : requested;
            float minimum = wasAuto && i < initialMinFontSizes.Count
                ? initialMinFontSizes[i] * factor : requested;
            EOSATLabelFit.ApplyTMP(text, requested, limit, minimum);
        }

        for (int i = 0; i < legacyAppTexts.Count && i < initialLegacyFontSizes.Count; i++)
        {
            if (legacyAppTexts[i] != null)
                EOSATLabelFit.ApplyLegacy(legacyAppTexts[i], Mathf.RoundToInt(
                    initialLegacyFontSizes[i] * factors[textSizeChoice]));
        }

        Transform choices = settingsContent.Find("GeneratedSettingsMenu/Viewport/SettingsList/TextSizeCard/Choices");
        if (choices == null) return;
        for (int i = 0; i < choices.childCount; i++)
        {
            bool selected = i == textSizeChoice;
            Button button = choices.GetChild(i).GetComponent<Button>();
            if (button == null) continue;
            Image image = button.GetComponent<Image>();
            if (image != null) image.color = selected
                ? new Color(CyanColor.r, CyanColor.g, CyanColor.b, 0.18f)
                : CardColor;
            TMP_Text text = button.GetComponentInChildren<TMP_Text>();
            if (text != null) text.color = selected ? CyanColor : TextColor;
        }
    }

    private void SetEarthTransparency(float percent)
    {
        float alpha = 1f - Mathf.Clamp(percent, 0f, 80f) / 100f;
        bool changedAnyMaterial = false;
        // Keep cached original materials (including originals temporarily replaced
        // by Sun View), and also inspect the currently assigned Earth graph.
        // sharedMaterials does not create another set of material instances.
        var targets = new HashSet<Material>(earthMaterials);
        if (earth != null)
        {
            foreach (Renderer renderer in earth.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                    if (IsEarthDayNight(material)) targets.Add(material);
        }
        foreach (Material material in targets)
        {
            if (material == null) continue;
            if (IsEarthDayNight(material))
            {
                // Earth_DayNight_Test is authored as Transparent / Alpha in the
                // Inspector. Preserve its compiled shader variant and render state.
                // Do not apply generic Standard/URP/HDRP keyword overrides to it.
                string opacity = FindEarthOpacityProperty(material);
                if (opacity != null)
                {
                    material.SetFloat(opacity, alpha);
                    changedAnyMaterial = true;
                    if (percent <= .001f || percent >= 79.99f)
                        Debug.Log($"EOSAT Earth transparency: {material.name}, shader={material.shader.name}, {opacity}={material.GetFloat(opacity):F2}, queue={material.renderQueue}", this);
                }
                else
                    Debug.LogWarning("EOSAT Earth transparency: Earth_DayNight has no exposed float Opacity property. Check the Shader Graph Blackboard and Fragment Alpha connection.", this);
                continue;
            }
            Color color;
            if (material.HasProperty("_BaseColor"))
            {
                color = material.GetColor("_BaseColor");
                color.a = alpha;
                material.SetColor("_BaseColor", color);
            }
            if (material.HasProperty("_Color"))
            {
                color = material.GetColor("_Color");
                color.a = alpha;
                material.SetColor("_Color", color);
            }

            bool hasColor = material.HasProperty("_BaseColor") || material.HasProperty("_Color");
            if (material.HasProperty("_Opacity")) material.SetFloat("_Opacity", alpha);

            // Configure built-in Standard, URP Lit, and compatible custom shaders
            // for alpha blending. Setting color alpha alone has no visible effect
            // when the material remains in opaque rendering mode.
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f); // URP
            if (material.HasProperty("_SurfaceType")) material.SetFloat("_SurfaceType", 1f); // HDRP-compatible
            if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 3f); // Standard: Transparent
            if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
            if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite", 0);
            if (material.HasProperty("_AlphaClip")) material.SetFloat("_AlphaClip", 0f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            changedAnyMaterial |= hasColor || material.HasProperty("_Opacity");
        }

        if (earthMaterials.Count > 0 && !changedAnyMaterial)
            Debug.LogWarning("Earth transparency: the assigned Earth shader has no _BaseColor, _Color, or _Opacity property, so this slider cannot change it. Use a transparent-capable material/shader.", this);
    }

    private static bool IsEarthDayNight(Material material)
    {
        return material != null && material.shader != null &&
               material.shader.name == "Shader Graphs/Earth_DayNight";
    }

    private static string FindEarthOpacityProperty(Material material)
    {
        if (material.HasProperty("_Opacity")) return "_Opacity";
        Shader shader = material.shader;
        // Shader Graph's Blackboard display name and generated reference name
        // need not be identical. Resolve the actual shader reference in the player.
        for (int i = 0; i < shader.GetPropertyCount(); i++)
        {
            var type = shader.GetPropertyType(i);
            if (type != UnityEngine.Rendering.ShaderPropertyType.Float &&
                type != UnityEngine.Rendering.ShaderPropertyType.Range) continue;
            if (string.Equals(shader.GetPropertyDescription(i), "Opacity", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(shader.GetPropertyName(i).TrimStart('_'), "Opacity", System.StringComparison.OrdinalIgnoreCase))
                return shader.GetPropertyName(i);
        }
        return null;
    }

    private void ApplyEarthScale(float multiplier)
    {
        if (earth != null && earthInitialScale != Vector3.zero)
            earth.localScale = earthInitialScale * multiplier;

        // These are separate scene objects in this project, so scale their shells
        // with the globe. If either is parented under Earth, it already inherits scale.
        if (cloudLayer != null && (earth == null || !cloudLayer.transform.IsChildOf(earth)))
            cloudLayer.transform.localScale = cloudsInitialScale * multiplier;

        if (atmosphereGlow != null && (earth == null || !atmosphereGlow.transform.IsChildOf(earth)))
            atmosphereGlow.transform.localScale = atmosphereInitialScale * multiplier;
    }

    public void ResetToDefaults()
    {
        EOSATColorVision.SetMode(0);
        RefreshColorVisionLabel();
        ResetSettingsValues();
    }

    private void ResetSettingsValues()
    {
        ApplyEarthScale(defaultEarthScale);
        orbitPathOn = true;
        if (cloudLayer != null) cloudLayer.SetActive(false);
        SetEarthTransparency(defaultTransparencyPercent);
        SetTextSize(2);

        // Reflect default values in the generated controls.
        SetSliderValue("EarthsizeCard", defaultEarthScale);
        SetSliderValue("EarthtransparencyCard", defaultTransparencyPercent);
        SetToggleValue("OrbitpathToggle", true);
    }

    private void SetOrbitPathVisible(bool value)
    {
        orbitPathOn = value;
        if (syncingOrbitToggle) return;
        foreach (TelemetryOrbitPath path in FindObjectsByType<TelemetryOrbitPath>(FindObjectsSortMode.None))
            path.SetVisible(value);
    }

    private void SetSliderValue(string cardName, float value)
    {
        if (settingsContent == null) return;
        Transform card = settingsContent.Find("GeneratedSettingsMenu/Viewport/SettingsList/" + cardName);
        Slider slider = card != null ? card.GetComponentInChildren<Slider>(true) : null;
        if (slider != null) slider.SetValueWithoutNotify(value);
    }

    private void SetToggleValue(string objectName, bool value)
    {
        if (toggleSetters.TryGetValue(objectName, out System.Action<bool> setState))
            setState(value);
    }

    private RectTransform CreateCard(Transform parent, string name, float height)
    {
        RectTransform card = CreateRect(name, parent);
        Image image = card.gameObject.AddComponent<Image>();
        image.color = CardColor;
        image.sprite = BuiltinUISprite();
        image.type = Image.Type.Sliced;
        LayoutElement layout = card.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = height;
        layout.preferredHeight = height;
        return card;
    }

    private Button AddButton(Transform parent, string title, UnityEngine.Events.UnityAction action,
        Color background, Color foreground, float height)
    {
        RectTransform rect = CreateRect(title.Replace(" ", "") + "Button", parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = background;
        image.sprite = BuiltinUISprite();
        image.type = Image.Type.Sliced;
        Button button = rect.gameObject.AddComponent<EOSATSettingsButton>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = background;
        colors.highlightedColor = new Color(Mathf.Min(1f, background.r + 0.08f), Mathf.Min(1f, background.g + 0.08f), Mathf.Min(1f, background.b + 0.08f), background.a);
        colors.pressedColor = new Color(CyanColor.r, CyanColor.g, CyanColor.b, 0.35f);
        button.colors = colors;
        if (action != null) button.onClick.AddListener(action);
        TMP_Text text = CreateText("Label", rect, title, 13f, foreground);
        Stretch(text.rectTransform);
        text.alignment = TextAlignmentOptions.Center;
        LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = height;
        layout.preferredHeight = height;
        return button;
    }

    private TMP_Text CreateText(string name, Transform parent, string value, float size, Color color)
    {
        RectTransform rect = CreateRect(name, parent);
        TMP_Text text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size < 13f ? 15f : 17f;
        text.color = color;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Sprite BuiltinUISprite()
    {
        return Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd");
    }

    private RectTransform FindRectTransform(string objectName)
    {
        // UI panels must be found inside this SatelliteUI instance. A scene-wide
        // search returns the desktop canvas first when a second VR canvas exists,
        // leaving the VR tabs connected to the desktop content.
        RectTransform[] rects = GetComponentsInChildren<RectTransform>(true);
        foreach (RectTransform rect in rects)
            if (rect.name == objectName) return rect;
        return null;
    }

    private static Transform FindTransform(string objectName)
    {
        Transform[] transforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Transform item in transforms)
            if (item.name == objectName) return item;
        return null;
    }

    private static GameObject FindGameObject(string objectName)
    {
        Transform found = FindTransform(objectName);
        return found != null ? found.gameObject : null;
    }

    private static Color Hex(string value)
    {
        ColorUtility.TryParseHtmlString("#" + value, out Color color);
        return color;
    }
}
