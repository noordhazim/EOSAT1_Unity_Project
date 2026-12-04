using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Adds a small VR/mouse-friendly handle that slides SideMenuPanel off the
/// left edge and brings it back when pressed. Attach to the always-active
/// SatelliteUI object and assign SideMenuPanel in the Inspector.
/// </summary>
[DisallowMultipleComponent]
public sealed class SidePanelSlideToggle : MonoBehaviour
{
    [SerializeField] private RectTransform sideMenuPanel;
    [SerializeField, Min(1f)] private float slideSpeed = 12f;
    [SerializeField, Min(0f)] private float offscreenPadding = 8f;
    [SerializeField] private Vector2 handleSize = new Vector2(42f, 54f);
    [SerializeField] private bool startOpen = true;

    private RectTransform handleRect;
    private Button handleButton;
    private TMP_Text handleIcon;
    private CanvasGroup panelCanvasGroup;
    private Vector2 openPanelPosition;
    private Vector2 closedPanelPosition;
    private Vector2 openHandlePosition;
    private Vector2 closedHandlePosition;
    private bool isOpen;

    private static readonly Color Navy = Hex("0B2232");
    private static readonly Color NavyHover = Hex("12364B");
    private static readonly Color Cyan = Hex("45D7E8");
    private static readonly Color LightText = Hex("E7EEF7");

    private void Awake()
    {
        if (sideMenuPanel == null)
            sideMenuPanel = FindRectTransform("SideMenuPanel");

        if (sideMenuPanel == null)
        {
            Debug.LogError("SidePanelSlideToggle: assign the SideMenuPanel RectTransform.", this);
            enabled = false;
            return;
        }

        openPanelPosition = sideMenuPanel.anchoredPosition;
        closedPanelPosition = openPanelPosition + Vector2.left * (sideMenuPanel.rect.width + offscreenPadding);
        panelCanvasGroup = sideMenuPanel.GetComponent<CanvasGroup>();
        if (panelCanvasGroup == null)
            panelCanvasGroup = sideMenuPanel.gameObject.AddComponent<CanvasGroup>();

        CreateHandle();
        SetOpen(startOpen, true);
    }

    private void Update()
    {
        float blend = 1f - Mathf.Exp(-slideSpeed * Time.unscaledDeltaTime);
        Vector2 targetPanel = isOpen ? openPanelPosition : closedPanelPosition;
        Vector2 targetHandle = isOpen ? openHandlePosition : closedHandlePosition;

        sideMenuPanel.anchoredPosition = Vector2.Lerp(sideMenuPanel.anchoredPosition, targetPanel, blend);
        handleRect.anchoredPosition = Vector2.Lerp(handleRect.anchoredPosition, targetHandle, blend);

        if (Vector2.Distance(sideMenuPanel.anchoredPosition, targetPanel) < 0.1f)
            sideMenuPanel.anchoredPosition = targetPanel;
        if (Vector2.Distance(handleRect.anchoredPosition, targetHandle) < 0.1f)
            handleRect.anchoredPosition = targetHandle;
    }

    private void CreateHandle()
    {
        RectTransform parentRect = sideMenuPanel.parent as RectTransform;
        if (parentRect == null)
        {
            Debug.LogError("SidePanelSlideToggle: SideMenuPanel needs a RectTransform parent.", this);
            enabled = false;
            return;
        }

        GameObject handle = new GameObject("SidePanelToggleHandle",
            typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
        handle.transform.SetParent(parentRect, false);
        handle.transform.SetAsLastSibling();

        handleRect = handle.GetComponent<RectTransform>();
        handleRect.anchorMin = new Vector2(0f, 0.5f);
        handleRect.anchorMax = new Vector2(0f, 0.5f);
        handleRect.pivot = new Vector2(0f, 0.5f);
        handleRect.sizeDelta = handleSize;

        Image background = handle.GetComponent<Image>();
        background.color = Navy;
        background.raycastTarget = true;
        CopyButtonSprite(background);

        Outline outline = handle.GetComponent<Outline>();
        outline.effectColor = Cyan;
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        outline.useGraphicAlpha = false;

        handleButton = handle.GetComponent<Button>();
        handleButton.targetGraphic = background;
        handleButton.transition = Selectable.Transition.ColorTint;
        handleButton.navigation = new Navigation { mode = Navigation.Mode.None };
        ColorBlock colors = handleButton.colors;
        colors.normalColor = Navy;
        colors.highlightedColor = NavyHover;
        colors.pressedColor = Cyan;
        colors.selectedColor = Navy;
        colors.disabledColor = Navy;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        handleButton.colors = colors;
        handleButton.onClick.AddListener(ToggleOpen);

        GameObject icon = new GameObject("Icon", typeof(RectTransform), typeof(TextMeshProUGUI));
        icon.transform.SetParent(handleRect, false);
        RectTransform iconRect = icon.GetComponent<RectTransform>();
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.one;
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;

        handleIcon = icon.GetComponent<TextMeshProUGUI>();
        TMP_Text fontSource = FindFirstObjectByType<TMP_Text>(FindObjectsInactive.Include);
        if (fontSource != null)
            handleIcon.font = fontSource.font;
        else if (TMP_Settings.defaultFontAsset != null)
            handleIcon.font = TMP_Settings.defaultFontAsset;
        handleIcon.fontSize = 32f;
        handleIcon.fontStyle = FontStyles.Bold;
        handleIcon.color = LightText;
        handleIcon.alignment = TextAlignmentOptions.Center;
        handleIcon.raycastTarget = false;

        Vector3[] panelCorners = new Vector3[4];
        sideMenuPanel.GetWorldCorners(panelCorners);
        Vector3 panelRight = (panelCorners[2] + panelCorners[3]) * 0.5f;
        float panelRightFromParentLeft = parentRect.InverseTransformPoint(panelRight).x - parentRect.rect.xMin;
        openHandlePosition = new Vector2(panelRightFromParentLeft + 6f, 0f);
        closedHandlePosition = new Vector2(8f, 0f);
    }

    private void CopyButtonSprite(Image destination)
    {
        Button sample = sideMenuPanel.GetComponentInChildren<Button>(true);
        Image source = sample != null ? sample.targetGraphic as Image : null;
        if (source == null || source.sprite == null) return;

        destination.sprite = source.sprite;
        destination.type = source.type;
        destination.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
    }

    public void ToggleOpen()
    {
        SetOpen(!isOpen, false);
    }

    public void SetOpen(bool open, bool immediate = false)
    {
        isOpen = open;
        if (panelCanvasGroup != null)
        {
            panelCanvasGroup.interactable = open;
            panelCanvasGroup.blocksRaycasts = open;
        }

        if (handleIcon != null)
            handleIcon.text = open ? "‹" : "›";

        if (immediate && sideMenuPanel != null && handleRect != null)
        {
            sideMenuPanel.anchoredPosition = open ? openPanelPosition : closedPanelPosition;
            handleRect.anchoredPosition = open ? openHandlePosition : closedHandlePosition;
        }
    }

    private RectTransform FindRectTransform(string objectName)
    {
        foreach (RectTransform item in GetComponentsInChildren<RectTransform>(true))
            if (item.name == objectName) return item;

        foreach (RectTransform item in FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (item.name == objectName) return item;

        return null;
    }

    private static Color Hex(string value)
    {
        ColorUtility.TryParseHtmlString("#" + value, out Color color);
        return color;
    }
}
