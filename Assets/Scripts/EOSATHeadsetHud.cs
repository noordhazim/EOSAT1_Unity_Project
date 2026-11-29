using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using Unity.XR.CoreUtils;

// One-time rig-relative position adjustment. No font, scale, rotation, parenting,
// event camera or raycaster changes. Optional existing HUD visibility controls.
[DisallowMultipleComponent]
[DefaultExecutionOrder(30000)]
public sealed class EOSATHeadsetHud : MonoBehaviour
{
    private static EOSATHeadsetHud instance;
    private readonly Dictionary<Canvas, Visibility> hiddenCanvases = new Dictionary<Canvas, Visibility>();
    private readonly Dictionary<Canvas, Vector3> originalPositions = new Dictionary<Canvas, Vector3>();
    // Original scene: 1.5 m forward, 2.4 x 1.35 m canvas. Keep the size;
    // advance only 0.10 m and lift 0.15 m relative to the original Camera Offset.
    private const float Lift = .15f;
    private const float Closer = .10f;
    private float nextScan;
    private bool lastY, hidden;

    private sealed class Visibility { public CanvasGroup group; public bool added; public float alpha; public bool interactable, blocks; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<EOSATHeadsetHud>() != null) return;
        GameObject host = new GameObject("EOSAT HUD position (runtime)");
        DontDestroyOnLoad(host);
        host.AddComponent<EOSATHeadsetHud>();
    }

    private void Awake() { instance = this; }

    public static bool IsHeadsetCanvas(Canvas canvas)
    {
        if (canvas == null || canvas.renderMode != RenderMode.WorldSpace ||
            (canvas.name != "SatelliteUI" && canvas.name != "SatelliteUI_VR")) return false;
        return canvas.GetComponentInParent<XROrigin>(true) != null ||
            (canvas.worldCamera != null && canvas.worldCamera.GetComponentInParent<XROrigin>(true) != null);
    }

    public static void HideHud() { if (instance != null) instance.SetHidden(true); }

    private void Update()
    {
        InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        bool y = left.isValid && left.TryGetFeatureValue(CommonUsages.secondaryButton, out bool pressed) && pressed;
        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        bool h = keyboard != null && keyboard.hKey.wasPressedThisFrame;
        if ((y && !lastY) || h) SetHidden(!hidden);
        lastY = y;
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + .5f;
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!IsHeadsetCanvas(c)) continue;
            PlaceOnce(c);
            if (hidden) Hide(c);
        }
        Prune(originalPositions); Prune(hiddenCanvases);
    }

    private void PlaceOnce(Canvas c)
    {
        if (originalPositions.ContainsKey(c) || !c.isActiveAndEnabled) return;
        XROrigin rig = c.GetComponentInParent<XROrigin>(true);
        Transform parent = c.transform.parent;
        // Only adjust the actual stationary rig canvas, never a desktop canvas,
        // a head-locked canvas or an unrelated world-space canvas.
        if (rig == null || rig.Camera == null || parent == null ||
            parent == rig.Camera.transform || parent.IsChildOf(rig.Camera.transform)) return;
        if (parent != rig.transform && parent.name != "Camera Offset") return;
        Vector3 original = c.transform.localPosition;
        // Guard unfamiliar scene layouts, including canvases with different distances.
        if (original.z < 1.25f || original.z > 1.75f) return;
        originalPositions.Add(c, original);
        c.transform.localPosition = original + new Vector3(0f, Lift, -Closer);
    }

    private static void Prune<T, V>(Dictionary<T, V> items) where T : UnityEngine.Object
    {
        List<T> dead = null;
        foreach (var pair in items) if (pair.Key == null) { if (dead == null) dead = new List<T>(); dead.Add(pair.Key); }
        if (dead != null) foreach (T key in dead) items.Remove(key);
    }

    private void SetHidden(bool value)
    {
        if (hidden == value) return;
        hidden = value;
        if (value)
        {
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (IsHeadsetCanvas(c)) Hide(c);
        }
        else RestoreVisibility();
    }

    private void Hide(Canvas c)
    {
        if (hiddenCanvases.ContainsKey(c)) return;
        CanvasGroup group = c.GetComponent<CanvasGroup>();
        bool added = group == null;
        if (added) group = c.gameObject.AddComponent<CanvasGroup>();
        hiddenCanvases.Add(c, new Visibility { group = group, added = added, alpha = group.alpha, interactable = group.interactable, blocks = group.blocksRaycasts });
        foreach (EOSATPlaybackTimeline timeline in c.GetComponentsInChildren<EOSATPlaybackTimeline>(true)) timeline.CancelScrub();
        EventSystem es = EventSystem.current;
        if (es != null && es.currentSelectedGameObject != null && es.currentSelectedGameObject.transform.IsChildOf(c.transform)) es.SetSelectedGameObject(null);
        group.alpha = 0f; group.interactable = false; group.blocksRaycasts = false;
    }

    private void RestoreVisibility()
    {
        foreach (var pair in hiddenCanvases)
        {
            Visibility s = pair.Value;
            if (s.group == null) continue;
            s.group.alpha = s.alpha; s.group.interactable = s.interactable; s.group.blocksRaycasts = s.blocks;
            // Keep a neutral group if added: destroying it this frame could race a second toggle.
        }
        hiddenCanvases.Clear();
    }

    private void OnDestroy()
    {
        RestoreVisibility();
        foreach (var pair in originalPositions)
            if (pair.Key != null) pair.Key.transform.localPosition = pair.Value;
        originalPositions.Clear();
        if (instance == this) instance = null;
    }
}
