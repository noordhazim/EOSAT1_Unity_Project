#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class EOSATClientSetup
{
    [MenuItem("Tools/EOSAT-1/Client Specification/Use Official Sample (smo-vr/1)")]
    public static void UseSample() { Configure(EOSATOfficialVRBridge.SourceMode.OfficialSampleReplay); }

    [MenuItem("Tools/EOSAT-1/Client Specification/Use Official Live Simulator (smo-vr/1)")]
    public static void UseLive() { Configure(EOSATOfficialVRBridge.SourceMode.OfficialLive); }

    [MenuItem("Tools/EOSAT-1/Client Specification/Restore Existing CSV Replay")]
    public static void UseLegacy() { Configure(EOSATOfficialVRBridge.SourceMode.ExistingCsvReplay); }

    private static void Configure(EOSATOfficialVRBridge.SourceMode chosen)
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("EOSAT-1", "Stop Play Mode before switching sources.", "OK");
            return;
        }
        Canvas[] canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Canvas target = null;
        foreach (Canvas c in canvases) if (c.name == "SatelliteUI") { target = c; break; }
        if (target == null)
        {
            EditorUtility.DisplayDialog("EOSAT-1", "Open your EOSAT1_MainScene 4 and find the SatelliteUI Canvas.", "OK");
            return;
        }
        GameObject go = target.gameObject;
        EOSATOfficialVRBridge bridge = go.GetComponent<EOSATOfficialVRBridge>();
        if (bridge == null) bridge = Undo.AddComponent<EOSATOfficialVRBridge>(go);
        Undo.RecordObject(bridge, "Configure EOSAT official client");
        bridge.source = chosen;
        bridge.existingCsvReceiver = go.GetComponent<TelemetryReceiver>();
        bridge.telemetryDisplay = go.GetComponent<TelemetryDisplay>();
        if (bridge.solarController == null && bridge.telemetryDisplay != null)
            bridge.solarController = bridge.telemetryDisplay.solarPanelController;
        if (bridge.solarController == null)
            bridge.solarController = Object.FindFirstObjectByType<SolarPanelController>();
        if (bridge.satellite == null)
        {
            GameObject satellite = GameObject.Find("EOSAT1_Satellite");
            if (satellite != null) bridge.satellite = satellite.transform;
        }
        if (bridge.earth == null)
        {
            GameObject earth = GameObject.Find("Earth");
            if (earth != null) bridge.earth = earth.transform;
        }
        if (bridge.sunObject == null)
        {
            GameObject sun = GameObject.Find("Sun");
            if (sun != null) bridge.sunObject = sun.transform;
        }
        foreach (Light light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (light.type == LightType.Directional) { bridge.sunDirectionalLight = light; break; }
        EOSATDashboardBuilder dashboard = go.GetComponent<EOSATDashboardBuilder>();
        if (dashboard != null) { Undo.RecordObject(dashboard, "Wire EOSAT HUD"); dashboard.officialVR = bridge; EditorUtility.SetDirty(dashboard); }
        EOSATInterfaceExtension ext = go.GetComponent<EOSATInterfaceExtension>();
        if (ext != null) { Undo.RecordObject(ext, "Wire EOSAT UI"); ext.officialVR = bridge; EditorUtility.SetDirty(ext); }
        EOSATMissionSafetyOverlay safety = go.GetComponent<EOSATMissionSafetyOverlay>();
        if (safety != null) { Undo.RecordObject(safety, "Wire EOSAT warnings"); safety.officialVR = bridge; EditorUtility.SetDirty(safety); }
        foreach (FourViewCameraController camera in Object.FindObjectsByType<FourViewCameraController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Undo.RecordObject(camera, "Wire EOSAT cameras");
            camera.officialVR = bridge;
            EditorUtility.SetDirty(camera);
        }
        EditorUtility.SetDirty(bridge);
        EditorSceneManager.MarkSceneDirty(go.scene);
        Selection.activeGameObject = go;
        EditorUtility.DisplayDialog("EOSAT client interface", "Mode: " + chosen + "\n\nSave scene (Ctrl+S). Old scripts and their .meta references were retained.\n\nOfficial live mode requires the client's smo-vr/1 stub or simulator on TCP 8100, NOT the old telemetry_streamer.py.", "OK");
    }
}
#endif
