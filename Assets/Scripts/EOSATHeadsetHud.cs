using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using Unity.XR.CoreUtils;

// VR-only level, rig-relative foreground HUD. Calibrate from tracked eye pose once.
// Retain the previous stationary placement when no XR device is active.
[DisallowMultipleComponent]
[DefaultExecutionOrder(30000)]
public sealed class EOSATHeadsetHud : MonoBehaviour
{
    private static EOSATHeadsetHud instance;
    private readonly Dictionary<Canvas, Visibility> hiddenCanvases = new Dictionary<Canvas, Visibility>();
    private readonly List<Placement> placements = new List<Placement>();
    // Desktop fallback: retain the original stationary adjustment.
    // In XR, fit the entire dashboard to a comfortable central viewing area.
    private const float Lift = .15f;
    private const float Closer = .10f;
    private const float EyeDistance = 1.10f;
    private const float WidthPerDistance = 1.35f;
    private const float HeightPerDistance = .76f;

    private sealed class Placement
    {
        public Canvas canvas;
        public Transform parent;
        public Vector3 position, scale;
        public Quaternion rotation;
        public Camera eventCamera;
        public int sibling;
        public bool vrPlaced;
        public XROrigin rig;
    }
    private sealed class Anchor
    {
        public Vector3 eyeLocal, forwardLocal;
    }
    private readonly Dictionary<XROrigin, Anchor> anchors = new Dictionary<XROrigin, Anchor>();
    private float nextScan;
    private float trackingReadyAt = -1f;
    private bool lastY, hidden;

