using UnityEngine;
using UnityEngine.UI;

public class UISelectionHighlighter : MonoBehaviour
{
    [Header("Camera presets: Earth, Sun, Payload, Solar Panels, Free")]
    [SerializeField] private Button[] cameraViewButtons = new Button[5];
    [SerializeField] private Button resetButton;

    [Header("Top tabs: Dashboard, Satellite, Telemetry, Settings")]
    [SerializeField] private Button[] mainTabButtons = new Button[4];

    [Header("Starting selections")]
    [SerializeField] private int startingCameraIndex = 0;
    [SerializeField] private int startingTabIndex = 0;

    [Header("Highlight colors")]
    [SerializeField] private Color selectedCameraColor =
        new Color(0.25f, 0.85f, 0.95f, 1f);
    [SerializeField] private Color selectedTabColor =
        new Color(0.06f, 0.38f, 0.47f, 1f);
    [SerializeField] private Color outlineColor =
        new Color(0.25f, 0.9f, 1f, 1f);

    [SerializeField] private Vector2 outlineDistance = new Vector2(2f, -2f);

    private Color[] cameraOriginalColors;
    private Color[] tabOriginalColors;
    private int cameraSelection, tabSelection;
    private int lastColorMode = -1;

    private void Awake()
    {
        cameraOriginalColors = SaveOriginalColors(cameraViewButtons);
        tabOriginalColors = SaveOriginalColors(mainTabButtons);
    }

    private void Start()
    {
        for (int i = 0; i < cameraViewButtons.Length; i++)
        {
            if (cameraViewButtons[i] == null) continue;

            int index = i;
            cameraViewButtons[i].transition = Selectable.Transition.None;
            cameraViewButtons[i].onClick.AddListener(() => SelectCamera(index));
        }

        for (int i = 0; i < mainTabButtons.Length; i++)
        {
            if (mainTabButtons[i] == null) continue;

            int index = i;
            mainTabButtons[i].transition = Selectable.Transition.None;
            mainTabButtons[i].onClick.AddListener(() => SelectTab(index));
        }

        if (resetButton != null)
            resetButton.onClick.AddListener(() => SelectCamera(startingCameraIndex));

        SelectCamera(startingCameraIndex);
        SelectTab(startingTabIndex);
    }

    private void LateUpdate()
    {
        if (lastColorMode == EOSATColorVision.Mode) return;
        lastColorMode = EOSATColorVision.Mode;
        SelectCamera(cameraSelection);
        SelectTab(tabSelection);
    }

    private Color[] SaveOriginalColors(Button[] buttons)
    {
        Color[] colors = new Color[buttons.Length];

        for (int i = 0; i < buttons.Length; i++)
        {
            Graphic graphic = GetGraphic(buttons[i]);
            colors[i] = graphic != null ? graphic.color : Color.white;
        }

        return colors;
    }

    private Graphic GetGraphic(Button button)
    {
        if (button == null) return null;
        if (button.targetGraphic != null) return button.targetGraphic;
        return button.GetComponent<Graphic>();
    }

    private void SelectCamera(int selectedIndex)
    {
        cameraSelection = selectedIndex;
        ApplySelection(
            cameraViewButtons,
            cameraOriginalColors,
            selectedIndex,
            selectedCameraColor
        );
    }

    private void SelectTab(int selectedIndex)
    {
        tabSelection = selectedIndex;
        ApplySelection(
            mainTabButtons,
            tabOriginalColors,
            selectedIndex,
            selectedTabColor
        );
    }

    private void ApplySelection(
        Button[] buttons,
        Color[] originalColors,
        int selectedIndex,
        Color selectedColor)
    {
        if (buttons == null || originalColors == null) return;

        for (int i = 0; i < buttons.Length; i++)
        {
            Graphic graphic = GetGraphic(buttons[i]);
            if (graphic == null) continue;

            bool selected = i == selectedIndex;
            graphic.color = selected ? EOSATColorVision.Selection(selectedColor) : originalColors[i];

            Outline outline = graphic.GetComponent<Outline>();

            if (selected)
            {
                if (outline == null)
                    outline = graphic.gameObject.AddComponent<Outline>();

                outline.effectColor = EOSATColorVision.Outline(outlineColor);
                outline.effectDistance = outlineDistance;
                outline.useGraphicAlpha = true;
                outline.enabled = true;
            }
            else if (outline != null)
            {
                outline.enabled = false;
            }
        }
    }
}