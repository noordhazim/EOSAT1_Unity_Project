using TMPro;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.UI;

/// <summary>
/// Maps XR controller features to camera zoom and the side menu toggle.
/// The control guide opens from the Controller controls button in Settings.
/// </summary>
[DisallowMultipleComponent]
public sealed class VRFeatureControls : MonoBehaviour
{
    [Header("Scene references")]
    [SerializeField] private FourViewCameraController cameraController;
    [SerializeField] private SidePanelSlideToggle sidePanelToggle;
    [SerializeField] private Canvas hintCanvas;

    [Header("Controller settings")]
    [SerializeField, Range(0.05f, 0.9f)] private float zoomDeadZone = 0.2f;
    [SerializeField] private XRNode menuController = XRNode.LeftHand;
    [SerializeField] private XRNode zoomController = XRNode.RightHand;

    private bool menuButtonWasPressed;
    private InputDevice leftDevice;
    private InputDevice rightDevice;
    private GameObject controlsDialog;

    private void Awake()
    {
        if (cameraController == null)
            cameraController = FindFirstObjectByType<FourViewCameraController>();
        if (sidePanelToggle == null)
            sidePanelToggle = FindFirstObjectByType<SidePanelSlideToggle>();
        if (hintCanvas == null)
            hintCanvas = FindSatelliteCanvas();

        BuildControlsDialog();
    }

    private void Update()
    {
        if (cameraController == null || sidePanelToggle == null)
            return;

        leftDevice = GetDevice(menuController, leftDevice);
        rightDevice = GetDevice(zoomController, rightDevice);

        bool menuPressed = leftDevice.isValid &&
                           leftDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool pressed) &&
                           pressed;
        if (menuPressed && !menuButtonWasPressed)
            sidePanelToggle.ToggleOpen();
        menuButtonWasPressed = menuPressed;

