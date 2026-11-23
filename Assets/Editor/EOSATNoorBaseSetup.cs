#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class EOSATNoorBaseSetup
{
    [MenuItem("Tools/EOSAT-1/Noor Scene/Keep Noor UI + Add Top and Playback ONLY")]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Stop Play Mode", "Stop the simulation before running this setup.", "OK");
            return;
        }
        GameObject ui = GameObject.Find("SatelliteUI");
        if (ui == null || ui.GetComponent<Canvas>() == null)
        {
            EditorUtility.DisplayDialog("SatelliteUI not found",
                "Open Noor's ORIGINAL EOSAT1_MainScene 4 (from her feature/side-menu-satellite branch). " +
                "The scene must contain SatelliteUI with its Canvas and original, functional camera controls.", "OK");
            return;
        }
        bool foundNoorPanel = ui.transform.Find("SideMenuPanel") != null;
        if (!foundNoorPanel)
        {
            EditorUtility.DisplayDialog("Noor side panel not found",
                "This scene has no SideMenuPanel under SatelliteUI. Use Noor's original scene first; " +
                "do not start from the imported Prefab in the main-based scene.", "OK");
            return;
        }
        Undo.RegisterFullObjectHierarchyUndo(ui, "EOSAT UI: Noor base + top/playback");

        // Older generated dashboard also produces the camera/sidebar UI.
        // Disable it without deleting its code, inspector data, or the UI Noor built.
        int disabledOld = 0;
        foreach (MonoBehaviour script in ui.GetComponents<MonoBehaviour>())
        {
            if (script == null) continue;
            if (script.GetType().Name == "EOSATDashboardBuilder" && script.enabled)
            {
                Undo.RecordObject(script, "Disable old generated dashboard");
                script.enabled = false;
                EditorUtility.SetDirty(script);
                disabledOld++;
            }
        }
        // The old camera refinement can override Noor's camera views every frame.
        Camera main = Camera.main;
        if (main != null)
            foreach (MonoBehaviour script in main.GetComponents<MonoBehaviour>())
                if (script != null && script.GetType().Name == "EOSATClientCameraRefinement" && script.enabled)
                {
                    Undo.RecordObject(script, "Give camera control back to Noor's scene");
                    script.enabled = false;
                    EditorUtility.SetDirty(script);
                    disabledOld++;
                }

        EOSATTopPlaybackOnly bars = ui.GetComponent<EOSATTopPlaybackOnly>();
        if (bars == null) bars = Undo.AddComponent<EOSATTopPlaybackOnly>(ui);
        bars.enabled = true;
        EditorUtility.SetDirty(bars);
        EditorSceneManager.MarkSceneDirty(ui.scene);
        Selection.activeGameObject = ui;
        EditorUtility.DisplayDialog("Top + Playback installed",
            "Noor's SideMenuPanel and camera controls were NOT altered.\n\n" +
            "Added the independent top telemetry / bottom playback component on SatelliteUI.\n" +
            "Disabled " + disabledOld + " legacy generated dashboard/camera override component(s).\n\n" +
            "Save the scene (Ctrl+S), then press Play. The playback bar will require a receiver " +
            "that supports pause, speed and seek. If it does not, those controls will be disabled " +
            "rather than pretending to work.", "OK");
    }
}
#endif
