using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public class FlightPathTrail : MaskableGraphic
{
    [SerializeField] private RectTransform marker;
    [SerializeField] private float thickness = 3f;
    [SerializeField] private float minPointSpacing = 1.5f;
    [SerializeField] private int maxPoints = 2000;
    [SerializeField] private float dashLength = 8f;
    [SerializeField] private float gapLength = 5f;
    [SerializeField] private Color trailColor = new Color(0f, 0.9f, 1f, 0.95f);

    private readonly List<Vector2> points = new List<Vector2>();

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    private void LateUpdate()
    {
        if (marker == null) return;

        Vector3 local = rectTransform.InverseTransformPoint(marker.position);
        Rect bounds = rectTransform.rect;

        Vector2 point = new Vector2(
            Mathf.Clamp(local.x, bounds.xMin, bounds.xMax),
            Mathf.Clamp(local.y, bounds.yMin, bounds.yMax)
        );

        if (points.Count > 0 &&
            Vector2.Distance(points[points.Count - 1], point) < minPointSpacing)
            return;

        points.Add(point);

        if (points.Count > maxPoints)
            points.RemoveAt(0);

        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        if (points.Count < 2) return;

        Rect bounds = rectTransform.rect;
        float dash = Mathf.Max(0.1f, dashLength);
        float gap = Mathf.Max(0.1f, gapLength);
        float period = dash + gap;
        float distanceAlongPath = 0f;

        for (int i = 1; i < points.Count; i++)
        {
            Vector2 a = points[i - 1];
            Vector2 b = points[i];

            // Break the line at the map's left/right longitude boundary.
            if (Mathf.Abs(b.x - a.x) > bounds.width * 0.5f)
            {
                distanceAlongPath = 0f;
                continue;
            }

            Vector2 delta = b - a;
            float segmentLength = delta.magnitude;
            if (segmentLength < 0.01f) continue;

            Vector2 direction = delta / segmentLength;
            float cursor = 0f;

            while (cursor < segmentLength)
            {
                float phase = (distanceAlongPath + cursor) % period;

                if (phase < dash)
                {
                    float drawLength = Mathf.Min(dash - phase, segmentLength - cursor);
                    if (drawLength > 0.01f)
                    {
                        Vector2 start = a + direction * cursor;
                        Vector2 end = start + direction * drawLength;
                        AddDash(vh, start, end);
                    }
                    cursor += Mathf.Max(drawLength, 0.01f);
                }
                else
                {
                    cursor += Mathf.Max(period - phase, 0.01f);
                }
            }

            distanceAlongPath += segmentLength;
        }
    }

    private void AddDash(VertexHelper vh, Vector2 start, Vector2 end)
    {
        Vector2 direction = (end - start).normalized;
        Vector2 offset = new Vector2(-direction.y, direction.x) * (thickness * 0.5f);

        UIVertex v0 = MakeVertex(start - offset);
        UIVertex v1 = MakeVertex(start + offset);
        UIVertex v2 = MakeVertex(end + offset);
        UIVertex v3 = MakeVertex(end - offset);

        vh.AddUIVertexQuad(new[] { v0, v1, v2, v3 });
    }

    private UIVertex MakeVertex(Vector2 position)
    {
        UIVertex vertex = UIVertex.simpleVert;
        vertex.position = new Vector3(position.x, position.y, 0f);
        vertex.color = trailColor;
        return vertex;
    }
}