    private sealed class Visibility { public CanvasGroup group; public bool added; public float alpha; public bool interactable, blocks; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<EOSATHeadsetHud>() != null) return;
        GameObject host = new GameObject("EOSAT Stationary Eye-Level HUD (runtime)");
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
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + .5f;
            for (int i = placements.Count - 1; i >= 0; i--)
            {
                Placement p = placements[i];
                if (p.canvas != null && IsHeadsetCanvas(p.canvas)) continue;
                if (p.canvas != null) RestorePlacement(p);
                placements.RemoveAt(i);
            }
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!IsHeadsetCanvas(c)) continue;
                if (c.isActiveAndEnabled && !placements.Exists(p => p.canvas == c))
                {
                    Transform t = c.transform;
                    placements.Add(new Placement { canvas = c, parent = t.parent,
                        position = t.localPosition, rotation = t.localRotation,
                        scale = t.localScale, eventCamera = c.worldCamera,
                        sibling = t.GetSiblingIndex() });
                }
                if (hidden) Hide(c);
            }
            Prune(hiddenCanvases);
        }
        // Use a valid tracked pose once, not a continuously tracked head transform.
        // The anchor is local to the XR rig, so simulation camera motion is preserved.
        bool xrActive = XRSettings.isDeviceActive;
        InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        bool tracked = head.isValid &&
            (!head.TryGetFeatureValue(CommonUsages.isTracked, out bool isTracked) || isTracked);
        if (!xrActive)
        {
            anchors.Clear();
            trackingReadyAt = -1f;
        }
        else if (!tracked) trackingReadyAt = -1f;
        else if (trackingReadyAt < 0f) trackingReadyAt = Time.unscaledTime + .35f;
        Prune(anchors);
        foreach (Placement p in placements)
        {
            if (p.canvas == null || !p.canvas.isActiveAndEnabled) continue;
            XROrigin rig = p.canvas.GetComponentInParent<XROrigin>(true);
            if (rig == null && p.canvas.worldCamera != null)
                rig = p.canvas.worldCamera.GetComponentInParent<XROrigin>(true);
            Camera eye = rig != null ? rig.Camera : null;
            if (xrActive && eye != null && eye.isActiveAndEnabled)
            {
                if (p.vrPlaced && p.rig != rig) RestorePlacement(p);
                if (!anchors.TryGetValue(rig, out Anchor anchor))
                {
                    if (!tracked || trackingReadyAt < 0f || Time.unscaledTime < trackingReadyAt) continue;
                    Transform root = rig.transform;
                    Vector3 forward = Vector3.ProjectOnPlane(root.InverseTransformDirection(eye.transform.forward), Vector3.up);
                    // When the user looks almost straight up/down, use rig forward.
                    if (forward.sqrMagnitude < .04f) forward = Vector3.forward;
                    anchor = new Anchor { eyeLocal = root.InverseTransformPoint(eye.transform.position), forwardLocal = forward.normalized };
                    anchors.Add(rig, anchor);
                }
                PlaceLevel(p, rig, eye, anchor);
            }
            else PlaceStationary(p, rig);
        }
    }

    private static void PlaceLevel(Placement p, XROrigin rig, Camera camera, Anchor anchor)
    {
        RectTransform rect = p.canvas.transform as RectTransform;
        if (rect == null) return;
        float width = rect.rect.width, height = rect.rect.height;
        if (width <= .01f || height <= .01f) return;
        Transform root = rig.transform;
        Quaternion level = Quaternion.LookRotation(anchor.forwardLocal, Vector3.up);
        float d = Mathf.Max(EyeDistance, camera.nearClipPlane + .10f);
        float uniform = Mathf.Min(d * WidthPerDistance / width, d * HeightPerDistance / height);
        // Account for rig scale in the fixed placement. Scene rig uses uniform scale.
        float sx = Mathf.Max(.0001f, root.TransformVector(level * Vector3.right).magnitude);
        float sy = Mathf.Max(.0001f, root.TransformVector(level * Vector3.up).magnitude);
        float sz = Mathf.Max(.0001f, root.TransformVector(level * Vector3.forward).magnitude);
        Vector3 scale = new Vector3(uniform / sx, uniform / sy, uniform / sz);
        Vector2 center = rect.rect.center;
        Vector3 position = anchor.eyeLocal + level * new Vector3(-center.x * scale.x, -center.y * scale.y, d / sz);
        // Never parent to the tracked camera. The stored anchor is unchanged until
        // XR restarts or the user deliberately hides and shows the dashboard again.
        if (rect.parent != root) rect.SetParent(root, false);
        if (p.canvas.worldCamera != camera) p.canvas.worldCamera = camera;
        if (rect.localRotation != level) rect.localRotation = level;
        if (rect.localScale != scale) rect.localScale = scale;
        if (rect.localPosition != position) rect.localPosition = position;
        p.vrPlaced = true;
        p.rig = rig;
    }

    private static void PlaceStationary(Placement p, XROrigin rig)
    {
        if (p.vrPlaced) RestorePlacement(p);
        // Preserve the earlier desktop/no-headset position without altering a
        // different scene layout or a screen-space desktop dashboard.
        if (rig == null || p.parent == null || rig.Camera == null ||
            (p.parent != rig.transform && p.parent.name != "Camera Offset") ||
            p.position.z < 1.25f || p.position.z > 1.75f) return;
        Vector3 desired = p.position + new Vector3(0f, Lift, -Closer);
        if (p.canvas.transform.parent == p.parent && p.canvas.transform.localPosition != desired)
            p.canvas.transform.localPosition = desired;
    }

    private static void RestorePlacement(Placement p)
    {
        if (p.canvas == null) return;
        Transform t = p.canvas.transform;
        if (t.parent != p.parent)
        {
            t.SetParent(p.parent, false);
            t.SetSiblingIndex(p.sibling);
        }
        t.localPosition = p.position;
        t.localRotation = p.rotation;
        t.localScale = p.scale;
        p.canvas.worldCamera = p.eventCamera;
        p.vrPlaced = false;
        p.rig = null;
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
        else
        {
            // Explicit user action: showing the HUD again recalibrates its fixed pose.
            anchors.Clear();
            trackingReadyAt = -1f;
            RestoreVisibility();
        }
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
        foreach (Placement p in placements) RestorePlacement(p);
        placements.Clear();
        anchors.Clear();
        if (instance == this) instance = null;
    }
}
