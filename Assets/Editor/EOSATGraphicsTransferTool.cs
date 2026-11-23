// EOSAT-1 graphics-only transfer between Git branches.
// Editor-only tool. Does not edit UI, cameras, telemetry receivers, or orbit scripts.
// Created for Unity 6.x / uGUI / URP workflow.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public class EOSATGraphicsSnapshot : ScriptableObject
{
    public Material skybox;
    public AmbientMode ambientMode;
    public Color ambientLight;
    public Color ambientSkyColor;
    public Color ambientEquatorColor;
    public Color ambientGroundColor;
    public float ambientIntensity;
    public bool fog;
    public Color fogColor;
    public FogMode fogMode;
    public float fogDensity;
    public float fogStartDistance;
    public float fogEndDistance;
    public float reflectionIntensity;
}

public static class EOSATGraphicsTransferTool
{
    private const string Folder = "Assets/EOSATGraphicsTransfer";
    private const string PrefabPath = Folder + "/EnvironmentVisuals.prefab";
    private const string ProfilePath = Folder + "/EnvironmentLighting.asset";

    // These are graphical scene objects from the existing EOSAT-1 main scene.
    // No UI, cameras, satellite, orbital paths, or telemetry controllers.
    private static readonly string[] Names = {
        "Earth", "Earth_Clouds", "Earth_Atmosphere", "NASA_Earth_Glow",
        "Sun", "Moon", "Nebula_00", "Starfield", "Directional Light", "Global Volume"
    };

