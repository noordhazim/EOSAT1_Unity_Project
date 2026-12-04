using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

// Uses the same XR UI input module and raycaster as the working speed buttons.
// No extra EventSystem, physics collider or controller action is created.
public sealed class EOSATPlaybackTimeline : Slider, IEndDragHandler
{
    public Action ScrubStarted;
    public Action ScrubEnded;
    public bool IsScrubbing { get; private set; }
    private int ownerPointer;

    public override void OnInitializePotentialDrag(PointerEventData data)
    {
        // Start drag on the first movement, including small controller movements.
        data.useDragThreshold = false;
    }

    public override void OnPointerDown(PointerEventData data)
    {
        if (!IsActive() || !IsInteractable() || IsScrubbing || data.button != PointerEventData.InputButton.Left) return;
        if (!TryGetFraction(data, out float fraction)) return;
        ownerPointer = data.pointerId;
        IsScrubbing = true;
        ScrubStarted?.Invoke();
        // If the clock was between UI refreshes, seek even on the same shown value.
        if (value == fraction) onValueChanged.Invoke(fraction);
        else value = fraction;
    }

    public override void OnDrag(PointerEventData data)
    {
        if (!IsScrubbing || data.pointerId != ownerPointer || !IsActive() || !IsInteractable()) return;
        if (TryGetFraction(data, out float fraction)) value = fraction;
    }

    public override void OnPointerUp(PointerEventData data)
    {
        if (!IsScrubbing || data.pointerId != ownerPointer) return;
        if (IsActive() && IsInteractable() && TryGetFraction(data, out float fraction)) value = fraction;
        CancelScrub();
    }

    public void OnEndDrag(PointerEventData data)
    {
        if (IsScrubbing && data.pointerId == ownerPointer) CancelScrub();
    }

    public void CancelScrub()
    {
        if (!IsScrubbing) return;
        IsScrubbing = false;
        ScrubEnded?.Invoke();
    }

    protected override void OnDisable()
    {
        CancelScrub();
        base.OnDisable();
    }

    // Do not let thumbstick UI navigation accidentally change the mission time.
    public override void OnMove(AxisEventData data) { }

    private bool TryGetFraction(PointerEventData data, out float fraction)
    {
        fraction = 0f;
        RectTransform area = transform as RectTransform;
        if (area == null || area.rect.width <= .001f) return false;
        Vector2 local;
        if (data is TrackedDeviceEventData tracked)
        {
            // Convert the actual XR ray hit to the timeline's local coordinates.
            // While dragging beyond the track, intersect the ray with its plane
            // and clamp the horizontal coordinate to the beginning or end.
            var hit = data.pointerCurrentRaycast;
            if (hit.gameObject != null && (hit.gameObject == gameObject || hit.gameObject.transform.IsChildOf(transform)))
            {
                Vector3 point = area.InverseTransformPoint(hit.worldPosition);
                local = new Vector2(point.x, point.y);
            }
            else
            {
                var points = tracked.rayPoints;
                if (points == null || points.Count < 2) return false;
                bool found = false;
                local = Vector2.zero;
                for (int i = 1; i < points.Count; i++)
                {
                    Vector3 a = area.InverseTransformPoint(points[i - 1]);
                    Vector3 b = area.InverseTransformPoint(points[i]);
                    float dz = b.z - a.z;
                    if (Mathf.Abs(dz) < .00001f) continue;
                    float t = -a.z / dz;
                    if (t < 0f || t > 1f) continue;
                    Vector3 p = Vector3.LerpUnclamped(a, b, t);
                    local = new Vector2(p.x, p.y);
                    found = true;
                    break;
                }
                if (!found) return false;
            }
        }
        else
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, data.position,
                data.pressEventCamera != null ? data.pressEventCamera : data.enterEventCamera, out local)) return false;
        }
        if (float.IsNaN(local.x) || float.IsInfinity(local.x)) return false;
        fraction = Mathf.InverseLerp(area.rect.xMin, area.rect.xMax, local.x);
        return true;
    }
}
