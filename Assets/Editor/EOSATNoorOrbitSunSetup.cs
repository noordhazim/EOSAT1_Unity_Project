#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// One-click, additive integration. Never replaces Noor's camera controller,
// scene, UI prefab, TelemetryReceiver source code, or the existing playback bar.
public static class EOSATNoorOrbitSunSetup
{
    [MenuItem("Tools/EOSAT-1/Integration/Connect Orbit + Sun + Noor Telemetry")]
    public static void Install()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Exit Play Mode", "Stop the game before installing the integration.", "OK");
            return;
        }
        GameObject ui = GameObject.Find("SatelliteUI");
        GameObject earth = GameObject.Find("Earth");
        GameObject satellite = GameObject.Find("EOSAT1_Satellite");
        Camera main = Camera.main;
        if (main == null)
        {
            GameObject named = GameObject.Find("Main Camera");
            if (named != null) main = named.GetComponent<Camera>();
        }
        TextAsset sample = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/EOSAT_Client_Sample.txt");
        if (ui == null || earth == null || satellite == null || main == null || sample == null)
        {
            EditorUtility.DisplayDialog("Integration setup needs the original scene",
                "Open Noor's EOSAT1_MainScene 4 with SatelliteUI, Earth, EOSAT1_Satellite, and Main Camera. " +
                "The installer also needs Assets/Resources/EOSAT_Client_Sample.txt.\n\n" +
                "SatelliteUI: " + (ui != null) + "\nEarth: " + (earth != null) +
                "\nSatellite: " + (satellite != null) + "\nMain Camera: " + (main != null) +
                "\nOfficial sample: " + (sample != null), "OK");
            return;
        }
        if (ui.transform.Find("SideMenuPanel") == null)
        {
            EditorUtility.DisplayDialog("Noor's working scene required",
                "SideMenuPanel was not found under SatelliteUI. Use the branch based on Noor's ORIGINAL scene; " +
                "do not merge the imported side-panel Prefab in its place.", "OK");
            return;
        }

        // Take a timestamped copy of the scene before any edits, outside Assets
        // to avoid creating duplicate enabled scenes or altering Git history.
        string scenePath = ui.scene.path;
        if (!string.IsNullOrEmpty(scenePath))
        {
            string backup = System.IO.Path.Combine(
                System.IO.Directory.GetParent(Application.dataPath).FullName,
                "_EOSAT_SCENE_BACKUPS/" + System.IO.Path.GetFileNameWithoutExtension(scenePath) +
                "_before_orbit_sun_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".unity");
            string targetDir = System.IO.Path.GetDirectoryName(backup);
            try
            {
                if (System.IO.File.Exists(scenePath))
                {
                    System.IO.Directory.CreateDirectory(targetDir);
                    System.IO.File.Copy(scenePath, backup);
                }
            }
            catch (Exception error) { Debug.LogWarning("Optional scene backup could not be saved: " + error.Message); }
        }

        EOSATUnifiedReplay replay = ui.GetComponent<EOSATUnifiedReplay>();
        if (replay == null) replay = Undo.AddComponent<EOSATUnifiedReplay>(ui);
        Undo.RecordObject(replay, "Configure EOSAT official sample replay");
        replay.enabled = true;
        replay.officialSample = sample;
        replay.satellite = satellite.transform;
        replay.earth = earth.transform;
        replay.visualEarthRadius = Mathf.Abs(earth.transform.lossyScale.x) * .5f;
        if (replay.visualEarthRadius < .5f) replay.visualEarthRadius = 5f;
        if (replay.sunDirectionalLight == null)
        {
            foreach (Light light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (light.type == LightType.Directional) { replay.sunDirectionalLight = light; break; }
        }
        replay.sunVisual = GetOrCreateSun();
        EditorUtility.SetDirty(replay);

        EOSATNoorTelemetryBinder binder = ui.GetComponent<EOSATNoorTelemetryBinder>();
        if (binder == null) binder = Undo.AddComponent<EOSATNoorTelemetryBinder>(ui);
        Undo.RecordObject(binder, "Connect telemetry to Noor's panels");
        binder.replay = replay;
        binder.satelliteUI = ui.transform;
        binder.enabled = true;
        EditorUtility.SetDirty(binder);

        EOSATNoorSunView sunView = main.GetComponent<EOSATNoorSunView>();
        if (sunView == null) sunView = Undo.AddComponent<EOSATNoorSunView>(main.gameObject);
        Undo.RecordObject(sunView, "Connect Noor's Sun view");
        sunView.enabled = true;
        sunView.replay = replay;
        sunView.mainCamera = main;
        sunView.earth = earth.transform;
        sunView.satellite = satellite.transform;
        sunView.sun = replay.sunVisual;
        sunView.noorCanvas = ui.transform;
        EditorUtility.SetDirty(sunView);

        // The EXISTING generated top/playback bar recognizes an authoritative
        // source through its public MonoBehaviour field; no replacement required.
        int topConnected = 0;
        foreach (MonoBehaviour mb in ui.GetComponents<MonoBehaviour>())
        {
            if (mb == null) continue;
            Type type = mb.GetType();
            if (type.Name != "EOSATTopPlaybackOnly") continue;
            FieldInfo field = type.GetField("officialBridge", BindingFlags.Public | BindingFlags.Instance);
            if (field != null && typeof(MonoBehaviour).IsAssignableFrom(field.FieldType))
            {
                Undo.RecordObject(mb, "Link top & playback to official client sample");
                field.SetValue(mb, replay);
                EditorUtility.SetDirty(mb);
                topConnected++;
            }
        }
        // Stop only the old TCP-8100 state receiver from moving the spacecraft
        // simultaneously with our offline sample. The component and data are retained.
        int receiversPaused = 0;
        foreach (MonoBehaviour mb in ui.GetComponents<MonoBehaviour>())
        {
            if (mb == null || mb.GetType().Name != "TelemetryReceiver" || !mb.enabled) continue;
            Undo.RecordObject(mb, "Pause legacy receiver while offline sample owns the orbit");
            mb.enabled = false;
            EditorUtility.SetDirty(mb);
            receiversPaused++;
        }
        // Main Camera must stay controlled by Noor, except for the explicit Sun View.
        foreach (MonoBehaviour mb in main.GetComponents<MonoBehaviour>())
        {
            if (mb == null || mb.GetType().Name != "EOSATClientCameraRefinement" || !mb.enabled) continue;
            Undo.RecordObject(mb, "Keep Noor's camera control active");
            mb.enabled = false;
            EditorUtility.SetDirty(mb);
        }
        EditorSceneManager.MarkSceneDirty(ui.scene);
        Selection.activeGameObject = ui;
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("EOSAT mission replay installed",
            "Connected the OFFICIAL SAMPLE orbit to EOSAT1_Satellite, Earth rotation, Sun visual, and Noor's existing UI.\n\n" +
            "Top/playback linked: " + topConnected + " (0 means you need the existing top/playback addon).\n" +
            "Old TCP telemetry receiver disabled: " + receiversPaused + " (component preserved).\n\n" +
            "The existing Noor camera buttons are not replaced; Sun View adds an extra Sun POV and transparent Earth when obstructing.\n" +
            "The sample contains no power telemetry, so power/battery values will show N/A, not invented values.\n\n" +
            "SAVE (Ctrl+S), press Play, check Console for the number of telemetry readouts connected, and test all camera views.", "OK");
    }

    private static Transform GetOrCreateSun()
    {
        GameObject found = GameObject.Find("Sun");
        if (found != null) return found.transform;
        GameObject sun = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sun.name = "Sun";
        Undo.RegisterCreatedObjectUndo(sun, "Create visible simulated Sun");
        sun.transform.localScale = Vector3.one * 2.2f;
        Collider collider = sun.GetComponent<Collider>();
        if (collider != null) Undo.DestroyObjectImmediate(collider);
        Material material = null;
        foreach (string guid in AssetDatabase.FindAssets("Sun_Mat t:Material"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!System.IO.Path.GetFileNameWithoutExtension(path).Equals("Sun_Mat", StringComparison.OrdinalIgnoreCase)) continue;
            material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) break;
        }
        if (material == null)
        {
            const string path = "Assets/EOSATGraphicsTransfer/EOSAT_Sun_Emissive.mat";
            material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                material = new Material(shader);
                material.name = "EOSAT_Sun_Emissive";
                Color color = new Color(1f, .82f, .4f);
                if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
                else if (material.HasProperty("_Color")) material.SetColor("_Color", color);
                System.IO.Directory.CreateDirectory("Assets/EOSATGraphicsTransfer");
                AssetDatabase.CreateAsset(material, path);
            }
        }
        MeshRenderer renderer = sun.GetComponent<MeshRenderer>();
        if (renderer != null && material != null) renderer.sharedMaterial = material;
        return sun.transform;
    }

    [MenuItem("Tools/EOSAT-1/Integration/Diagnose Replay + Noor UI")]
    public static void Diagnose()
    {
        EOSATUnifiedReplay replay = UnityEngine.Object.FindFirstObjectByType<EOSATUnifiedReplay>();
        EOSATNoorTelemetryBinder binder = UnityEngine.Object.FindFirstObjectByType<EOSATNoorTelemetryBinder>();
        EOSATNoorSunView sun = UnityEngine.Object.FindFirstObjectByType<EOSATNoorSunView>();
        Debug.Log("EOSAT integration diagnostic:\n" +
                  "Official sample replay: " + (replay != null ? replay.StatusMessage : "NOT ATTACHED") + "\n" +
                  "Noor telemetry binder: " + (binder != null ? "ATTACHED" : "NOT ATTACHED") + "\n" +
                  "Sun view bridge: " + (sun != null ? "ATTACHED" : "NOT ATTACHED") + "\n" +
                  "Sun object: " + (GameObject.Find("Sun") != null ? "PRESENT" : "MISSING") + "\n" +
                  "Use Play Mode to validate actual telemetry updates and Sun View buttons.");
    }
}
#endif