    [MenuItem("Tools/EOSAT-1/Graphics Transfer/1 - Export environment from main")]
    private static void ExportEnvironment()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Stop Play Mode", "Stop Play Mode before exporting graphics.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            EditorUtility.DisplayDialog("No scene", "Open EOSAT1_MainScene 4 before exporting.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Export MAIN graphics", 
            "Run this while MAIN is checked out and the improved EOSAT-1 scene is open.\n\n" +
            "This creates a graphics-only package: Earth, atmosphere, clouds, glow, Sun, Moon, nebula, skybox, lighting.\n" +
            "It will not export camera, UI, orbit, or telemetry scripts.\n\nContinue?", "Export", "Cancel")) return;

        EnsureFolder();
        GameObject holder = new GameObject("__EOSAT_Graphics_Snapshot");
        int count = 0;
        try
        {
            foreach (string name in Names)
            {
                GameObject original = FindSceneObject(scene, name);
                if (original == null) continue;
                // Copy only the original graphical hierarchy, never mutate the original object.
                GameObject clone = UnityEngine.Object.Instantiate(original);
                clone.name = name;
                clone.transform.SetParent(holder.transform, true);
                StripCustomBehaviours(clone);
                count++;
            }
            if (count == 0)
            {
                EditorUtility.DisplayDialog("Nothing found", "No expected environment objects found in the open scene.", "OK");
                return;
            }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null)
                AssetDatabase.DeleteAsset(PrefabPath);
            GameObject result = PrefabUtility.SaveAsPrefabAsset(holder, PrefabPath);
            if (result == null) throw new Exception("Could not save temporary graphics Prefab.");

            EOSATGraphicsSnapshot settings = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<EOSATGraphicsSnapshot>();
                AssetDatabase.CreateAsset(settings, ProfilePath);
            }
            settings.skybox = RenderSettings.skybox;
            settings.ambientMode = RenderSettings.ambientMode;
            settings.ambientLight = RenderSettings.ambientLight;
            settings.ambientSkyColor = RenderSettings.ambientSkyColor;
            settings.ambientEquatorColor = RenderSettings.ambientEquatorColor;
            settings.ambientGroundColor = RenderSettings.ambientGroundColor;
            settings.ambientIntensity = RenderSettings.ambientIntensity;
            settings.fog = RenderSettings.fog;
            settings.fogColor = RenderSettings.fogColor;
            settings.fogMode = RenderSettings.fogMode;
            settings.fogDensity = RenderSettings.fogDensity;
            settings.fogStartDistance = RenderSettings.fogStartDistance;
            settings.fogEndDistance = RenderSettings.fogEndDistance;
            settings.reflectionIntensity = RenderSettings.reflectionIntensity;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string output = EditorUtility.SaveFilePanel("Save graphics-only Unity package", downloads,
                "EOSAT1_Graphics_From_Main", "unitypackage");
            if (string.IsNullOrEmpty(output)) return;
            AssetDatabase.ExportPackage(new [] { PrefabPath, ProfilePath }, output,
                ExportPackageOptions.IncludeDependencies);
            Debug.Log("EOSAT Graphics Transfer: exported " + count + " environment objects to " + output);
            EditorUtility.DisplayDialog("Graphics exported", 
                "Exported " + count + " visual objects and their asset dependencies.\n\n" +
                "File: " + output + "\n\nNow switch back to the FINAL INTEGRATION branch, import this package, and use menu step 2.", "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Export problem", ex.Message, "OK");
        }
        finally
        {
            if (holder != null) UnityEngine.Object.DestroyImmediate(holder);
        }
    }

    [MenuItem("Tools/EOSAT-1/Graphics Transfer/2 - Apply visuals to Noor scene")]
    private static void ApplyEnvironment()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Stop Play Mode", "Stop Play Mode before applying graphics.", "OK");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        GameObject sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        // Do NOT block the graphics import on a broken ScriptableObject reference.
        // The source package's environment Prefab is independent of the lighting asset.
        EOSATGraphicsSnapshot settings = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
        if (sourceAsset == null)
        {
            EditorUtility.DisplayDialog("Graphics Prefab missing",
                "Cannot load " + PrefabPath + ". The main environment Prefab must exist.\n" +
                "No scene objects were changed.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Apply graphics ONLY", 
            "This updates renderer materials and lighting on existing Earth/Sun objects, adds missing " +
            "Moon, nebula, cloud/glow and other graphical objects, and restores the exported skybox.\n\n" +
            "It preserves Noor's scene objects, cameras, UI, telemetry and orbit scripts.\n\n" +
            "Make sure the current integration branch is committed/backed up. Continue?", "Apply graphics", "Cancel")) return;

        GameObject temporaryInstance = null;
        int updated = 0, added = 0;
        try
        {
            temporaryInstance = PrefabUtility.InstantiatePrefab(sourceAsset, scene) as GameObject;
            if (temporaryInstance == null) throw new Exception("Cannot instantiate source graphics Prefab.");
            foreach (Transform sourceTransform in temporaryInstance.transform)
            {
                GameObject src = sourceTransform.gameObject;
                GameObject dst = FindSceneObject(scene, src.name, temporaryInstance);
                if (dst == null)
                {
                    GameObject copy = UnityEngine.Object.Instantiate(src);
                    copy.name = src.name;
                    copy.transform.SetParent(null, true);
                    Undo.RegisterCreatedObjectUndo(copy, "Import EOSAT graphic " + src.name);
                    added++;
                }
                else
                {
                    // Preserve the destination GameObject, Transform, all scripts, and references.
                    ApplyVisualComponents(src, dst);
                    updated++;
                }
            }
            // Lighting restoration is best-effort. The imported EnvironmentLighting.asset
            // may have a missing/mismatched m_Script reference after switching Git branches.
            // In that case, read the saved YAML values directly; if unavailable, at least
            // restore the imported Milky Way skybox material.
            string lightingStatus = RestoreLightingWithoutBlocking(settings);
            EditorSceneManager.MarkSceneDirty(scene);
            SceneView.RepaintAll();
            Debug.Log("EOSAT Graphics Transfer: updated " + updated + ", added " + added +
                ". Lighting: " + lightingStatus + ". Noor's cameras/UI/telemetry left intact.");
            EditorUtility.DisplayDialog("Graphics applied", 
                "Updated existing visual objects: " + updated + "\nAdded missing visual objects: " + added + "\n\n" +
                "Your top and playback bars and Noor's UI/camera scripts were not replaced.\n\n" +
                "Lighting: " + lightingStatus + "\n\n" +
                "Inspect Game view and save Ctrl+S. Check Sun/Moon placement with telemetry.", "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Apply problem", ex.Message, "OK");
        }
        finally
        {
            if (temporaryInstance != null) UnityEngine.Object.DestroyImmediate(temporaryInstance);
        }
    }

    // Import an environment even if the cross-branch lighting ScriptableObject is broken.
    // Never modifies the imported lighting asset, scene cameras, Noor's UI, or telemetry code.
    private static string RestoreLightingWithoutBlocking(EOSATGraphicsSnapshot settings)
    {
        if (settings != null)
        {
            RenderSettings.skybox = settings.skybox;
            RenderSettings.ambientMode = settings.ambientMode;
            RenderSettings.ambientLight = settings.ambientLight;
            RenderSettings.ambientSkyColor = settings.ambientSkyColor;
            RenderSettings.ambientEquatorColor = settings.ambientEquatorColor;
            RenderSettings.ambientGroundColor = settings.ambientGroundColor;
            RenderSettings.ambientIntensity = settings.ambientIntensity;
            RenderSettings.fog = settings.fog;
            RenderSettings.fogColor = settings.fogColor;
            RenderSettings.fogMode = settings.fogMode;
            RenderSettings.fogDensity = settings.fogDensity;
            RenderSettings.fogStartDistance = settings.fogStartDistance;
            RenderSettings.fogEndDistance = settings.fogEndDistance;
            RenderSettings.reflectionIntensity = settings.reflectionIntensity;
            return "restored from the lighting asset";
        }

        int restoredFields = 0;
        try
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string physical = Path.Combine(projectRoot, ProfilePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(physical))
            {
                string yaml = File.ReadAllText(physical);
                string materialRef = YamlValue(yaml, "skybox");
                Match guidMatch = Regex.Match(materialRef, @"guid\s*:\s*([0-9a-fA-F]{32})");
                if (guidMatch.Success)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guidMatch.Groups[1].Value);
                    Material importedSkybox = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (importedSkybox != null) { RenderSettings.skybox = importedSkybox; restoredFields++; }
                }
                int enumValue;
                float scalar;
                bool flag;
                Color color;
                if (TryYamlInt(yaml, "ambientMode", out enumValue))
                    { RenderSettings.ambientMode = (AmbientMode)enumValue; restoredFields++; }
                if (TryYamlColor(yaml, "ambientLight", out color))
                    { RenderSettings.ambientLight = color; restoredFields++; }
                if (TryYamlColor(yaml, "ambientSkyColor", out color))
                    { RenderSettings.ambientSkyColor = color; restoredFields++; }
                if (TryYamlColor(yaml, "ambientEquatorColor", out color))
                    { RenderSettings.ambientEquatorColor = color; restoredFields++; }
                if (TryYamlColor(yaml, "ambientGroundColor", out color))
                    { RenderSettings.ambientGroundColor = color; restoredFields++; }
                if (TryYamlFloat(yaml, "ambientIntensity", out scalar))
                    { RenderSettings.ambientIntensity = scalar; restoredFields++; }
                if (TryYamlBool(yaml, "fog", out flag))
                    { RenderSettings.fog = flag; restoredFields++; }
                if (TryYamlColor(yaml, "fogColor", out color))
                    { RenderSettings.fogColor = color; restoredFields++; }
                if (TryYamlInt(yaml, "fogMode", out enumValue))
                    { RenderSettings.fogMode = (FogMode)enumValue; restoredFields++; }
                if (TryYamlFloat(yaml, "fogDensity", out scalar))
                    { RenderSettings.fogDensity = scalar; restoredFields++; }
                if (TryYamlFloat(yaml, "fogStartDistance", out scalar))
                    { RenderSettings.fogStartDistance = scalar; restoredFields++; }
                if (TryYamlFloat(yaml, "fogEndDistance", out scalar))
                    { RenderSettings.fogEndDistance = scalar; restoredFields++; }
                if (TryYamlFloat(yaml, "reflectionIntensity", out scalar))
                    { RenderSettings.reflectionIntensity = scalar; restoredFields++; }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("EOSAT Graphics Transfer: lighting YAML read skipped: " + e.Message);
        }
        if (RenderSettings.skybox == null || restoredFields == 0)
        {
            Material skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/MilkyWay/Material/MilkyWay.mat");
            if (skybox != null)
            {
                RenderSettings.skybox = skybox;
                restoredFields++;
            }
        }
        if (restoredFields > 0)
        {
            Debug.LogWarning("EOSAT Graphics Transfer: lighting asset's ScriptableObject is not loadable; " +
                "recovered " + restoredFields + " render settings from exported YAML/skybox. " +
                "The Earth/Sun/Moon visuals were imported separately.");
            return "recovered " + restoredFields + " settings from YAML / skybox";
        }
        Debug.LogWarning("EOSAT Graphics Transfer: the lighting snapshot was unreadable; " +
            "applied all visual objects, leaving existing scene lighting unchanged.");
        return "not available; existing lighting kept";
    }

    private static string YamlValue(string yaml, string name)
    {
        Match match = Regex.Match(yaml, @"(?m)^\s*" + Regex.Escape(name) + @"\s*:\s*(.*)$");
        return match.Success ? match.Groups[1].Value.Trim() : "";
    }

    private static bool TryYamlFloat(string yaml, string key, out float output)
    {
        return float.TryParse(YamlValue(yaml, key), NumberStyles.Float,
            CultureInfo.InvariantCulture, out output);
    }

    private static bool TryYamlInt(string yaml, string key, out int output)
    {
        return int.TryParse(YamlValue(yaml, key), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out output);
    }

    private static bool TryYamlBool(string yaml, string key, out bool output)
    {
        string value = YamlValue(yaml, key).ToLowerInvariant();
        if (value == "1" || value == "true") { output = true; return true; }
        if (value == "0" || value == "false") { output = false; return true; }
        output = false;
        return false;
    }

    private static bool TryYamlColor(string yaml, string key, out Color output)
    {
        output = Color.white;
        string raw = YamlValue(yaml, key);
        float r, g, b, a;
        if (!TryColorComponent(raw, "r", out r) ||
            !TryColorComponent(raw, "g", out g) ||
            !TryColorComponent(raw, "b", out b)) return false;
        if (!TryColorComponent(raw, "a", out a)) a = 1f;
        output = new Color(r, g, b, a);
        return true;
    }

    private static bool TryColorComponent(string value, string key, out float output)
    {
        Match m = Regex.Match(value, @"(?:\{|,|\s)\s*" + key +
            @"\s*:\s*([-+]?\d*\.?\d+(?:[eE][-+]?\d+)?)");
        return float.TryParse(m.Success ? m.Groups[1].Value : "",
            NumberStyles.Float, CultureInfo.InvariantCulture, out output);
    }

    // A graphics package imported from another Git branch may contain a ScriptableObject
    // whose m_Script GUID refers to the exporting branch's editor script .meta GUID.
    // The asset EXISTS on disk but LoadAssetAtPath<EOSATGraphicsSnapshot> returns null.
    // Repair only that reference, with a timestamped backup outside Assets.
    // No UI, camera, telemetry, scene, or renderer is edited by this repair.
    [MenuItem("Tools/EOSAT-1/Graphics Transfer/3 - Diagnose imported graphics")]
    private static void DiagnoseImportedGraphics()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var light = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
        string sourceScriptGuid = ReadLightingScriptGuid();
        string localScriptGuid = AssetDatabase.AssetPathToGUID("Assets/Editor/EOSATGraphicsTransferTool.cs");
        string details = "Graphics Prefab: " + (prefab == null ? "NOT LOADABLE" : "OK") + "\n" +
                         "Lighting Snapshot: " + (light == null ? "NOT LOADABLE" : "OK") + "\n" +
                         "Imported lighting script GUID: " + (sourceScriptGuid ?? "not found") + "\n" +
                         "Current editor script GUID: " + localScriptGuid + "\n\n" +
                         "An imported lighting asset may have an invalid Unity script reference. " +
                         "The Apply command now imports visuals regardless, restoring lighting " +
                         "from the YAML or imported Milky Way skybox where possible.";
        Debug.Log("EOSAT Graphics Transfer diagnosis\n" + details);
        EditorUtility.DisplayDialog("Graphics transfer diagnosis", details, "OK");
    }

    private static EOSATGraphicsSnapshot LoadLightingProfileWithRepair()
    {
        var snapshot = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
        if (snapshot != null) return snapshot;

        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string physical = Path.Combine(projectRoot, ProfilePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(physical))
        {
            Debug.LogWarning("EOSAT Graphics Transfer: Lighting asset not present at " + ProfilePath);
            return null;
        }

        string localScriptPath = "Assets/Editor/EOSATGraphicsTransferTool.cs";
        string localGuid = AssetDatabase.AssetPathToGUID(localScriptPath);
        string yaml = File.ReadAllText(physical);
        Match link = Regex.Match(yaml,
            @"(?m)^(\s*m_Script\s*:\s*\{\s*fileID\s*:\s*11500000\s*,\s*guid\s*:\s*)([0-9a-fA-F]{32})(\s*,\s*type\s*:\s*3\s*\})");
        if (string.IsNullOrEmpty(localGuid) || !link.Success)
        {
            Debug.LogError("EOSAT Graphics Transfer: Lighting asset is present but could not be " +
                "loaded or repaired. Current editor script GUID: " + localGuid +
                "; YAML script reference found: " + link.Success +
                ". See the Inspector for EnvironmentLighting.asset.");
            return null;
        }
        string importedGuid = link.Groups[2].Value;
        if (string.Equals(importedGuid, localGuid, StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogError("EOSAT Graphics Transfer: Lighting asset already references the local " +
                "script GUID, but Unity cannot load it. Select EnvironmentLighting.asset and inspect " +
                "for Missing Script or compilation errors. No files were modified.");
            return null;
        }

        if (!EditorUtility.DisplayDialog("Repair lighting asset link?",
            "Both imported files exist. The lighting asset references the graphics exporter's " +
            "script GUID from your MAIN branch, not this integration branch.\n\n" +
            "Fix ONLY the ScriptableObject link in EnvironmentLighting.asset? " +
            "A backup will be written to Downloads before modifying it.",
            "Repair and continue", "Cancel")) return null;

        try
        {
            string backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads", "EOSAT_Graphics_Lighting_Backups");
            Directory.CreateDirectory(backups);
            string backup = Path.Combine(backups,
                "EnvironmentLighting_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".asset.bak");
            File.Copy(physical, backup, false);
            string fixedYaml = yaml.Substring(0, link.Groups[2].Index) + localGuid +
                yaml.Substring(link.Groups[2].Index + link.Groups[2].Length);
            File.WriteAllText(physical, fixedYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ProfilePath, ImportAssetOptions.ForceUpdate);
            snapshot = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
            if (snapshot == null)
            {
                Debug.LogError("EOSAT Graphics Transfer: Re-linked lighting script but asset still " +
                    "cannot load. Backup saved at " + backup +
                    ". The visual Prefab and other assets were not changed.");
                return null;
            }
            Debug.Log("EOSAT Graphics Transfer: repaired lighting ScriptableObject GUID. Backup: " + backup);
            return snapshot;
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            return null;
        }
    }

    private static string ReadLightingScriptGuid()
    {
        try
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string physical = Path.Combine(projectRoot, ProfilePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(physical)) return null;
            Match link = Regex.Match(File.ReadAllText(physical),
                @"(?m)^\s*m_Script\s*:\s*\{\s*fileID\s*:\s*11500000\s*,\s*guid\s*:\s*([0-9a-fA-F]{32})");
            return link.Success ? link.Groups[1].Value : null;
        }
        catch (Exception) { return null; }
    }

    private static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.CreateFolder("Assets", "EOSATGraphicsTransfer");
    }

    private static GameObject FindSceneObject(Scene scene, string name, GameObject excludedRoot = null)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == excludedRoot || root.name == "__EOSAT_Graphics_Snapshot") continue;
            GameObject found = FindNamedRecursive(root.transform, name);
            if (found != null) return found;
        }
        return null;
    }

    private static GameObject FindNamedRecursive(Transform current, string name)
    {
        if (current.name == name) return current.gameObject;
        foreach (Transform child in current)
        {
            GameObject result = FindNamedRecursive(child, name);
            if (result != null) return result;
        }
        return null;
    }

    private static void StripCustomBehaviours(GameObject root)
    {
        MonoBehaviour[] components = root.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = components.Length - 1; i >= 0; i--)
        {
            MonoBehaviour component = components[i];
            if (component == null) continue;
            // Unity's URP Volume is a visual component. Keep its profile if it is a MonoBehaviour.
            if (component.GetType().Name == "Volume") continue;
            UnityEngine.Object.DestroyImmediate(component);
        }
    }

    private static void ApplyVisualComponents(GameObject source, GameObject target)
    {
        ApplyOne(source.transform, target.transform);
        foreach (Transform srcChild in source.transform)
        {
            string path = RelativePath(source.transform, srcChild);
            CopyRecursive(source.transform, srcChild, target.transform, path);
        }
    }

    private static void CopyRecursive(Transform sourceRoot, Transform source, Transform targetRoot, string path)
    {
        Transform dest = targetRoot.Find(path);
        if (dest != null) ApplyOne(source, dest);
        foreach (Transform child in source)
            CopyRecursive(sourceRoot, child, targetRoot, RelativePath(sourceRoot, child));
    }

    private static string RelativePath(Transform root, Transform element)
    {
        var parts = new List<string>();
        Transform current = element;
        while (current != null && current != root)
        {
            parts.Insert(0, current.name);
            current = current.parent;
        }
        return string.Join("/", parts.ToArray());
    }

    private static void ApplyOne(Transform src, Transform dst)
    {
        Renderer sourceRenderer = src.GetComponent<Renderer>();
        Renderer targetRenderer = dst.GetComponent<Renderer>();
        if (sourceRenderer != null && targetRenderer != null)
        {
            Undo.RecordObject(targetRenderer, "EOSAT materials");
            targetRenderer.sharedMaterials = sourceRenderer.sharedMaterials;
            targetRenderer.enabled = sourceRenderer.enabled;
            targetRenderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
            targetRenderer.receiveShadows = sourceRenderer.receiveShadows;
            EditorUtility.SetDirty(targetRenderer);
        }
        MeshFilter meshSource = src.GetComponent<MeshFilter>();
        MeshFilter meshTarget = dst.GetComponent<MeshFilter>();
        if (meshSource != null && meshTarget != null)
        {
            Undo.RecordObject(meshTarget, "EOSAT mesh");
            meshTarget.sharedMesh = meshSource.sharedMesh;
        }
        Light lightSource = src.GetComponent<Light>();
        Light lightTarget = dst.GetComponent<Light>();
        if (lightSource != null && lightTarget != null)
        {
            Undo.RecordObject(lightTarget, "EOSAT lighting");
            lightTarget.type = lightSource.type;
            lightTarget.color = lightSource.color;
            lightTarget.intensity = lightSource.intensity;
            lightTarget.range = lightSource.range;
            lightTarget.spotAngle = lightSource.spotAngle;
            lightTarget.shadows = lightSource.shadows;
            lightTarget.enabled = lightSource.enabled;
            // No rotation changes: Noor's camera and Sun/attitude logic must retain control.
        }
        // If a URP Volume exists in both versions, move its shared postprocess profile only.
        Component srcVolume = FindComponentByTypeName(src, "Volume");
        Component dstVolume = FindComponentByTypeName(dst, "Volume");
        if (srcVolume != null && dstVolume != null && srcVolume.GetType() == dstVolume.GetType())
        {
            PropertyInfo prop = srcVolume.GetType().GetProperty("sharedProfile", BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanRead && prop.CanWrite)
            {
                Undo.RecordObject(dstVolume, "EOSAT postprocessing");
                prop.SetValue(dstVolume, prop.GetValue(srcVolume, null), null);
            }
        }
    }

    private static Component FindComponentByTypeName(Transform t, string typeName)
    {
        foreach (Component component in t.GetComponents<Component>())
            if (component != null && component.GetType().Name == typeName) return component;
        return null;
    }
}
#endif
