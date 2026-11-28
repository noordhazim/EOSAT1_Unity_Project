using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Switches solar wing control between sunlight/eclipse-driven AUTO and button-driven MANUAL.
/// Put this component on an always-active object such as SatelliteUI.
/// </summary>
public sealed class SolarWingControlMode : MonoBehaviour
{
    [Header("Required references")]
    [SerializeField] private EOSATUnifiedReplay replay;
    [SerializeField] private Toggle autoModeToggle;
    [SerializeField] private RectTransform solarWingsHeader;
    [SerializeField] private RectTransform wingNXCard;

    [Header("Existing manual wing controls")]
    [Tooltip("Add the NX/PX deploy and retract buttons, plus Deploy All and Retract All if present.")]
    [SerializeField] private Button[] manualWingButtons;

    [Header("Optional status text")]
    [SerializeField] private TMP_Text modeLabel;

    [Header("Startup")]
    [SerializeField] private bool startInAuto = true;

    private bool[] originalInteractableStates;
    private bool currentAutoMode;
    private Image toggleCardImage;

    private void Awake()
    {
        if (replay == null)
            replay = FindFirstObjectByType<EOSATUnifiedReplay>(FindObjectsInactive.Include);

        if (solarWingsHeader == null)
            solarWingsHeader = FindRectTransform("SolarWingsHeader");
        if (wingNXCard == null)
            wingNXCard = FindRectTransform("WingNXCard");

        if (manualWingButtons != null)
        {
            originalInteractableStates = new bool[manualWingButtons.Length];
            for (int i = 0; i < manualWingButtons.Length; i++)
                originalInteractableStates[i] = manualWingButtons[i] != null && manualWingButtons[i].interactable;
        }
    }

    private void OnEnable()
    {
        if (autoModeToggle != null)
            autoModeToggle.onValueChanged.AddListener(SetAutoMode);
    }

    private void Start()
    {
        if (autoModeToggle != null)
            autoModeToggle.SetIsOnWithoutNotify(startInAuto);

        StyleToggle();
        PositionToggleBesideHeader();
        SetAutoMode(startInAuto);
    }

    private void Update()
    {
        // The replay/HUD can be created by another Start method in this project.
        if (replay == null)
            replay = FindFirstObjectByType<EOSATUnifiedReplay>(FindObjectsInactive.Include);

        if (replay != null)
        {
            // Wing buttons own hinge motion in both modes. AUTO explicitly invokes
            // the existing deploy/retract controls when sunlight state changes.
            replay.animateSolarWings = false;
            if (currentAutoMode)
                ApplyAutomaticStateIfNeeded();
        }
    }

    private void OnDisable()
    {
        if (autoModeToggle != null)
            autoModeToggle.onValueChanged.RemoveListener(SetAutoMode);
    }

    /// <summary>Can also be called from a UI Toggle's On Value Changed event.</summary>
    public void SetAutoMode(bool automatic)
    {
        currentAutoMode = automatic;
        if (replay != null)
            replay.animateSolarWings = false;

        // Force a fresh command whenever the user switches back to AUTO, even if
        // the spacecraft is still in the same sunlight/eclipse interval.
        hasAppliedAutoState = false;
        if (automatic)
            ApplyAutomaticStateIfNeeded();

        if (manualWingButtons != null)
        {
            for (int i = 0; i < manualWingButtons.Length; i++)
            {
                Button button = manualWingButtons[i];
                if (button == null) continue;

                bool wasInteractable = originalInteractableStates != null &&
                    i < originalInteractableStates.Length && originalInteractableStates[i];
                button.interactable = !automatic && wasInteractable;
            }
        }

        if (modeLabel != null)
            modeLabel.text = automatic ? "AUTO — follows replay" : "MANUAL — use wing controls";

        SetToggleLabel(automatic ? "AUTO" : "MANUAL");
    }

    private bool hasAppliedAutoState;
    private bool lastAutoEclipseState;

    private void ApplyAutomaticStateIfNeeded()
    {
        if (replay == null || !replay.HasFrame) return;

        bool inEclipse = replay.InEclipse;
        if (hasAppliedAutoState && inEclipse == lastAutoEclipseState) return;

        Button command = FindManualButton(inEclipse ? "RetractAllButton" : "DeployAllButton");
        if (command == null)
        {
            Debug.LogWarning("SolarWingControlMode: assign DeployAllButton and RetractAllButton in Manual Wing Buttons.", this);
            return;
        }

        // Invoke the existing UI action so its wing animation and status display
        // stay in sync with the satellite controls.
        command.onClick.Invoke();
        lastAutoEclipseState = inEclipse;
        hasAppliedAutoState = true;
    }

    private Button FindManualButton(string objectName)
    {
        if (manualWingButtons == null) return null;
        foreach (Button button in manualWingButtons)
            if (button != null && button.name == objectName) return button;
        return null;
    }

