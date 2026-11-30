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
            // Original panel is 372 x 660. Use its spare width and bottom room.
            float width = Mathf.Min(340f, page.rect.width - 24f);
            if (width < 280f) continue;
            foreach (RectTransform card in new[] { mode, orbit, flight })
                card.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            RectTransform status = mode.Find("Text (TMP)") as RectTransform;
            RectTransform feed = mode.Find("CSVReplayButton") as RectTransform;
            RectTransform orbitLabel = orbit.Find("Text (TMP)") as RectTransform;
            RectTransform flightLabel = flight.Find("Text (TMP)") as RectTransform;
            ResizeLabel(status, width - 24f, 32f, 18f);
            if (feed != null) feed.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width - 24f);
            ResizeLabel(orbitLabel, width - 24f, orbit.rect.height - 24f, 22f);
            float available = page.rect.height + flight.anchoredPosition.y - 16f;
            float height = Mathf.Max(flight.rect.height, available);
            flight.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            ResizeLabel(flightLabel, width - 24f, height - 24f, 20f);
            adjustedTelemetry.Add(page);
        }
    }

    private static void ResizeLabel(RectTransform rect, float width, float height, float size)
    {
        if (rect == null) return;
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        TMP_Text text = rect.GetComponent<TMP_Text>();
        if (text != null) FitSpecific(text, size, false, Vector4.zero);
    }

    private static void FitSpecific(TMP_Text text, float size, bool singleLine, Vector4 margin)
    {
        text.margin = margin;
        text.fontSize = size;
        text.fontSizeMin = Mathf.Max(7f, size * .55f);
        text.fontSizeMax = size;
        text.enableAutoSizing = true;
        text.textWrappingMode = singleLine ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Ellipsis;
        handledTMP.Add(text);
    }

    private static bool ApplyTargeted(TMP_Text text)
    {
        Transform parent = text.transform.parent;
        if (parent == null) return false;
        string name = parent.name;
        if (name == "PayloadButton" || name == "SolarPanelsButton")
        {
            FitSpecific(text, 20f, true, new Vector4(7f, 2f, 7f, 2f));
            return true;
        }
        if (name == "TabDashboard" || name == "TabSatellite" || name == "TabTelemetry" || name == "TabSettings")
        {
            FitSpecific(text, 16f, true, new Vector4(3f, 2f, 3f, 2f));
            return true;
        }
        if (name == "OrbitDataCard" || name == "FlightStateCard" || name == "TelemetryModeCard")
        {
            FitSpecific(text, name == "OrbitDataCard" ? 22f : name == "FlightStateCard" ? 20f : 18f, false, Vector4.zero);
            return true;
        }
        if (name.StartsWith("Vector group - "))
        {
            if (text.name.StartsWith("Text - "))
            {
                float rowWidth = ((RectTransform)parent).rect.width;
                // Leave at least 122 units for the coloured axis/direction keys.
                text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    Mathf.Clamp(rowWidth - 140f, 90f, 160f));
                FitSpecific(text, 13.5f, true, Vector4.zero);
                return true;
            }
            if (text.name.StartsWith("Key - "))
            {
                bool word = text.text == "Earth" || text.text == "Sun";
                text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    text.text == "Earth" ? 47f : text.text == "Sun" ? 32f : 19f);
                FitSpecific(text, word ? 14.5f : 16f, true, Vector4.zero);
                return true;
            }
        }
        if (name == "EOSAT_VectorKey (Dashboard runtime)" && text.text == "VECTOR KEY")
        {
            FitSpecific(text, 18f, true, Vector4.zero);
            return true;
        }
        return false;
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
        if (ApplyTargeted(text)) return;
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
