using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Additive, runtime-only foreground rendering for the named EOSAT dashboard(s).
// No camera, satellite, replay, scene asset, XR origin or input-action changes.
[DisallowMultipleComponent]
[DefaultExecutionOrder(32500)]
public sealed class EOSATForegroundHud : MonoBehaviour
{
    private const int ForegroundOrder = 20000;
    private const int ForegroundQueue = 4000;
    private const float RefreshInterval = .20f;
    private const string UiShaderName = "EOSAT/UI/Foreground";
    private readonly Dictionary<Material, Material> converted = new Dictionary<Material, Material>();
    private readonly HashSet<Material> owned = new HashSet<Material>();
    private readonly HashSet<string> warnings = new HashSet<string>();
    private readonly Dictionary<Graphic, Binding> bindings = new Dictionary<Graphic, Binding>();
    private readonly List<Graphic> deadGraphics = new List<Graphic>();
    private readonly List<Material> deadMaterials = new List<Material>();
    private readonly Dictionary<Canvas, int> savedOrders = new Dictionary<Canvas, int>();
    private readonly List<Canvas> deadCanvases = new List<Canvas>();
    private readonly Dictionary<Component, List<OcclusionSetting>> savedOcclusion = new Dictionary<Component, List<OcclusionSetting>>();
    private readonly List<Component> deadRaycasters = new List<Component>();
    private Shader uiShader;
    private float nextRefresh;
    private bool dirty = true;
    private sealed class Binding { public Material original, replacement; }
    private sealed class OcclusionSetting { public PropertyInfo property; public bool original; }
    [SerializeField] private int foregroundGraphics;
    [SerializeField] private int foregroundCanvases;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (UnityEngine.Object.FindAnyObjectByType<EOSATForegroundHud>() != null) return;
        GameObject host = new GameObject("EOSAT Foreground HUD (runtime)");
        DontDestroyOnLoad(host);
        host.AddComponent<EOSATForegroundHud>();
    }
    private void Awake()
    {
        uiShader = Resources.Load<Shader>("EOSATForegroundUI");
        if (uiShader == null) uiShader = Shader.Find(UiShaderName);
        SceneManager.sceneLoaded += SceneLoaded;
        SceneManager.sceneUnloaded += SceneUnloaded;
    }
    private void SceneLoaded(Scene scene, LoadSceneMode mode) { dirty = true; }
    private void SceneUnloaded(Scene scene) { dirty = true; }
    private void LateUpdate()
    {
        if (!dirty && Time.unscaledTime < nextRefresh) return;
        dirty = false;
        nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }
    private static bool IsDashboard(Canvas c)
    {
        return c != null && (c.name == "SatelliteUI_VR" || c.name == "SatelliteUI");
    }
    private static Canvas DashboardAncestor(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            Canvas c = t.GetComponent<Canvas>();
            if (IsDashboard(c)) return c;
        }
        return null;
    }
    private static bool NeedsForeground(Canvas c)
    {
        return IsDashboard(c) && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded &&
            c.renderMode != RenderMode.ScreenSpaceOverlay;
    }
    private void Refresh()
    {
        foregroundGraphics = 0;
        foregroundCanvases = 0;
        // Scan inactive tabs too, as the dashboard and its runtime panels are often cloned
        // or enabled after the first frame. Do not touch unrelated canvases or the desktop overlay.
        foreach (Canvas c in Resources.FindObjectsOfTypeAll<Canvas>())
        {
            if (!NeedsForeground(c)) continue;
            foregroundCanvases++;
            foreach (Canvas child in c.GetComponentsInChildren<Canvas>(true))
            {
                if (DashboardAncestor(child.transform) != c) continue;
                // Root sorting order controls normal nested canvases. Keep override canvases
                // in their own relative order and don't force overrideSorting on them.
                if (child == c || child.overrideSorting)
                {
                    if (!savedOrders.ContainsKey(child)) savedOrders[child] = child.sortingOrder;
                    int old = savedOrders[child];
                    int desired = Mathf.Clamp(ForegroundOrder + old, ForegroundOrder - 1000, 29900);
                    if (child.sortingOrder < desired) child.sortingOrder = desired;
                }
                ConfigureRaycasters(child);
            }
            foreach (Graphic g in c.GetComponentsInChildren<Graphic>(true))
            {
                if (g == null || DashboardAncestor(g.transform) != c) continue;
                // The existing side menu is 91% opaque, allowing geometry to show
                // through even with correct depth ordering. Keep its color/sprite/layout.
                if (g is Image && (g.name == "SideMenuPanel" || g.name == "TopStatusBar" || g.name == "PlaybackBar"))
                {
                    Color color = g.color;
                    if (color.a < 1f) { color.a = 1f; g.color = color; }
                }
                if (ApplyForeground(g)) foregroundGraphics++;
            }
        }
        // Restore any objects which leave the named HUD or switch to a screen overlay.
        deadGraphics.Clear();
        foreach (var item in bindings)
        {
            Graphic g = item.Key;
            if (g != null && NeedsForeground(DashboardAncestor(g.transform))) continue;
            if (g != null && ReadMaterial(g) == item.Value.replacement) WriteMaterial(g, item.Value.original);
            deadGraphics.Add(g);
        }
        foreach (Graphic g in deadGraphics) bindings.Remove(g);
        deadCanvases.Clear();
        foreach (var item in savedOrders)
        {
            Canvas c = item.Key;
            if (c != null && NeedsForeground(DashboardAncestor(c.transform))) continue;
            if (c != null) c.sortingOrder = item.Value;
            deadCanvases.Add(c);
        }
        foreach (Canvas c in deadCanvases) savedOrders.Remove(c);
        deadRaycasters.Clear();
        foreach (var item in savedOcclusion)
        {
            Component c = item.Key;
            if (c != null && NeedsForeground(DashboardAncestor(c.transform))) continue;
            if (c != null) RestoreOcclusion(c, item.Value);
            deadRaycasters.Add(c);
        }
        foreach (Component c in deadRaycasters) savedOcclusion.Remove(c);
        // Drop destroyed material sources from the cache; keep replacement materials alive
        // while any CanvasRenderer may still reference them.
        deadMaterials.Clear();
        foreach (var item in converted) if (item.Key == null || item.Value == null) deadMaterials.Add(item.Key);
        foreach (Material m in deadMaterials) converted.Remove(m);
    }
    private static Material ReadMaterial(Graphic g)
    {
        if (g is TMP_Text t) return t.fontSharedMaterial;
        if (g is TMP_SubMeshUI sub) return sub.sharedMaterial;
        return g.material;
    }
    private static void WriteMaterial(Graphic g, Material m)
    {
        if (g is TMP_Text t) t.fontSharedMaterial = m;
        else if (g is TMP_SubMeshUI sub) sub.sharedMaterial = m;
        else g.material = m;
        g.SetMaterialDirty();
    }
    private bool ApplyForeground(Graphic g)
    {
        Material source = ReadMaterial(g);
        if (source == null || source.shader == null) return false;
        if (owned.Contains(source)) return true;
        string name = source.shader.name;
        // Existing overlays (including runtime material copies) are already depth independent.
        if (name == UiShaderName || (name.StartsWith("TextMeshPro/", StringComparison.Ordinal) &&
            name.EndsWith(" Overlay", StringComparison.Ordinal))) return true;
        Shader destination = ChooseShader(g, source);
        if (destination == null || !destination.isSupported)
        {
            if (warnings.Add(name)) Debug.LogWarning("EOSAT foreground HUD: no supported overlay for " + name + ". Kept original material.", this);
            return false;
        }
        if (!converted.TryGetValue(source, out Material replacement) || replacement == null)
        {
            replacement = new Material(source);
            replacement.shader = destination;
            replacement.renderQueue = ForegroundQueue;
            replacement.name = source.name + " (EOSAT foreground runtime)";
            replacement.hideFlags = HideFlags.DontSave;
            converted[source] = replacement;
            owned.Add(replacement);
        }
        // Assign the base material, not materialForRendering: this lets uGUI/TMP rebuild
        // their own stencil/pop materials and keeps masks and scroll views functional.
        bindings[g] = new Binding { original = source, replacement = replacement };
        WriteMaterial(g, replacement);
        return true;
    }
    private Shader ChooseShader(Graphic g, Material source)
    {
        string name = source.shader.name;
        if (g is TMP_Text || g is TMP_SubMeshUI)
        {
            // Keep the original atlas, face, outline and material properties. Use the
            // matching native TMP overlay variant; never treat SDF glyphs as sprites.
            if (name.IndexOf("Distance Field", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Shader s = Shader.Find(name + " Overlay");
                if (s != null && s.isSupported) return s;
                return Shader.Find("TextMeshPro/Distance Field Overlay");
            }
            if (name.IndexOf("Sprite", StringComparison.OrdinalIgnoreCase) >= 0) return uiShader;
            return null;
        }
        // Only replace normal uGUI materials; arbitrary custom effects are not flattened.
        if (name == "UI/Default" || name == "UI/Default Font" || name == "UI/Default (Font)" ||
            name == "UI/DefaultFont" || name == "Sprites/Default") return uiShader;
        return null;
    }
    private void ConfigureRaycasters(Canvas canvas)
    {
        // Existing controller bindings are untouched. Let only the HUD's tracked raycaster
        // ignore 3D/2D scene occlusion, matching the new visual foreground priority.
        foreach (Component c in canvas.GetComponents<Component>())
        {
            if (c == null || (c.GetType().Name != "TrackedDeviceGraphicRaycaster" &&
                c.GetType().Name != "TrackedDeviceRaycaster")) continue;
            if (!savedOcclusion.TryGetValue(c, out List<OcclusionSetting> settings))
            {
                settings = new List<OcclusionSetting>();
                foreach (string name in new[] { "checkFor3DOcclusion", "checkFor2DOcclusion" })
                {
                    PropertyInfo p = c.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                    if (p == null || p.PropertyType != typeof(bool) || !p.CanRead || !p.CanWrite) continue;
                    try { settings.Add(new OcclusionSetting { property = p, original = (bool)p.GetValue(c, null) }); }
                    catch (Exception) { }
                }
                savedOcclusion[c] = settings;
            }
            foreach (OcclusionSetting s in settings)
            {
                try { if ((bool)s.property.GetValue(c, null)) s.property.SetValue(c, false, null); }
                catch (Exception) { }
            }
        }
    }
    private static void RestoreOcclusion(Component c, List<OcclusionSetting> settings)
    {
        foreach (OcclusionSetting s in settings)
            try { s.property.SetValue(c, s.original, null); } catch (Exception) { }
    }
    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        SceneManager.sceneUnloaded -= SceneUnloaded;
        foreach (var item in bindings)
            if (item.Key != null && ReadMaterial(item.Key) == item.Value.replacement) WriteMaterial(item.Key, item.Value.original);
        foreach (var item in savedOrders) if (item.Key != null) item.Key.sortingOrder = item.Value;
        foreach (var item in savedOcclusion) if (item.Key != null) RestoreOcclusion(item.Key, item.Value);
        foreach (Material m in owned) if (m != null) Destroy(m);
    }
}
