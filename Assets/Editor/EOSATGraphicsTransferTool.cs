// EOSAT-1 graphics-only transfer between Git branches.
// Editor-only tool. Does not edit UI, cameras, telemetry receivers, or orbit scripts.
// Created for Unity 6.x / uGUI / URP workflow.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
        EOSATGraphicsSnapshot settings = AssetDatabase.LoadAssetAtPath<EOSATGraphicsSnapshot>(ProfilePath);
        if (sourceAsset == null || settings == null)
        {
            EditorUtility.DisplayDialog("Graphics package missing", 
                "Import EOSAT1_Graphics_From_Main.unitypackage into this branch before using Apply.", "OK");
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
            EditorSceneManager.MarkSceneDirty(scene);
            SceneView.RepaintAll();
            Debug.Log("EOSAT Graphics Transfer: updated " + updated + ", added " + added + ". Noor's cameras/UI/telemetry left intact.");
            EditorUtility.DisplayDialog("Graphics applied", 
                "Updated existing visual objects: " + updated + "\nAdded missing visual objects: " + added + "\n\n" +
                "Your top and playback bars and Noor's UI/camera scripts were not replaced.\n\n" +
                "Inspect the Game view, then Ctrl+S. Check the Sun and Moon placement against the simulator before considering the integration finished.", "OK");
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