        Vector2 stick = Vector2.zero;
        if (rightDevice.isValid)
            rightDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick);

        // Keyboard fallback lets you try the same actions in Unity's laptop preview.
        if (Input.GetKeyDown(KeyCode.M))
            sidePanelToggle.ToggleOpen();

        float zoomInput = Mathf.Abs(stick.y) >= zoomDeadZone ? stick.y : 0f;
        if (Input.GetKey(KeyCode.Equals) || Input.GetKey(KeyCode.KeypadPlus))
            zoomInput = 1f;
        if (Input.GetKey(KeyCode.Minus) || Input.GetKey(KeyCode.KeypadMinus))
            zoomInput = -1f;

        cameraController.ApplyControllerZoom(zoomInput, Time.unscaledDeltaTime);
    }

    public void ShowControlsHelp()
    {
        if (controlsDialog != null)
            controlsDialog.SetActive(true);
    }

    public void HideControlsHelp()
    {
        if (controlsDialog != null)
            controlsDialog.SetActive(false);
    }

    private void BuildControlsDialog()
    {
        if (hintCanvas == null)
        {
            Debug.LogWarning("VRFeatureControls: assign the SatelliteUI Canvas to show the controls guide.", this);
            return;
        }

        controlsDialog = new GameObject("Controller Controls Help", typeof(RectTransform), typeof(Image));
        controlsDialog.transform.SetParent(hintCanvas.transform, false);
        Stretch(controlsDialog.GetComponent<RectTransform>());

        Image dimmer = controlsDialog.GetComponent<Image>();
        dimmer.color = new Color(0.01f, 0.025f, 0.05f, 0.48f);
        dimmer.raycastTarget = true;

        RectTransform card = CreateRect("Help Card", controlsDialog.transform);
        card.anchorMin = new Vector2(0.5f, 0.5f);
        card.anchorMax = new Vector2(0.5f, 0.5f);
        card.pivot = new Vector2(0.5f, 0.5f);
        card.anchoredPosition = Vector2.zero;
        card.sizeDelta = new Vector2(620f, 430f);

        Image cardImage = card.gameObject.AddComponent<Image>();
        cardImage.color = new Color(0.035f, 0.105f, 0.16f, 1f);
        cardImage.sprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd");
        cardImage.type = Image.Type.Sliced;
        cardImage.raycastTarget = true;
        Outline outline = card.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.27f, 0.84f, 0.91f, 1f);
        outline.effectDistance = new Vector2(2f, -2f);

        TMP_Text title = CreateText("Title", card, "CONTROLLER CONTROLS", 27f, Color.white);
        title.fontStyle = FontStyles.Bold;
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = new Vector2(0f, 1f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.pivot = new Vector2(0.5f, 1f);
        titleRect.offsetMin = new Vector2(32f, -78f);
        titleRect.offsetMax = new Vector2(-32f, -28f);
        title.alignment = TextAlignmentOptions.Center;

        TMP_Text body = CreateText(
            "Instructions",
            card,
            "LEFT CONTROLLER\nX  Hide or show the side menu\nY  Hide or show the entire HUD\n\nRIGHT CONTROLLER\nStick up / down  Zoom in / out\n\nLAPTOP PREVIEW\nM  Side menu    H  Full HUD    + / −  Zoom",
            21f,
            new Color(0.88f, 0.94f, 0.98f, 1f)
        );
        RectTransform bodyRect = body.rectTransform;
        bodyRect.anchorMin = new Vector2(0f, 0f);
        bodyRect.anchorMax = new Vector2(1f, 1f);
        bodyRect.offsetMin = new Vector2(42f, 86f);
        bodyRect.offsetMax = new Vector2(-42f, -88f);
        body.alignment = TextAlignmentOptions.Center;
        body.textWrappingMode = TextWrappingModes.Normal;

        RectTransform closeRect = CreateRect("GotItButton", card);
        closeRect.anchorMin = new Vector2(0.5f, 0f);
        closeRect.anchorMax = new Vector2(0.5f, 0f);
        closeRect.pivot = new Vector2(0.5f, 0f);
        closeRect.anchoredPosition = new Vector2(0f, 22f);
        closeRect.sizeDelta = new Vector2(180f, 44f);
        Image closeImage = closeRect.gameObject.AddComponent<Image>();
        closeImage.color = new Color(0.08f, 0.32f, 0.38f, 1f);
        closeImage.sprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd");
        closeImage.type = Image.Type.Sliced;
        Button closeButton = closeRect.gameObject.AddComponent<Button>();
        closeButton.targetGraphic = closeImage;
        closeButton.onClick.AddListener(HideControlsHelp);
        TMP_Text closeLabel = CreateText("Label", closeRect, "GOT IT", 16f, Color.white);
        Stretch(closeLabel.rectTransform);
        closeLabel.fontStyle = FontStyles.Bold;
        closeLabel.alignment = TextAlignmentOptions.Center;

        controlsDialog.SetActive(false);
    }

    private static Canvas FindSatelliteCanvas()
    {
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Canvas canvas in canvases)
            if (canvas.renderMode == RenderMode.WorldSpace && canvas.name.Contains("SatelliteUI"))
                return canvas;
        foreach (Canvas canvas in canvases)
            if (canvas.renderMode == RenderMode.WorldSpace)
                return canvas;
        return null;
    }

    private static InputDevice GetDevice(XRNode node, InputDevice current)
    {
        return current.isValid ? current : InputDevices.GetDeviceAtXRNode(node);
    }

    private TMP_Text CreateText(string objectName, Transform parent, string value, float size, Color color)
    {
        RectTransform rect = CreateRect(objectName, parent);
        TMP_Text text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        TMP_Text fontSource = FindFirstObjectByType<TMP_Text>(FindObjectsInactive.Include);
        if (fontSource != null)
            text.font = fontSource.font;
        else if (TMP_Settings.defaultFontAsset != null)
            text.font = TMP_Settings.defaultFontAsset;
        return text;
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject child = new GameObject(objectName, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return child.GetComponent<RectTransform>();
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
