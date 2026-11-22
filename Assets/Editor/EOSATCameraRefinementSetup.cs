#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class EOSATCameraRefinementSetup
{
    [MenuItem("Tools/EOSAT-1/Client Specification/Apply Smooth Motion + Camera Fix")]
    private static void Install()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("EOSAT-1", "Stop Unity Play Mode first.", "OK");
            return;
        }
        GameObject main = GameObject.Find("Main Camera");
        EOSATOfficialVRBridge bridge = Object.FindFirstObjectByType<EOSATOfficialVRBridge>();
        if (main == null || bridge == null)
        {
            EditorUtility.DisplayDialog("EOSAT-1",
                "Open EOSAT1_MainScene 4 and select Official Sample first. Main Camera or EOSATOfficialVRBridge was not found.", "OK");
            return;
        }
        EOSATClientCameraRefinement rig = main.GetComponent<EOSATClientCameraRefinement>();
        if (rig == null) rig = Undo.AddComponent<EOSATClientCameraRefinement>(main);
        Undo.RecordObject(rig, "Configure official camera refinement");
        rig.views = main.GetComponent<FourViewCameraController>();
        rig.bridge = bridge;
        rig.satellite = bridge.satellite;
        rig.earth = bridge.earth;
        rig.sun = bridge.sunObject;
        if (rig.satellite == null)
        {
            GameObject sat = GameObject.Find("EOSAT1_Satellite");
            if (sat != null) rig.satellite = sat.transform;
        }
        if (rig.earth == null)
        {
            GameObject earth = GameObject.Find("Earth");
            if (earth != null) rig.earth = earth.transform;
        }
        EditorUtility.SetDirty(rig);
        EditorSceneManager.MarkSceneDirty(main.scene);
        Selection.activeGameObject = main;
        EditorUtility.DisplayDialog("EOSAT-1",
            "Camera refinement installed on Main Camera.\n\nSave the scene (Ctrl+S), then Play.\n\nThe original camera component remains attached for UI buttons. The new rig takes over its camera positioning only in official client mode.", "OK");
    }
}
#endif
