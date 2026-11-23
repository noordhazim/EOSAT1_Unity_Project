#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// EDITOR-ONLY installer for the user's imported 3D Sun artwork.
// Does not replace Noor's camera controller, buttons, HUD or telemetry binder.
public sealed class EOSAT3DSunSmoothSetup : EditorWindow
{
    private GameObject sunModel;
    private string sourcePath;
    private float visualDiameter = 2.2f;
    private bool searched;
    private string searchMessage = "";

    [MenuItem("Tools/EOSAT-1/Integration/Use 3D Sun + Smooth Replay")]
    public static void Open()
    {
        EOSAT3DSunSmoothSetup window = GetWindow<EOSAT3DSunSmoothSetup>(true, "EOSAT: 3D Sun + Smooth Orbit");
        window.minSize = new Vector2(480, 315);
        window.Show();
    }

    private void OnEnable()
    {
        if (!searched) AutoFindSun();
    }

    private void OnGUI()
    {
        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("EOSAT-1: Imported 3D Sun + Continuous Orbit", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Preserves Noor's scene, camera buttons, telemetry panel, and your top/playback bars. " +
            "It replaces only the visible Sun geometry and enables continuous telemetry interpolation.", MessageType.Info);
        sunModel = (GameObject)EditorGUILayout.ObjectField("Actual 3D Sun asset", sunModel, typeof(GameObject), false);
        EditorGUILayout.LabelField("Detected asset", string.IsNullOrEmpty(sourcePath) ? "Select a prefab/model if auto-find failed" : sourcePath, EditorStyles.wordWrappedMiniLabel);
        visualDiameter = EditorGUILayout.Slider("Sun diameter (Unity units)", visualDiameter, 0.5f, 8f);
        EditorGUILayout.HelpBox(
            "The Sun is a distant visual marker, not a physically scaled star. " +
            "Its position/direction comes from the mission replay, not from a guessed orbit.", MessageType.None);
        if (GUILayout.Button("Auto-find imported Sun from 3D asset pack", GUILayout.Height(26))) AutoFindSun();
        EditorGUILayout.Space(8);
        using (new EditorGUI.DisabledScope(sunModel == null || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("APPLY 3D SUN + SMOOTH ORBIT", GUILayout.Height(38))) Apply();
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            EditorGUILayout.HelpBox("Exit Play Mode before applying.", MessageType.Warning);
        if (sunModel == null)
            EditorGUILayout.HelpBox("Could not safely identify the exact Sun model. In the Project window, select or drag the imported Sun prefab/model into the field above; no generic sphere will be substituted.", MessageType.Warning);
        if (!string.IsNullOrEmpty(searchMessage))
            EditorGUILayout.HelpBox(searchMessage, MessageType.None);
    }

    private static bool HasVisual(GameObject go)
    {
        return go != null && go.GetComponentsInChildren<Renderer>(true).Length > 0;
    }

    private void AutoFindSun()
    {
        searched = true;
        sunModel = null;
        sourcePath = "";
        searchMessage = "";
        int bestScore = int.MinValue;
        foreach (string guid in AssetDatabase.FindAssets("Sun", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path)) continue;
            GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!HasVisual(go)) continue;
            string file = Path.GetFileNameWithoutExtension(path);
            if (file.IndexOf("sun", StringComparison.OrdinalIgnoreCase) < 0) continue;
            int score = 0;
            if (path.IndexOf("Planets of the Solar System", StringComparison.OrdinalIgnoreCase) >= 0) score += 200;
            if (path.IndexOf("/Prefabs/", StringComparison.OrdinalIgnoreCase) >= 0) score += 80;
            if (file.Equals("Sun", StringComparison.OrdinalIgnoreCase)) score += 90;
            else if (file.StartsWith("Sun", StringComparison.OrdinalIgnoreCase)) score += 40;
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) score += 30;
            if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) score += 10;
            if (path.IndexOf("EOSATGraphicsTransfer", StringComparison.OrdinalIgnoreCase) >= 0) score -= 40;
            if (score > bestScore)
            {
                bestScore = score;
                sunModel = go;
                sourcePath = path;
            }
        }
        // Prefer the actual main-branch Sun from the exported graphics snapshot
        // if the asset pack has no stand-alone Sun prefab/model.
        if (sunModel == null)
        {
            const string snapshotPath = "Assets/EOSATGraphicsTransfer/EnvironmentVisuals.prefab";
            GameObject snapshot = AssetDatabase.LoadAssetAtPath<GameObject>(snapshotPath);
            if (snapshot != null)
            {
                Transform mainSun = FindDescendant(snapshot.transform, "Sun");
                if (mainSun != null && HasVisual(mainSun.gameObject))
                {
                    sunModel = mainSun.gameObject;
                    sourcePath = snapshotPath + "  (original Sun from main branch)";
                }
            }
        }
        searchMessage = sunModel != null ?
            "Found a 3D Sun with " + sunModel.GetComponentsInChildren<Renderer>(true).Length +
            " renderer(s). Review the source path before applying." :
            "No stand-alone 3D Sun asset found automatically. Select the model in the Project browser.";
    }

    private static Transform FindDescendant(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        foreach (Transform child in parent)
        {
            Transform t = FindDescendant(child, name);
            if (t != null) return t;
        }
        return null;
    }

    private void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || sunModel == null) return;
        EOSATUnifiedReplay replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (replay == null)
        {
            EditorUtility.DisplayDialog("Replay component missing", "The EOSATUnifiedReplay component is not present. Install the earlier orbit integration first.", "OK");
            return;
        }
        GameObject sat = GameObject.Find("EOSAT1_Satellite");
        GameObject earth = GameObject.Find("Earth");
        if (sat == null || earth == null)
        {
            EditorUtility.DisplayDialog("Scene objects missing", "Open EOSAT1_MainScene 4 before applying. Earth and EOSAT1_Satellite must exist.", "OK");
            return;
        }
        if (!HasVisual(sunModel))
        {
            EditorUtility.DisplayDialog("No visible Sun mesh", "Selected Sun asset has no renderer. Please select the imported 3D Sun model/prefab.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Apply only Sun artwork + smoothing?",
            "Source: " + (string.IsNullOrEmpty(sourcePath) ? AssetDatabase.GetAssetPath(sunModel) : sourcePath) +
            "\n\nThis keeps Noor's cameras, side panel, satellite orbit data, and both existing HUD bars. " +
            "It disables the old placeholder Sun renderer but preserves the Sun GameObject and simulation references. Continue?",
            "Apply", "Cancel")) return;

        try
        {
            // Keep a recoverable scene copy outside Assets and Git.
            Scene scene = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scene.path))
            {
                try
                {
                    string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "_EOSAT_SCENE_BACKUPS");
                    Directory.CreateDirectory(dir);
                    File.Copy(scene.path, Path.Combine(dir,
                        "EOSAT_before_3DSun_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".unity"));
                }
                catch (Exception ex) { Debug.LogWarning("Optional EOSAT scene backup failed: " + ex.Message); }
            }

            GameObject root = GameObject.Find("Sun");
            if (root == null)
            {
                root = new GameObject("Sun");
                Undo.RegisterCreatedObjectUndo(root, "Create Sun visual anchor");
            }
            Transform previous = root.transform.Find("Sun_3D_Visual");
            if (previous != null) Undo.DestroyObjectImmediate(previous.gameObject);

            GameObject model = Instantiate(sunModel);
            model.name = "Sun_3D_Visual";
            Undo.RegisterCreatedObjectUndo(model, "Import actual 3D Sun artwork");
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            // Keep the model's native materials, shaders, textures, geometry and child hierarchy.
            // Normalize only apparent diameter to remain visible at Unity's compressed VR scale.
            Bounds total = new Bounds(Vector3.zero, Vector3.zero);
            bool found = false;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!found) { total = renderer.bounds; found = true; }
                else total.Encapsulate(renderer.bounds);
            }
            if (found)
            {
                float diameter = total.size.magnitude;
                if (diameter > .00001f)
                    model.transform.localScale *= Mathf.Clamp(visualDiameter / diameter, .0000001f, 1000000f);
            }
            foreach (MonoBehaviour behaviour in model.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null) Undo.DestroyObjectImmediate(behaviour);
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
                if (collider != null) Undo.DestroyObjectImmediate(collider);
            foreach (Camera camera in model.GetComponentsInChildren<Camera>(true))
                if (camera != null) Undo.DestroyObjectImmediate(camera);
            SetLayers(model.transform, 0);

            // Old Sun was a Unity primitive; keep its Transform for the replay but remove
            // only its renderer, otherwise two Suns would appear in the same place.
            foreach (Renderer oldRenderer in root.GetComponents<Renderer>())
            {
                Undo.RecordObject(oldRenderer, "Hide generic Sun sphere");
                oldRenderer.enabled = false;
            }
            Undo.RecordObject(replay, "Activate smooth replay + 3D Sun");
            replay.sunVisual = root.transform;
            replay.smoothBetweenSampleFrames = true;
            replay.enabled = true;
            EditorUtility.SetDirty(replay);

            foreach (EOSATNoorSunView view in FindObjectsByType<EOSATNoorSunView>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(view, "Use real 3D Sun with Noor camera");
                view.sun = root.transform;
                view.replay = replay;
                EditorUtility.SetDirty(view);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Debug.Log("EOSAT: installed imported 3D Sun from " + sourcePath +
                      " and enabled continuous Hermite/Slerp interpolation at 1x, 20x and 40x. " +
                      "Noor UI and all camera callbacks preserved. Save the scene now (Ctrl+S).");
            EditorUtility.DisplayDialog("3D Sun + smooth orbit ready",
                "Imported Sun model: " + (string.IsNullOrEmpty(sourcePath) ? sunModel.name : sourcePath) +
                "\nContinuous interpolation is enabled for 1x/20x/40x.\n\n" +
                "Ctrl+S, press Play, and test Noor's Sun View and 20x/40x playback. " +
                "The orbital data and UI scripts were not replaced.", "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("3D Sun installation failed", ex.Message, "OK");
        }
    }

    private static void SetLayers(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root) SetLayers(child, layer);
    }
}
#endif
