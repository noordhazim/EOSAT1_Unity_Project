using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(2500)]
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
    private readonly List<Vector2> coordinates = new List<Vector2>();
    private EOSATUnifiedReplay replay;
    private double lastMET = double.NaN;
    private float nextRefresh;
    private Rect lastBounds;
    private bool replayMode;

    protected override void OnEnable()
    {
        base.OnEnable();
        lastMET = double.NaN;
        nextRefresh = 0f;
    }

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    private void LateUpdate()
    {
        if (replay == null || !replay.isActiveAndEnabled)
            replay = FindFirstObjectByType<EOSATUnifiedReplay>();
        if (replay != null && replay.HasFrame)
        {
            Rect mapBounds = rectTransform.rect;
            if (mapBounds.width <= .1f || mapBounds.height <= .1f) return;
            // The uploaded scene places both marker and trail under FlightPathCard.
            // Match the binder's equirectangular projection, including longitude wrap.
            Vector2 current = MapPoint(new Vector2(replay.Longitude, replay.Latitude), mapBounds);
            if (marker != null)
                marker.position = rectTransform.TransformPoint(new Vector3(current.x, current.y, 0f));
            double met = replay.CurrentMET;
            bool rewind = double.IsNaN(lastMET) || met < lastMET;
            if (replayMode && !rewind && mapBounds == lastBounds &&
                (met == lastMET || Time.unscaledTime < nextRefresh)) return;
            if (!replay.TryGetGroundTrack(coordinates)) return;
            replayMode = true;
            lastMET = met;
            lastBounds = mapBounds;
            nextRefresh = Time.unscaledTime + .08f;
            points.Clear();
            int capacity = Mathf.Clamp(maxPoints, 2, 2000);
            int first = Mathf.Max(0, coordinates.Count - capacity);
            for (int i = first; i < coordinates.Count; i++)
            {
                Vector2 mapped = MapPoint(coordinates[i], mapBounds);
                if (points.Count == 0 || i == coordinates.Count - 1 ||
                    Vector2.Distance(points[points.Count - 1], mapped) >= minPointSpacing)
                    points.Add(mapped);
            }
            SetVerticesDirty();
            return;
        }
        if (replayMode) { replayMode = false; points.Clear(); SetVerticesDirty(); }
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

    private static Vector2 MapPoint(Vector2 lonLat, Rect bounds)
    {
        float u = Mathf.Repeat((lonLat.x + 180f) / 360f, 1f);
        float v = Mathf.Clamp01((lonLat.y + 90f) / 180f);
        return new Vector2(bounds.xMin + bounds.width * u, bounds.yMin + bounds.height * v);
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
            if (vh.currentVertCount >= 65000) break;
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

            while (cursor < segmentLength && vh.currentVertCount < 65000)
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