    private void PositionToggleBesideHeader()
    {
        if (autoModeToggle == null || solarWingsHeader == null) return;

        RectTransform toggleRect = autoModeToggle.transform as RectTransform;
        RectTransform parentRect = solarWingsHeader.parent as RectTransform;
        if (toggleRect == null || parentRect == null) return;

        // Keep the toggle beside the heading even when the panel's size changes.
        if (toggleRect.parent != parentRect)
            toggleRect.SetParent(parentRect, false);

        LayoutGroup parentLayout = parentRect.GetComponent<LayoutGroup>();
        if (parentLayout != null)
        {
            LayoutElement layoutElement = toggleRect.GetComponent<LayoutElement>();
            if (layoutElement == null) layoutElement = toggleRect.gameObject.AddComponent<LayoutElement>();
            layoutElement.ignoreLayout = true;
        }

        Vector3 headerCenterWorld = solarWingsHeader.TransformPoint(solarWingsHeader.rect.center);
        float headerCenterY = parentRect.InverseTransformPoint(headerCenterWorld).y;

        float rightEdge = parentRect.rect.xMax - 10f;
        if (wingNXCard != null)
        {
            Vector3[] corners = new Vector3[4];
            wingNXCard.GetWorldCorners(corners);
            Vector3 cardRightCenter = (corners[2] + corners[3]) * 0.5f;
            rightEdge = parentRect.InverseTransformPoint(cardRightCenter).x;
        }

        toggleRect.anchorMin = Vector2.one;
        toggleRect.anchorMax = Vector2.one;
        toggleRect.pivot = new Vector2(1f, 0.5f);
        toggleRect.anchoredPosition = new Vector2(rightEdge - parentRect.rect.xMax,
            headerCenterY - parentRect.rect.yMax);
        toggleRect.SetAsLastSibling();
    }

    private void SetToggleLabel(string value)
    {
        if (autoModeToggle == null) return;

        Color labelColor = HexColor(value == "AUTO" ? "64E2BE" : "45D7E8");

        TMP_Text[] tmpLabels = autoModeToggle.GetComponentsInChildren<TMP_Text>(true);
        if (tmpLabels.Length > 0)
        {
            tmpLabels[0].text = value;
            tmpLabels[0].color = labelColor;
            tmpLabels[0].fontSize = 16f;
            tmpLabels[0].enableAutoSizing = false;
            tmpLabels[0].fontStyle = FontStyles.Bold;
            return;
        }

        Text[] legacyLabels = autoModeToggle.GetComponentsInChildren<Text>(true);
        if (legacyLabels.Length > 0)
        {
            legacyLabels[0].text = value;
            legacyLabels[0].color = labelColor;
            legacyLabels[0].fontSize = 16;
            legacyLabels[0].fontStyle = FontStyle.Bold;
            legacyLabels[0].alignment = TextAnchor.MiddleLeft;
            legacyLabels[0].horizontalOverflow = HorizontalWrapMode.Overflow;
        }
    }

    private void StyleToggle()
    {
        if (autoModeToggle == null) return;

        RectTransform toggleRect = autoModeToggle.transform as RectTransform;
        if (toggleRect != null)
            toggleRect.sizeDelta = new Vector2(132f, 30f);

        // Give the control a dark card with a cyan outline, matching the HUD buttons.
        toggleCardImage = autoModeToggle.GetComponent<Image>();
        if (toggleCardImage == null)
            toggleCardImage = autoModeToggle.gameObject.AddComponent<Image>();
        toggleCardImage.color = Color.white;
        toggleCardImage.raycastTarget = true;
        autoModeToggle.targetGraphic = toggleCardImage;

        Outline outline = autoModeToggle.GetComponent<Outline>();
        if (outline == null) outline = autoModeToggle.gameObject.AddComponent<Outline>();
        outline.effectColor = HexColor("45D7E8");
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        outline.useGraphicAlpha = false;

        Transform background = autoModeToggle.transform.Find("Background");
        Image backgroundImage = background != null ? background.GetComponent<Image>() : null;
        if (backgroundImage != null)
            backgroundImage.color = HexColor("10243A");

        if (autoModeToggle.graphic != null)
            autoModeToggle.graphic.color = HexColor("45D7E8");

        ColorBlock colors = autoModeToggle.colors;
        colors.normalColor = HexColor("10243A");
        colors.highlightedColor = HexColor("183A50");
        colors.pressedColor = HexColor("0B1C2E");
        colors.selectedColor = HexColor("10243A");
        colors.disabledColor = HexColor("10243A");
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        autoModeToggle.colors = colors;
        autoModeToggle.transition = Selectable.Transition.ColorTint;
    }

    private static Color HexColor(string html)
    {
        ColorUtility.TryParseHtmlString("#" + html, out Color color);
        return color;
    }

    private RectTransform FindRectTransform(string objectName)
    {
        foreach (RectTransform item in GetComponentsInChildren<RectTransform>(true))
            if (item.name == objectName) return item;

        foreach (RectTransform item in FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (item.name == objectName) return item;

        return null;
    }
}
