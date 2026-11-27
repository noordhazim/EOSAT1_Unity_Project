using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class SolarPanelControlFix : MonoBehaviour
{
    [Header("Required hinges")]
    [SerializeField] private Transform nxHinge;
    [SerializeField] private Transform pxHinge;

    [Header("Angles")]
    [SerializeField] private SolarPanelController.RotationAxis rotationAxis =
        SolarPanelController.RotationAxis.Y;
    [SerializeField] private float nxDeployedAngle = 180f;
    [SerializeField] private float nxStowedAngle = -360f;
    [SerializeField] private float pxDeployedAngle = -180f;
    [SerializeField] private float pxStowedAngle = -360f;
    [SerializeField, Min(0f)] private float rotationSpeed = 60f;

    [Header("Replay")]
    [SerializeField] private EOSATUnifiedReplay replay;
    [SerializeField] private bool automaticEclipseControl = true;

    [Header("Buttons")]
    [SerializeField] private Button deployAllButton;
    [SerializeField] private Button retractAllButton;
    [SerializeField] private Button deployNXButton;
    [SerializeField] private Button retractNXButton;
    [SerializeField] private Button deployPXButton;
    [SerializeField] private Button retractPXButton;

    [Header("Optional wing status labels and fill images")]
    [SerializeField] private TMP_Text nxStatusText;
    [SerializeField] private TMP_Text pxStatusText;
    [SerializeField] private Image nxProgress;
    [SerializeField] private Image pxProgress;

    private bool nxDeployed;
    private bool pxDeployed;
    private bool hasEclipseState;
    private bool lastEclipseState;

    private Texture2D progressTexture;
    private Sprite progressSprite;

    private void Awake()
    {
        if (replay == null)
            replay = FindFirstObjectByType<EOSATUnifiedReplay>();

        CreateSolidProgressSprite();

        nxDeployed = IsCloserToDeployed(
            nxHinge, nxStowedAngle, nxDeployedAngle);

        pxDeployed = IsCloserToDeployed(
            pxHinge, pxStowedAngle, pxDeployedAngle);

        UpdateCombinedState();
    }

    private void OnEnable()
    {
        WireButton(deployAllButton, DeployAll);
        WireButton(retractAllButton, RetractAll);

        // If no separate retract button is assigned, the existing wing
        // button toggles that wing between deployed and stowed.
        WireButton(
            deployNXButton,
            retractNXButton == null ? ToggleNX : DeployNX);

        WireButton(retractNXButton, RetractNX);

        WireButton(
            deployPXButton,
            retractPXButton == null ? TogglePX : DeployPX);

        WireButton(retractPXButton, RetractPX);
    }

    private void OnDisable()
    {
        UnwireButton(deployAllButton, DeployAll);
        UnwireButton(retractAllButton, RetractAll);

        UnwireButton(
            deployNXButton,
            retractNXButton == null ? ToggleNX : DeployNX);

        UnwireButton(retractNXButton, RetractNX);

        UnwireButton(
            deployPXButton,
            retractPXButton == null ? TogglePX : DeployPX);

        UnwireButton(retractPXButton, RetractPX);
    }

    private void Start()
    {
        if (nxHinge == null || pxHinge == null)
            Debug.LogError(
                "Assign both NX and PX hinges to SolarPanelControlFix.",
                this);

        if (EventSystem.current == null)
            Debug.LogError(
                "No active EventSystem: UI buttons cannot receive clicks.",
                this);

        UpdateUI();
    }

    private void Update()
    {
        if (automaticEclipseControl && replay != null && replay.HasFrame)
            SetEclipseState(replay.InEclipse);

        float deltaTime = GetMotionDeltaTime();

        RotateHinge(
            nxHinge,
            nxDeployed ? nxDeployedAngle : nxStowedAngle,
            deltaTime);

        RotateHinge(
            pxHinge,
            pxDeployed ? pxDeployedAngle : pxStowedAngle,
            deltaTime);

        UpdateUI();
    }

    private void CreateSolidProgressSprite()
    {
        progressTexture = new Texture2D(
            1, 1, TextureFormat.RGBA32, false);

        progressTexture.SetPixel(0, 0, Color.white);
        progressTexture.Apply();

        progressSprite = Sprite.Create(
            progressTexture,
            new Rect(0, 0, 1, 1),
            new Vector2(0.5f, 0.5f),
            100f);

        ConfigureProgressImage(nxProgress);
        ConfigureProgressImage(pxProgress);
    }

    private void ConfigureProgressImage(Image image)
    {
        if (image == null)
            return;

        image.sprite = progressSprite;
        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Horizontal;
        image.fillOrigin = (int)Image.OriginHorizontal.Left;
        image.preserveAspect = false;
    }

    private float GetMotionDeltaTime()
    {
        if (automaticEclipseControl && replay != null)
        {
            if (replay.IsPaused)
                return 0f;

            return Time.unscaledDeltaTime * replay.PlaybackSpeed;
        }

        // Manual movement continues while the replay is paused.
        return Time.deltaTime;
    }

    private void SetEclipseState(bool inEclipse)
    {
        if (hasEclipseState && lastEclipseState == inEclipse)
            return;

        hasEclipseState = true;
        lastEclipseState = inEclipse;

        // Deploy in sunlight; stow in eclipse.
        nxDeployed = !inEclipse;
        pxDeployed = !inEclipse;

        UpdateCombinedState();

        Debug.Log(
            $"Eclipse={inEclipse}; panel target=" +
            $"{(inEclipse ? "STOWED" : "DEPLOYED")}",
            this);
    }

    public void DeployAll()
    {
        EnterManualControl();
        nxDeployed = true;
        pxDeployed = true;
        UpdateCombinedState();
    }

    public void RetractAll()
    {
        EnterManualControl();
        nxDeployed = false;
        pxDeployed = false;
        UpdateCombinedState();
    }

    public void ToggleNX()
    {
        EnterManualControl();
        nxDeployed = !nxDeployed;
        UpdateCombinedState();
    }

    public void TogglePX()
    {
        EnterManualControl();
        pxDeployed = !pxDeployed;
        UpdateCombinedState();
    }

    public void DeployNX()
    {
        EnterManualControl();
        nxDeployed = true;
        UpdateCombinedState();
    }

    public void RetractNX()
    {
        EnterManualControl();
        nxDeployed = false;
        UpdateCombinedState();
    }

    public void DeployPX()
    {
        EnterManualControl();
        pxDeployed = true;
        UpdateCombinedState();
    }

    public void RetractPX()
    {
        EnterManualControl();
        pxDeployed = false;
        UpdateCombinedState();
    }

    public void ResumeAutomaticControl()
    {
        automaticEclipseControl = true;
        hasEclipseState = false;
    }

    private void EnterManualControl()
    {
        automaticEclipseControl = false;
        Debug.Log("Solar panel controls switched to MANUAL.", this);
    }

    private void UpdateCombinedState()
    {
        SolarPanelController oldController =
            GetComponent<SolarPanelController>();

        if (oldController != null)
            oldController.panelsDeployed = nxDeployed && pxDeployed;
    }

    private void RotateHinge(
        Transform hinge,
        float targetAngle,
        float deltaTime)
    {
        if (hinge == null || deltaTime <= 0f)
            return;

        Vector3 euler = hinge.localEulerAngles;
        float current = GetAxisAngle(euler);

        float next = Mathf.MoveTowardsAngle(
            current,
            targetAngle,
            rotationSpeed * deltaTime);

        SetAxisAngle(hinge, next);
    }

    private bool IsCloserToDeployed(
        Transform hinge,
        float stowedAngle,
        float deployedAngle)
    {
        if (hinge == null)
            return false;

        float current = GetAxisAngle(hinge.localEulerAngles);

        return Mathf.Abs(Mathf.DeltaAngle(current, deployedAngle)) <
               Mathf.Abs(Mathf.DeltaAngle(current, stowedAngle));
    }

    private float GetProgress(
        Transform hinge,
        float stowedAngle,
        float deployedAngle)
    {
        if (hinge == null)
            return 0f;

        float travel = Mathf.Abs(
            Mathf.DeltaAngle(stowedAngle, deployedAngle));

        if (travel < 0.001f)
            return 1f;

        float current = GetAxisAngle(hinge.localEulerAngles);
        float remaining = Mathf.Abs(
            Mathf.DeltaAngle(current, deployedAngle));

        return Mathf.Clamp01(1f - remaining / travel);
    }

    private void UpdateUI()
    {
        float nxPercent = GetProgress(
            nxHinge, nxStowedAngle, nxDeployedAngle);

        float pxPercent = GetProgress(
            pxHinge, pxStowedAngle, pxDeployedAngle);

        if (nxProgress != null)
            nxProgress.fillAmount = nxPercent;

        if (pxProgress != null)
            pxProgress.fillAmount = pxPercent;

        if (nxStatusText != null)
            nxStatusText.text = GetStatus(nxDeployed, nxPercent);

        if (pxStatusText != null)
            pxStatusText.text = GetStatus(pxDeployed, pxPercent);

        UpdateButtonLabel(
            deployNXButton,
            retractNXButton == null
                ? (nxDeployed ? "Retract NX" : "Deploy NX")
                : "Deploy NX");

        UpdateButtonLabel(
            deployPXButton,
            retractPXButton == null
                ? (pxDeployed ? "Retract PX" : "Deploy PX")
                : "Deploy PX");
    }

    private string GetStatus(bool deployed, float progress)
    {
        int percent = Mathf.RoundToInt(progress * 100f);

        if (deployed)
            return percent >= 100
                ? "DEPLOYED 100%"
                : $"DEPLOYING {percent}%";

        return percent <= 0
            ? "STOWED 0%"
            : $"RETRACTING {percent}%";
    }

    private void UpdateButtonLabel(Button button, string label)
    {
        if (button == null)
            return;

        TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);

        if (text != null)
            text.text = label;
    }

    private float GetAxisAngle(Vector3 euler)
    {
        switch (rotationAxis)
        {
            case SolarPanelController.RotationAxis.X: return euler.x;
            case SolarPanelController.RotationAxis.Y: return euler.y;
            case SolarPanelController.RotationAxis.Z: return euler.z;
            default: return euler.y;
        }
    }

    private void SetAxisAngle(Transform hinge, float angle)
    {
        if (hinge == null)
            return;

        Vector3 euler = hinge.localEulerAngles;

        switch (rotationAxis)
        {
            case SolarPanelController.RotationAxis.X: euler.x = angle; break;
            case SolarPanelController.RotationAxis.Y: euler.y = angle; break;
            case SolarPanelController.RotationAxis.Z: euler.z = angle; break;
        }

        hinge.localEulerAngles = euler;
    }

    private void WireButton(
        Button button,
        UnityEngine.Events.UnityAction action)
    {
        if (button == null)
            return;

        button.interactable = true;
        button.onClick.RemoveListener(action);
        button.onClick.AddListener(action);
    }

    private void UnwireButton(
        Button button,
        UnityEngine.Events.UnityAction action)
    {
        if (button != null)
            button.onClick.RemoveListener(action);
    }

    private void OnDestroy()
    {
        if (progressSprite != null)
            Destroy(progressSprite);

        if (progressTexture != null)
            Destroy(progressTexture);
    }
}