
using UnityEngine;

public class OrbitPath : MonoBehaviour
{
    public Transform earth;
    public float orbitRadius = 6.25f;
    public int dashCount = 60;
    public float dashLength = 0.55f;
    public float lineWidth = 0.035f;

    void Start()
    {
        if (earth == null) return;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return;

        Material cyanMaterial = new Material(shader);
        cyanMaterial.SetColor("_BaseColor", Color.cyan);

        for (int i = 0; i < dashCount; i++)
        {
            GameObject dash = new GameObject("Dash_" + i);
            dash.transform.SetParent(transform);

            LineRenderer line = dash.AddComponent<LineRenderer>();
            line.sharedMaterial = cyanMaterial;
            line.useWorldSpace = true;
            line.startWidth = lineWidth;
            line.endWidth = lineWidth;
            line.positionCount = 4;
            line.numCapVertices = 2;

            for (int j = 0; j < 4; j++)
            {
                float angle = 2f * Mathf.PI *
                    (i + dashLength * j / 3f) / dashCount;

                Vector3 position = earth.position +
                    new Vector3(
                        Mathf.Cos(angle) * orbitRadius,
                        0,
                        Mathf.Sin(angle) * orbitRadius
                    );

                line.SetPosition(j, position);
            }
        }
    }
}
