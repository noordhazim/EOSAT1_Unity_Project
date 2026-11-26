#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Same menu/class name as the original add-on: replaces it, does not create duplicates.
public static class EOSATCoordinateVectorsSetup
{
    [MenuItem("Tools/EOSAT-1/Vectors/Install Earth + Satellite Axes and Vectors")]
    private static void Install() { Apply(); }

    [MenuItem("Tools/EOSAT-1/Vectors/Apply Clean Arrows + Legend")]
    private static void ApplyClean() { Apply(); }

    private static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("EOSAT Vector Index", "Stop Play Mode before applying the visualization setup.", "OK");
            return;
        }
        GameObject earth = GameObject.Find("Earth");
        GameObject satellite = GameObject.Find("EOSAT1_Satellite");
        if (earth == null || satellite == null)
        {
            EditorUtility.DisplayDialog("EOSAT Vector Index", "Open EOSAT1_MainScene 4. This setup needs Earth and EOSAT1_Satellite.", "OK");
            return;
        }
        EOSATCoordinateVectors overlay = Object.FindFirstObjectByType<EOSATCoordinateVectors>(FindObjectsInactive.Include);
        if (overlay == null)
        {
            GameObject root = new GameObject("EOSAT_CoordinateVectors");
            Undo.RegisterCreatedObjectUndo(root, "Create EOSAT vectors");
            overlay = Undo.AddComponent<EOSATCoordinateVectors>(root);
        }
        Undo.RecordObject(overlay, "Apply clean arrows and separate vector index");
        overlay.earth = earth.transform;
        overlay.satellite = satellite.transform;
        overlay.showLabels = false;
        overlay.showLegend = true;
        overlay.legendPlacement = EOSATCoordinateVectors.LegendPlacement.Auto;
        // Smaller arrows suited to the current compressed-scale EOSAT mission environment.
        overlay.eciAxisEndRadiusMultiplier = 1.15f;
        overlay.satelliteAxisLength = .38f;
        overlay.earthVectorLength = .55f;
        overlay.sunVectorLength = .55f;
        overlay.lineWidth = .012f;
        overlay.arrowheadLengthRatio = .22f;

        MonoBehaviour fallback = null;
        foreach (MonoBehaviour b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (b == null) continue;
            string type = b.GetType().Name;
            if (type == "EOSATUnifiedReplay" && b.isActiveAndEnabled) { fallback = b; break; }
            if (type == "EOSATOfficialVRBridge" && b.isActiveAndEnabled) fallback = b;
        }
        if (fallback != null) overlay.telemetrySource = fallback;
        EditorUtility.SetDirty(overlay);
        EditorSceneManager.MarkSceneDirty(overlay.gameObject.scene);
        Selection.activeGameObject = overlay.gameObject;
        Debug.Log("EOSAT vectors: updated existing overlay to compact arrows and an independent vector legend. No orbit, camera, UI, or telemetry scripts were altered.");
        EditorUtility.DisplayDialog("EOSAT Vectors Updated",
            "Clean 3D arrows plus a separate VECTOR INDEX panel are configured.\n\n" +
            "Save the scene (Ctrl+S), then Play.\n" +
            "No giant 3D text labels. Earth ECI and body frames remain telemetry-correct.\n" +
            "The legend appears at the upper right on desktop and follows the view in headset VR.", "OK");
    }
}
#endif
