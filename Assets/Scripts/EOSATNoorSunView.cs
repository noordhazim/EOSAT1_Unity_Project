using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Additive Sun POV for Noor's existing six camera buttons.
// Listens for Sun View; it never rewrites or replaces Noor's camera button callbacks.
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
    public float cameraOffsetAboveSatellite = .16f;
    public float sunFov = 55f;
    [Range(.02f, .5f)] public float obscuredEarthOpacity = .12f;
    public bool useTransparentEarthWhenObstructing = true;

    public bool SunViewActive { get; private set; }
    private readonly List<Renderer> renderers = new List<Renderer>();
    private readonly List<Material[]> originals = new List<Material[]>();
    private readonly List<Material[]> ghostCopies = new List<Material[]>();
    private bool isGhost;
    private bool cameraFovSaved;
    private float priorFov;
    private int buttonsWired;
    private bool lookedForButtons;

    private void Start()
    {
        if (mainCamera == null) mainCamera = GetComponent<Camera>();
        if (mainCamera == null) mainCamera = Camera.main;
        if (replay == null) replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (satellite == null && replay != null) satellite = replay.satellite;
        if (earth == null && replay != null) earth = replay.earth;
        if (sun == null && replay != null) sun = replay.sunVisual;
        if (noorCanvas == null)
        {
            GameObject ui = GameObject.Find("SatelliteUI");
            if (ui != null) noorCanvas = ui.transform;
        }
        WireNoorButtons();
    }

    private static string Normalized(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        System.Text.StringBuilder result = new System.Text.StringBuilder();
        foreach (char c in s) if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    private void WireNoorButtons()
    {
        if (noorCanvas == null) return;
        foreach (Button button in noorCanvas.GetComponentsInChildren<Button>(true))
        {
            if (button == null) continue;
            string text = "";
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) text = label.text;
            string key = Normalized(button.name + " " + text);
            bool cameraButton = key.Contains("sunview") || key.Contains("earthview") ||
                key.Contains("payloadview") || key.Contains("solarpanel") ||
                key.Contains("freeview") || key.Contains("resetview") ||
                key.Contains("camerasun") || key.Contains("cameraearth") ||
                key.Contains("camerapayload");
            if (!cameraButton) continue;
            bool isSun = key.Contains("sunview") || key.Contains("camerasun");
            if (isSun) button.onClick.AddListener(ActivateSunView);
            else button.onClick.AddListener(DeactivateSunView);
            buttonsWired++;
        }
        lookedForButtons = true;
        Debug.Log("EOSAT Sun View: connected to " + buttonsWired +
            " existing Noor camera buttons (no original callbacks changed).");
    }

    public void ActivateSunView()
    {
        SunViewActive = true;
        if (mainCamera != null && !cameraFovSaved)
        {
            priorFov = mainCamera.fieldOfView;
            cameraFovSaved = true;
        }
    }
    public void DeactivateSunView()
    {
        SunViewActive = false;
        SetGhost(false);
        if (cameraFovSaved && mainCamera != null)
            mainCamera.fieldOfView = priorFov;
        cameraFovSaved = false;
    }

    private void LateUpdate()
    {
        if (!lookedForButtons || buttonsWired == 0)
        {
            if (Time.frameCount % 180 == 0) WireNoorButtons();
        }
        if (!SunViewActive || mainCamera == null || satellite == null) return;
        Vector3 dir = replay != null && replay.HasFrame ? replay.SunDirection : Vector3.zero;
        if (dir.sqrMagnitude < .1f && sun != null) dir = sun.position - satellite.position;
        if (dir.sqrMagnitude < .001f) return;
        dir.Normalize();
        Vector3 outward = earth != null ? satellite.position - earth.position : Vector3.up;
        if (outward.sqrMagnitude < .01f) outward = Vector3.up;
        outward.Normalize();
        Vector3 pos = satellite.position + outward * Mathf.Max(.02f, cameraOffsetAboveSatellite);
        mainCamera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(dir, outward));
        mainCamera.fieldOfView = sunFov;
        if (useTransparentEarthWhenObstructing && earth != null)
            SetGhost(IsEarthBetween(pos, dir));
        else SetGhost(false);
    }

    private bool IsEarthBetween(Vector3 position, Vector3 towardsSun)
    {
        float earthRadius = Mathf.Abs(earth.lossyScale.x) * .5f;
        // Unity's default sphere is diameter 1; the EOSAT Earth is scale ~10 (radius ~5).
        if (earthRadius < .01f) earthRadius = replay != null ? replay.visualEarthRadius : 5f;
        Vector3 toEarth = earth.position - position;
        float projection = Vector3.Dot(toEarth, towardsSun);
        if (projection <= 0f) return false;
        float sunDistance = sun != null ? Vector3.Distance(position, sun.position) : 1000f;
        if (projection >= sunDistance) return false;
        float closestSquared = toEarth.sqrMagnitude - projection * projection;
        return closestSquared < earthRadius * earthRadius;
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

    private void OnDisable() { DeactivateSunView(); }
    private void OnDestroy()
    {
        SetGhost(false);
        foreach (Material[] arr in ghostCopies)
            if (arr != null) foreach (Material m in arr) if (m != null) Destroy(m);
    }
}
