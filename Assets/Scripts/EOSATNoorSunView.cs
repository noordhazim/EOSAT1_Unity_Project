using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using TMPro;

// EOSAT-1 Sun view: one mission viewpoint, both dashboards, native tracked head pose.
// Does not alter the replay, warning system, vector panel, input module or scene assets.
[DefaultExecutionOrder(31000)]
[DisallowMultipleComponent]
public sealed class EOSATNoorSunView : MonoBehaviour
{
    public EOSATUnifiedReplay replay;
    public Camera mainCamera;
    public Transform earth;
    public Transform satellite;
    public Transform sun;
    public Transform noorCanvas;
    // Existing serialized fields preserved; the old offset now sets minimum overhead clearance.
    public float cameraOffsetAboveSatellite = .16f;
    public float sunFov = 55f;
    [Range(.02f, .5f)] public float obscuredEarthOpacity = .12f;
    public bool useTransparentEarthWhenObstructing = true;
    [Header("Sun view framing (display units)")]
    [Min(.5f)] public float minimumBehindDistance = 1.5f;
    [Min(.05f)] public float minimumSurfaceMargin = .25f;
    [Range(1.05f, 2f)] public float spacecraftSideClearance = 1.3f;
    public bool SunViewActive { get; private set; }
    private static EOSATNoorSunView active;
    private FourViewCameraController controller;
    private EOSATOrbitPresentation presentation;
    private Transform rig;
    private Camera trackedCamera;
    private Camera desktopCamera;
    private RectTransform vrHud;
    private readonly Vector3[] hudCorners = new Vector3[4];
    private readonly Vector3[] localHudCorners = new Vector3[4];
    private bool hasHudCorners;
    private Vector3 actualEyeOffset;
    // One base range for both cameras, latched on entry to Sun View.
    // Never let a changing candidate score or rotating renderer resize the shot.
    [SerializeField] private float lockedSunViewDistance;
    private float currentSunRange;
    private Vector3 previousDesktopOffset;
    private Vector3 previousVrOffset;
    private const float MaxOrbitDegreesPerSecond = 35f;
    private static readonly float[] ViewAngles = { 15f, 10f, 20f, 27f, 35f, 45f, 60f, 75f, 90f, 110f, 140f, 170f };
    private static readonly float[] SideAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
    private Vector3 neutralEyeOffset;
    private bool neutralEyeKnown;
    private bool requestedSun;
    private float nextBind;
    private Renderer[] spacecraftRenderers;
    private readonly Dictionary<Button, UnityAction> bindings = new Dictionary<Button, UnityAction>();
    private readonly List<Renderer> renderers = new List<Renderer>();
    private readonly List<Material[]> originals = new List<Material[]>();
    private readonly List<Material[]> ghostCopies = new List<Material[]>();
    private bool isGhost;
    private bool cameraFovSaved;
    private float priorFov;
    private Vector3 priorPosition;
    private Quaternion priorRotation;
    private Camera savedDesktop;

    // The original camera controller defers only its Sun preset to this component.
    public static bool Handles(FourViewCameraController source)
    {
        return active != null && active.isActiveAndEnabled && active.controller == source &&
               source.xrOrigin != null && active.satellite != null &&
               ((active.replay != null && active.replay.HasFrame) || active.sun != null) &&
               ((source.xrOrigin == active.rig && active.trackedCamera != null) ||
               (active.desktopCamera != null && source.xrOrigin == active.desktopCamera.transform));
    }

    private void OnEnable() { active = this; nextBind = 0f; }
    private void Start() { Resolve(); BindButtons(); }

