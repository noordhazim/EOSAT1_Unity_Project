using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Fit labels to their existing RectTransforms; never move or resize the HUD.
// Native text fitting handles changing telemetry, button labels and status values.
[DisallowMultipleComponent]
[DefaultExecutionOrder(32500)]
public sealed class EOSATLabelFit : MonoBehaviour
{
    private static readonly HashSet<TMP_Text> handledTMP = new HashSet<TMP_Text>();
    private static readonly HashSet<Text> handledLegacy = new HashSet<Text>();
    private float nextScan;
    private readonly HashSet<RectTransform> adjustedTelemetry = new HashSet<RectTransform>();

    private static bool InTelemetry(Transform item)
    {
        for (Transform t = item; t != null; t = t.parent)
            if (t.name == "TelemetryContent") return true;
        return false;
    }

    private void FitTelemetryCards(Canvas canvas)
    {
        foreach (RectTransform page in canvas.GetComponentsInChildren<RectTransform>(false))
        {
            if (page.name != "TelemetryContent" || adjustedTelemetry.Contains(page) || page.rect.height < 500f) continue;
            RectTransform mode = page.Find("TelemetryModeCard") as RectTransform;
            RectTransform orbit = page.Find("OrbitDataCard") as RectTransform;
            RectTransform flight = page.Find("FlightStateCard") as RectTransform;
            if (mode == null || orbit == null || flight == null) continue;
            // The supplied scene uses top-anchored cards, with spare room below
            // the last card. Keep the original x positions, width and spacing.
            RectTransform status = mode.Find("Text (TMP)") as RectTransform;
            RectTransform feed = mode.Find("CSVReplayButton") as RectTransform;
            RectTransform orbitLabel = orbit.Find("Text (TMP)") as RectTransform;
            RectTransform flightLabel = flight.Find("Text (TMP)") as RectTransform;
            if (status != null) status.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 32f);
            if (feed != null) feed.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                Mathf.Max(feed.rect.width, mode.rect.width - 24f));
            if (orbitLabel != null) orbitLabel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(orbitLabel.rect.height, orbit.rect.height - 24f));
            // Fit the last card to the existing menu; leave a bottom margin.
            float available = page.rect.height + flight.anchoredPosition.y - 16f;
            float height = Mathf.Max(flight.rect.height, Mathf.Min(280f, available));
            flight.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            if (flightLabel != null) flightLabel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height - 24f);
            adjustedTelemetry.Add(page);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        handledTMP.Clear();
        handledLegacy.Clear();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<EOSATLabelFit>() != null) return;
        GameObject host = new GameObject("EOSAT Text Bounds (runtime)");
        DontDestroyOnLoad(host);
        host.AddComponent<EOSATLabelFit>();
    }

    private static bool IsHud(Canvas canvas)
    {
        return canvas != null && (canvas.name == "SatelliteUI" || canvas.name == "SatelliteUI_VR");
    }

    private static bool Bounded(RectTransform rect)
    {
        return rect != null && rect.rect.width > 1f && rect.rect.height > 1f;
    }

    private static bool OrdinaryLabel(TMP_Text text)
    {
        // Don't change special scrolling, linked, masked or paginated text.
        return text is TextMeshProUGUI &&
            (text.overflowMode == TextOverflowModes.Overflow ||
             text.overflowMode == TextOverflowModes.Truncate ||
             text.overflowMode == TextOverflowModes.Ellipsis);
    }

    public static void ApplyTMP(TMP_Text text, float requested, float limit, float originalMin)
    {
        if (text == null) return;
        if (InTelemetry(text.transform))
        {
            requested *= 1.25f;
            limit *= 1.25f;
            originalMin *= 1.25f;
            text.textWrappingMode = TextWrappingModes.Normal;
        }
        text.fontSize = requested;
        if (!OrdinaryLabel(text)) return;
        limit = Mathf.Max(1f, limit);
        // Keep the original maximum. Allow the native TMP solver to reduce
        // only when necessary, down to 55%, with a small readable floor.
        float floor = Mathf.Min(limit, Mathf.Max(7f, limit * .55f));
        text.fontSizeMin = Mathf.Clamp(Mathf.Min(originalMin, floor), 1f, limit);
        text.fontSizeMax = limit;
        text.enableAutoSizing = true;
        // If even the minimum cannot fit, indicate omitted text rather than
        // painting outside its card. Do not change wrapping or alignment.
        text.overflowMode = TextOverflowModes.Ellipsis;
        handledTMP.Add(text);
    }

    public static void ApplyLegacy(Text text, int requested)
    {
        if (text == null) return;
        requested = Mathf.Max(1, requested);
        text.fontSize = requested;
        text.resizeTextMinSize = Mathf.Min(requested, Mathf.Max(7, Mathf.FloorToInt(requested * .55f)));
        text.resizeTextMaxSize = requested;
        text.resizeTextForBestFit = true;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        handledLegacy.Add(text);
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + .5f;
        handledTMP.RemoveWhere(t => t == null);
        handledLegacy.RemoveWhere(t => t == null);
        adjustedTelemetry.RemoveWhere(t => t == null);
        // Initial scan happens after the Settings Start methods. Later scans
        // pick up runtime-generated panels, alerts and VR canvas clones.
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!IsHud(canvas)) continue;
            FitTelemetryCards(canvas);
            foreach (TextMeshProUGUI text in canvas.GetComponentsInChildren<TextMeshProUGUI>(false))
            {
                if (!OrdinaryLabel(text) || handledTMP.Contains(text) || text.font == null ||
                    text.fontSize <= 0f || !Bounded(text.rectTransform)) continue;
                float size = text.fontSize;
                float maximum = text.enableAutoSizing ? text.fontSizeMax : size;
                float minimum = text.enableAutoSizing ? text.fontSizeMin : size;
                ApplyTMP(text, size, maximum, minimum);
            }
            foreach (Text text in canvas.GetComponentsInChildren<Text>(false))
            {
                if (text == null || handledLegacy.Contains(text) || text.font == null ||
                    text.fontSize <= 0 || !Bounded(text.rectTransform)) continue;
                int limit = text.resizeTextForBestFit ? text.resizeTextMaxSize : text.fontSize;
                ApplyLegacy(text, limit);
            }
        }
    }
}
