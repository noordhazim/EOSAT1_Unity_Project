using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

// Draws the recorded ECI orbit from the same CSV used by telemetry_streamer.py.
// Add to an ACTIVE, empty GameObject. Leave the previous OrbitPath disabled.
public class TelemetryOrbitPath : MonoBehaviour
{
    [Header("References")]
    public Transform earth;

    [Header("CSV")]
    public string csvFileName = "sample_vr_frames.csv";

    [Header("Appearance")]
    public Color pathColor = new Color(0f, 0.9f, 1f, 1f);
    [Min(0.001f)] public float lineWidth = 0.035f;
    [Min(2)] public int pointsPerDash = 7;
    [Min(1)] public int pointsPerGap = 4;

    private readonly List<GameObject> dashObjects = new List<GameObject>();
    private Material lineMaterial;

    private void Start()
    {
        DrawOrbit();
    }

    private void DrawOrbit()
    {
        if (earth == null)
        {
            Debug.LogError("TelemetryOrbitPath: Assign Earth in the Inspector.", this);
            return;
        }

        string filePath = Path.Combine(Application.streamingAssetsPath, csvFileName);
        if (!File.Exists(filePath))
        {
            Debug.LogError("TelemetryOrbitPath: CSV not found at " + filePath, this);
            return;
        }

        string[] lines = File.ReadAllLines(filePath);
        if (lines.Length < 3)
        {
            Debug.LogError("TelemetryOrbitPath: CSV has no trajectory data.", this);
            return;
        }

        string[] headers = lines[0].TrimStart('\uFEFF').Split(',');
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < headers.Length; i++)
            indices[headers[i].Trim()] = i;

        string[] columns = {
            "orbit_pos_eci_km_x", "orbit_pos_eci_km_y",
            "orbit_pos_eci_km_z", "earth_radius_km"
        };
        foreach (string column in columns)
        {
            if (!indices.ContainsKey(column))
            {
                Debug.LogError("TelemetryOrbitPath: Missing CSV column: " + column, this);
                return;
            }
        }

        var positions = new List<Vector3>();
        float earthRadiusInUnity = earth.lossyScale.x * 0.5f; // Unity sphere mesh radius is 0.5

        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            string[] cells = lines[i].Split(',');
            try
            {
                float x = Read(cells, indices["orbit_pos_eci_km_x"]);
                float y = Read(cells, indices["orbit_pos_eci_km_y"]);
                float z = Read(cells, indices["orbit_pos_eci_km_z"]);
                float earthRadiusKm = Read(cells, indices["earth_radius_km"]);
                if (earthRadiusKm <= 0f) continue;

                float scale = earthRadiusInUnity / earthRadiusKm;
                // Same ECI -> Unity axis mapping as telemetry_streamer.py
                positions.Add(earth.position + new Vector3(x, z, y) * scale);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"TelemetryOrbitPath: Skipping CSV row {i + 1}: {ex.Message}");
            }
        }

        if (positions.Count < 2)
        {
            Debug.LogError("TelemetryOrbitPath: Not enough valid positions.", this);
            return;
        }

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            Debug.LogError("TelemetryOrbitPath: Could not find a supported line shader.", this);
            return;
        }
        lineMaterial = new Material(shader);
        lineMaterial.name = "Telemetry Orbit Line (Runtime)";

        int stride = pointsPerDash + pointsPerGap;
        for (int start = 0; start < positions.Count - 1; start += stride)
        {
            int end = Mathf.Min(start + pointsPerDash, positions.Count - 1);
            if (end <= start) continue;

            GameObject dash = new GameObject("OrbitDash_" + start);
            dash.transform.SetParent(transform, false);
            dashObjects.Add(dash);

            LineRenderer line = dash.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.alignment = LineAlignment.View;
            line.sharedMaterial = lineMaterial;
            line.startColor = pathColor;
            line.endColor = pathColor;
            line.startWidth = lineWidth;
            line.endWidth = lineWidth;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.positionCount = end - start + 1;
            for (int p = start; p <= end; p++)
                line.SetPosition(p - start, positions[p]);
        }

        Debug.Log($"TelemetryOrbitPath: Drew {dashObjects.Count} dashed segments from {positions.Count} CSV positions.", this);
    }

    private static float Read(string[] cells, int index)
    {
        return float.Parse(cells[index], CultureInfo.InvariantCulture);
    }

    private void OnDestroy()
    {
        if (lineMaterial != null) Destroy(lineMaterial);
    }
}