    private void Resolve()
    {
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (controller == null) controller = FindFirstObjectByType<FourViewCameraController>();
        if (replay != null)
        {
            if (satellite == null) satellite = replay.satellite;
            if (earth == null) earth = replay.earth;
            if (sun == null) sun = replay.sunVisual;
            if (presentation == null) presentation = replay.GetComponent<EOSATOrbitPresentation>();
        }
        if (satellite != null && spacecraftRenderers == null)
            spacecraftRenderers = satellite.GetComponentsInChildren<Renderer>(true);
        GameObject xr = GameObject.Find("XR Origin (VR)");
        Transform newRig = xr != null ? xr.transform : (controller != null ? controller.xrOrigin : null);
        Camera newTracked = null;
        if (newRig != null && newRig.GetComponent<Camera>() == null)
        {
            foreach (Camera c in newRig.GetComponentsInChildren<Camera>(true))
            {
                if (c == null || !c.isActiveAndEnabled) continue;
                if (newTracked == null || c.CompareTag("MainCamera")) newTracked = c;
                if (c.CompareTag("MainCamera")) break;
            }
        }
        if (newRig != rig || newTracked != trackedCamera)
        {
            neutralEyeKnown = false;
            previousVrOffset = Vector3.zero;
        }
        rig = newRig;
        trackedCamera = newTracked;
        vrHud = null;
        if (rig != null && trackedCamera != null)
            foreach (Canvas c in rig.GetComponentsInChildren<Canvas>(true))
                if (c.name == "SatelliteUI_VR" && c.renderMode == RenderMode.WorldSpace)
                { vrHud = c.transform as RectTransform; break; }
        if (mainCamera == null) mainCamera = GetComponent<Camera>();
        if (mainCamera == null) mainCamera = Camera.main;
        Camera candidate = mainCamera;
        if (candidate == null || (trackedCamera != null && candidate.transform.IsChildOf(rig)))
        {
            candidate = null;
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                if (c == null || !c.isActiveAndEnabled || (trackedCamera != null && c.transform.IsChildOf(rig))) continue;
                if (c.name == "Main Camera" || c.CompareTag("MainCamera")) { candidate = c; break; }
            }
        }
        if (candidate != desktopCamera)
        {
            if (cameraFovSaved) RestoreDesktop();
            previousDesktopOffset = Vector3.zero;
        }
        desktopCamera = candidate;
    }

    private static string Normalized(string s)
    {
        var result = new System.Text.StringBuilder();
        if (s != null) foreach (char c in s) if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }
    private static int Classify(Button b)
    {
        TMP_Text t = b.GetComponentInChildren<TMP_Text>(true);
        string label = Normalized(t != null ? t.text : "");
        string key = Normalized(b.name) + label;
        if (key.Contains("sunview") || key.Contains("camerasun")) return 1;
        if (key.Contains("earthview") || key.Contains("cameraearth")) return 0;
        if (key.Contains("payloadview") || key.Contains("camerapayload")) return 2;
        if (label == "solarpanels" || key.Contains("solarpanelview") || key.Contains("camerasolar")) return 3;
        if (key.Contains("freeview") || key.Contains("camerafree")) return 4;
        if (key.Contains("resetview") || key.Contains("camerareset")) return 5;
        if (label == "reset")
        {
            for (Transform p = b.transform.parent; p != null; p = p.parent)
                if (Normalized(p.name).Contains("camera")) return 5;
            // Some prefabs have a generic parent but a persistent ResetView callback.
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == "ResetView") return 5;
        }
        return -1;
    }
    private void BindButtons()
    {
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c == null || (c.name != "SatelliteUI" && c.name != "SatelliteUI_VR" && c.transform != noorCanvas)) continue;
            foreach (Button b in c.GetComponentsInChildren<Button>(true))
            {
                if (b == null || bindings.ContainsKey(b)) continue;
                int view = Classify(b);
                if (view < 0) continue;
                UnityAction action = () => ChooseView(view);
                b.onClick.AddListener(action);
                bindings.Add(b, action);
            }
        }
    }
    private void ChooseView(int view)
    {
        requestedSun = view == 1;
        if (controller != null)
        {
            // Existing callbacks remain; repair a missing VR-clone callback only if needed.
            if (view == 5) controller.ResetView();
            else if ((int)controller.CurrentView != view)
            {
                switch (view)
                {
                    case 0: controller.ShowEarthView(); break;
                    case 1: controller.ShowSunView(); break;
                    case 2: controller.ShowPayloadView(); break;
                    case 3: controller.ShowSolarPanelsView(); break;
                    case 4: controller.ShowFreeView(); break;
                }
            }
        }
        if (view != 1) StopSun();
    }
    public void ActivateSunView() { ChooseView(1); }
    public void DeactivateSunView()
    {
        requestedSun = false;
        if (controller != null && controller.CurrentView == FourViewCameraController.View.Sun)
            controller.ShowEarthView();
        StopSun();
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= nextBind)
        {
            nextBind = Time.unscaledTime + .75f;
            Resolve(); BindButtons();
        }
        bool shouldShow = controller != null ? controller.CurrentView == FourViewCameraController.View.Sun : requestedSun;
        if (!shouldShow) { if (SunViewActive || cameraFovSaved || isGhost) StopSun(); return; }
        if (satellite == null) return;
        Vector3 dir = replay != null && replay.HasFrame ? replay.SunDirection : Vector3.zero;
        if (!Finite(dir) || dir.sqrMagnitude < .001f) dir = sun != null ? sun.position - satellite.position : Vector3.zero;
        if (!Finite(dir) || dir.sqrMagnitude < .001f) return;
        dir.Normalize();
        float reach = SpacecraftRadius();
        if (!SunViewActive || lockedSunViewDistance <= 0f)
        {
            neutralEyeKnown = false;
            previousDesktopOffset = Vector3.zero;
            previousVrOffset = Vector3.zero;
            // Same nominal framing as the working nearby-spacecraft update.
            // The range is sampled once, not recalculated as attitude changes.
            lockedSunViewDistance = Mathf.Max(1.25f, minimumBehindDistance, reach * 5.8f);
            currentSunRange = lockedSunViewDistance * (controller != null ? controller.SunZoomScale : 1.25f);
        }
        SunViewActive = true;
        // Range only changes in response to the operator, never to rotating bounds
        // or the choice of angular candidate. Smooth the requested zoom.
        float targetRange = lockedSunViewDistance * (controller != null ? controller.SunZoomScale : 1.25f);
        currentSunRange = Mathf.Lerp(currentSunRange, targetRange,
            1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
        if (Mathf.Abs(currentSunRange - targetRange) < .001f) currentSunRange = targetRange;
        float distance = currentSunRange;
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, dir);
        if (up.sqrMagnitude < .001f) up = Vector3.ProjectOnPlane(Vector3.forward, dir);
        up.Normalize();
        
        float shell = EarthRadius();
        bool blocked = false;
        if (trackedCamera != null && rig != null && trackedCamera.isActiveAndEnabled)
        {
            if (!neutralEyeKnown)
            {
                neutralEyeOffset = rig.InverseTransformPoint(trackedCamera.transform.position);
                neutralEyeKnown = true;
            }
            CaptureHudCorners();
            actualEyeOffset = rig.InverseTransformPoint(trackedCamera.transform.position);
            Quaternion rotation;
            Vector3 pos = FramedEye(dir, up, distance, reach, shell, trackedCamera.nearClipPlane, true, ref previousVrOffset, out rotation);
            Vector3 offset = Vector3.Scale(neutralEyeOffset, rig.lossyScale);
            rig.SetPositionAndRotation(pos - rotation * offset, rotation);
            // Never write the tracked camera's transform, FOV, or controller poses.
            blocked |= EarthBetween(trackedCamera.transform.position, dir, shell) ||
                       BodyBetween(trackedCamera.transform.position, satellite.position, shell);
        }
        if (desktopCamera != null && desktopCamera.isActiveAndEnabled)
        {
            if (!cameraFovSaved)
            {
                savedDesktop = desktopCamera;
                priorFov = desktopCamera.fieldOfView;
                priorPosition = desktopCamera.transform.position;
                priorRotation = desktopCamera.transform.rotation;
                cameraFovSaved = true;
            }
            Quaternion rotation;
            Vector3 pos = FramedEye(dir, up, distance, reach, shell, desktopCamera.nearClipPlane, false, ref previousDesktopOffset, out rotation);
            desktopCamera.transform.SetPositionAndRotation(pos, rotation);
            desktopCamera.fieldOfView = sunFov;
            blocked |= EarthBetween(pos, dir, shell) || BodyBetween(pos, satellite.position, shell);
        }
        SetGhost(useTransparentEarthWhenObstructing && blocked);
    }
    private static bool Finite(Vector3 v)
    {
        return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
               !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
    }
    private float SpacecraftRadius()
    {
        float radius = .12f;
        if (spacecraftRenderers == null) return radius;
        foreach (Renderer r in spacecraftRenderers)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            // Transform all local bounds corners instead of adding the world AABB
            // diagonal to the center offset. This remains stable during attitude changes.
            Bounds b = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                float size = (r.transform.TransformPoint(corner) - satellite.position).magnitude;
                if (!float.IsNaN(size) && !float.IsInfinity(size)) radius = Mathf.Max(radius, size);
            }
        }
        return radius;
    }
    private float EarthRadius()
    {
        float result = replay != null ? replay.visualEarthRadius : 5f;
        if (presentation != null) result = Mathf.Max(result, presentation.SurfaceRadius);
        if (earth != null)
        {
            Renderer r = earth.GetComponent<Renderer>();
            if (r != null) result = Mathf.Max(result, r.bounds.extents.x, r.bounds.extents.y, r.bounds.extents.z);
        }
        return result;
    }
    private void CaptureHudCorners()
    {
        hasHudCorners = vrHud != null && vrHud.gameObject.activeInHierarchy;
        if (!hasHudCorners) return;
        vrHud.GetWorldCorners(hudCorners);
        for (int i = 0; i < 4; i++) localHudCorners[i] = rig.InverseTransformPoint(hudCorners[i]);
    }

    // Match the orbit clearance component's tangent-plane constraint before it runs.
    // Predict the actual tracked eye and HUD at the proposed rig pose. This avoids
    // a later rig correction moving the spacecraft off-screen in the normal pose.
    private bool HasClearance(Vector3 eye, Quaternion rotation, float shell, float near, bool vr)
    {
        if (earth == null) return true;
        Vector3 center = earth.position;
        float safe = shell + Mathf.Max(minimumSurfaceMargin, .25f) + Mathf.Max(.05f, near);
        if ((eye - center).sqrMagnitude < safe * safe) return false;
        if (!vr || rig == null) return true;
        Vector3 scale = rig.lossyScale;
        Vector3 root = eye - rotation * Vector3.Scale(neutralEyeOffset, scale);
        Vector3 actualEye = root + rotation * Vector3.Scale(actualEyeOffset, scale);
        Vector3 radial = actualEye - center;
        float plane = shell + .23f;
        if (radial.magnitude < plane + Mathf.Max(.05f, near)) return false;
        Vector3 outward = radial.normalized;
        if (hasHudCorners)
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = root + rotation * Vector3.Scale(localHudCorners[i], scale);
                if (Vector3.Dot(corner - center, outward) < plane) return false;
            }
        return true;
    }

    // Keep the entire spacecraft in a central 22-degree half-frame. If a single
    // direct-Sun shot is geometrically impossible, prefer the spacecraft over
    // moving through or to the far side of the Earth.
    private Quaternion FrameBoth(Vector3 eye, Vector3 dir, Vector3 up, float reach,
                                 out float apparent, out float separation, out float sunAngle)
    {
        Vector3 towardCraft = satellite.position - eye;
        float range = towardCraft.magnitude;
        Vector3 craftDir = towardCraft / Mathf.Max(.001f, range);
        Quaternion direct = SunRotation(eye, dir, up);
        Vector3 towardSun = direct * Vector3.forward;
        apparent = Mathf.Asin(Mathf.Clamp01(reach / Mathf.Max(.001f, range))) * Mathf.Rad2Deg;
        separation = Vector3.Angle(towardSun, craftDir);
        // Aim at the Sun if both fit. Otherwise bring the spacecraft toward the
        // center, with a small offset that leaves the Sun unobstructed when possible.
        float craftOffset = Mathf.Clamp(22f - apparent, 0f, 13f);
        float turn = Mathf.Max(0f, separation - craftOffset);
        Vector3 aim = turn > .001f ? Vector3.RotateTowards(towardSun, craftDir, turn * Mathf.Deg2Rad, 0f) : towardSun;
        Vector3 correctedUp = Vector3.ProjectOnPlane(up, aim);
        if (correctedUp.sqrMagnitude < .001f) correctedUp = Vector3.ProjectOnPlane(Vector3.right, aim);
        if (correctedUp.sqrMagnitude < .001f) correctedUp = Vector3.ProjectOnPlane(Vector3.forward, aim);
        sunAngle = Vector3.Angle(aim, towardSun);
        return Quaternion.LookRotation(aim, correctedUp.normalized);
    }

    private bool SameSideAndVisible(Vector3 eye, float shell)
    {
        if (earth == null) return true;
        Vector3 fromEarth = eye - earth.position;
        Vector3 craftRadial = satellite.position - earth.position;
        return Vector3.Dot(fromEarth, craftRadial) > 0f &&
               !BodyBetween(eye, satellite.position, shell + .05f);
    }

    // Evaluate a unit direction on the current user-selected radius around the satellite.
    // No candidate may change range. The actual tracked eye remains free to move.
    private bool EvaluateEye(Vector3 offset, Vector3 dir, Vector3 up, float distance,
                             float reach, float shell, float near, bool vr,
                             out Quaternion look, out float score)
    {
        Vector3 eye = satellite.position + offset.normalized * distance;
        look = Quaternion.identity;
        score = float.PositiveInfinity;
        if (distance <= reach + near || !SameSideAndVisible(eye, shell)) return false;
        float apparent, separation, sunAngle;
        look = FrameBoth(eye, dir, up, reach, out apparent, out separation, out sunAngle);
        if (!HasClearance(eye, look, shell, near, vr)) return false;
        if (vr && rig != null)
        {
            Vector3 actual = eye + look * Vector3.Scale(actualEyeOffset - neutralEyeOffset, rig.lossyScale);
            if (!SameSideAndVisible(actual, shell) ||
                (actual - satellite.position).magnitude <= reach + near) return false;
        }
        float edge = Vector3.Angle(look * Vector3.forward, satellite.position - eye) + apparent;
        float overlap = Mathf.Max(0f, apparent + 3f - separation);
        float angle = Vector3.Angle(-dir, offset);
        score = Mathf.Abs(separation - 15f) * .35f +
            Mathf.Max(0f, edge - 22f) * 35f + Mathf.Max(0f, sunAngle - 19f) * 25f +
            overlap * 12f + sunAngle * .65f + Mathf.Max(0f, angle - 50f) * .4f +
            (1f - Vector3.Dot(offset.normalized, up)) * .7f;
        return true;
    }

    private Vector3 FramedEye(Vector3 dir, Vector3 up, float distance, float reach, float shell,
                              float near, bool vr, ref Vector3 previousOffset, out Quaternion rotation)
    {
        Vector3 center = satellite.position;
        Vector3 radial = earth != null ? (center - earth.position).normalized : up;
        if (radial.sqrMagnitude < .001f) radial = up;
        Vector3 tangent = Vector3.ProjectOnPlane(radial, dir);
        if (tangent.sqrMagnitude < .001f) tangent = up;
        tangent.Normalize();
        bool hasPrevious = previousOffset.sqrMagnitude > .5f;
        Vector3 previous = hasPrevious ? previousOffset.normalized : Vector3.zero;
        Vector3 best = radial;
        float bestScore = float.PositiveInfinity;
        Quaternion bestRotation = Quaternion.identity;
        Quaternion look;
        float score;
        bool found = false;

        // Keep a valid existing angle unless another is genuinely better.
        if (hasPrevious && EvaluateEye(previous, dir, up, distance, reach, shell, near, vr, out look, out score))
        {
            best = previous;
            bestScore = score - .8f; // modest hysteresis against switching between near-equal poses
            bestRotation = look;
            found = true;
        }
        // Only angular candidates: the radius stays exactly the same for all of them.
        foreach (float angle in ViewAngles)
        {
            float radians = angle * Mathf.Deg2Rad;
            foreach (float azimuth in SideAngles)
            {
                Vector3 side = Quaternion.AngleAxis(azimuth, dir) * tangent;
                Vector3 offset = (-Mathf.Cos(radians) * dir + Mathf.Sin(radians) * side).normalized;
                if (!EvaluateEye(offset, dir, up, distance, reach, shell, near, vr, out look, out score)) continue;
                if (hasPrevious) score += Vector3.Angle(previous, offset) * .04f;
                if (score >= bestScore) continue;
                best = offset; bestScore = score; bestRotation = look; found = true;
            }
        }
        // The exact Earth-outward direction is also a candidate, not just a coarse grid point.
        if (EvaluateEye(radial, dir, up, distance, reach, shell, near, vr, out look, out score))
        {
            if (hasPrevious) score += Vector3.Angle(previous, radial) * .04f;
            if (score < bestScore) { best = radial; bestScore = score; bestRotation = look; found = true; }
        }
        if (found && hasPrevious)
        {
            // Interpolate the angle, not the position. A linear position blend would
            // travel through the sphere and create a new apparent zoom effect.
            float step = MaxOrbitDegreesPerSecond * Mathf.Deg2Rad * Mathf.Min(Time.unscaledDeltaTime, .1f);
            Vector3 smooth = Vector3.RotateTowards(previous, best, step, 0f).normalized;
            if (EvaluateEye(smooth, dir, up, distance, reach, shell, near, vr, out look, out score))
            {
                best = smooth; bestRotation = look;
            }
            else if (EvaluateEye(previous, dir, up, distance, reach, shell, near, vr, out look, out score))
            {
                best = previous; bestRotation = look;
            }
            // If neither the intermediate nor previous pose is safe, use the best
            // safe candidate immediately. Earth clearance takes priority over smoothing.
        }
        if (!found)
        {
            // No feasible Sun-facing pose at this radius (e.g. extreme tracked head
            // motion): stay on the near side at the SAME radius and frame the craft.
            // The existing orbit presentation's late HUD guard may apply its minimal
            // safety translation if this pose still cannot clear the Earth.
            best = radial;
            float apparent, separation, sunAngle;
            bestRotation = FrameBoth(center + best * distance, dir, up, reach,
                out apparent, out separation, out sunAngle);
        }
        previousOffset = best.normalized;
        rotation = bestRotation;
        return center + previousOffset * distance;
    }

    private bool BodyBetween(Vector3 eye, Vector3 target, float shell)
    {
        if (earth == null) return false;
        Vector3 delta = target - eye;
        float range = delta.magnitude;
        if (range < .001f) return false;
        Vector3 ray = delta / range;
        Vector3 toEarth = earth.position - eye;
        float along = Vector3.Dot(toEarth, ray);
        return along > 0f && along < range && toEarth.sqrMagnitude - along * along < shell * shell;
    }
    private Quaternion SunRotation(Vector3 pos, Vector3 dir, Vector3 up)
    {
        Vector3 aim = sun != null ? sun.position - pos : dir;
        if (!Finite(aim) || aim.sqrMagnitude < .001f || Vector3.Dot(aim, dir) <= 0f) aim = dir;
        aim.Normalize();
        Vector3 correctedUp = Vector3.ProjectOnPlane(up, aim);
        if (correctedUp.sqrMagnitude < .001f) correctedUp = Vector3.ProjectOnPlane(Vector3.right, aim);
        if (correctedUp.sqrMagnitude < .001f) correctedUp = Vector3.ProjectOnPlane(Vector3.forward, aim);
        return Quaternion.LookRotation(aim, correctedUp.normalized);
    }
    private bool EarthBetween(Vector3 pos, Vector3 dir, float shell)
    {
        if (earth == null) return false;
        Vector3 toward = sun != null ? sun.position - pos : dir * 1000f;
        float range = toward.magnitude;
        if (range < .001f) return false;
        Vector3 ray = toward / range;
        Vector3 toEarth = earth.position - pos;
        float projection = Vector3.Dot(toEarth, ray);
        return projection > 0f && projection < range &&
               toEarth.sqrMagnitude - projection * projection < shell * shell;
    }
    private void RestoreDesktop()
    {
        if (cameraFovSaved && savedDesktop != null)
        {
            savedDesktop.fieldOfView = priorFov;
            savedDesktop.transform.SetPositionAndRotation(priorPosition, priorRotation);
        }
        savedDesktop = null; cameraFovSaved = false;
    }
    private void StopSun()
    {
        SunViewActive = false;
        neutralEyeKnown = false;
        lockedSunViewDistance = 0f;
        currentSunRange = 0f;
        previousDesktopOffset = Vector3.zero;
        previousVrOffset = Vector3.zero;
        SetGhost(false);
        RestoreDesktop();
    }

    private void CacheRenderers()
    {
        if (renderers.Count > 0) return;
        AddRenderers(earth);
        AddNamed("Earth_Clouds");
        AddNamed("Earth_Atmosphere");
        AddNamed("NASA_Earth_Glow");
    }
    private void AddNamed(string name)
    {
        GameObject obj = GameObject.Find(name);
        if (obj != null) AddRenderers(obj.transform);
    }
    private void AddRenderers(Transform parent)
    {
        if (parent == null) return;
        foreach (Renderer r in parent.GetComponentsInChildren<Renderer>(true))
        {
            if (renderers.Contains(r)) continue;
            renderers.Add(r);
            originals.Add(r.sharedMaterials);
            ghostCopies.Add(null);
        }
    }

    private static Material MakeGhost(Material original, float opacity)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Transparent");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) return null;
        Material m = new Material(shader);
        m.name = "EOSAT Temporary Ghost Earth (Runtime)";
        Color tint = new Color(.46f, .73f, .94f, opacity);
        m.SetColor("_BaseColor", tint);
        if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
        if (original != null)
        {
            try
            {
                Texture tex = original.mainTexture;
                if (tex != null)
                {
                    if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                    else m.mainTexture = tex;
                }
            }
            catch (Exception) { /* Shader Graph materials may have no mainTexture property. */ }
        }
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return m;
    }

    private void SetGhost(bool enable)
    {
        if (enable == isGhost) return;
        CacheRenderers();
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            if (enable)
            {
                if (ghostCopies[i] == null)
                {
                    Material[] source = originals[i];
                    Material[] ghosts = new Material[source.Length];
                    for (int j = 0; j < source.Length; j++)
                        ghosts[j] = MakeGhost(source[j], obscuredEarthOpacity);
                    ghostCopies[i] = ghosts;
                }
                r.sharedMaterials = ghostCopies[i];
            }
            else r.sharedMaterials = originals[i];
        }
        isGhost = enable;
    }

    private void OnDisable()
    {
        StopSun();
        foreach (var pair in bindings) if (pair.Key != null) pair.Key.onClick.RemoveListener(pair.Value);
        bindings.Clear();
        if (active == this) active = null;
    }
    private void OnDestroy()
    {
        SetGhost(false);
        foreach (Material[] arr in ghostCopies)
            if (arr != null) foreach (Material m in arr) if (m != null) Destroy(m);
    }
}
