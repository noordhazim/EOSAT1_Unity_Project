using UnityEngine;
using UnityEngine.UI;

// Add only an application-close control to the existing EOSAT HUD.
// Reuses the current canvas, EventSystem, raycasters and foreground materials.
[DisallowMultipleComponent]
[DefaultExecutionOrder(30050)]
public sealed class EOSATExitButton : MonoBehaviour
{
    private const string ButtonName = "EOSAT Exit Application (runtime)";
    private const string BarPath = "EOSAT Top + Playback ONLY (Generated)/TOP TELEMETRY BAR";
    private float nextScan;
    private bool quitting;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<EOSATExitButton>() != null) return;
        GameObject host = new GameObject("EOSAT Application Exit (runtime)");
        DontDestroyOnLoad(host);
        host.AddComponent<EOSATExitButton>();
    }

    private void LateUpdate()
    {
        if (quitting || Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + .5f;
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (canvas == null || (canvas.name != "SatelliteUI" && canvas.name != "SatelliteUI_VR")) continue;
            RectTransform bar = canvas.transform.Find(BarPath) as RectTransform;
            if (bar == null || bar.Find(ButtonName) != null) continue;
            AddExit(bar);
        }
    }

    private void AddExit(RectTransform bar)
    {
        // Reserve the rightmost 58 UI units. No other telemetry label moves.
        RectTransform source = bar.Find("Source") as RectTransform;
        if (source != null)
        {
            Vector2 max = source.offsetMax;
            max.x = Mathf.Min(max.x, -58f);
            source.offsetMax = max;
        }

        GameObject go = new GameObject(ButtonName, typeof(RectTransform), typeof(Image), typeof(Button));
        go.layer = bar.gameObject.layer;
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(bar, false);
        rect.anchorMin = rect.anchorMax = new Vector2(1f, .5f);
        rect.pivot = new Vector2(1f, .5f);
        rect.anchoredPosition = new Vector2(-7f, 0f);
        rect.sizeDelta = new Vector2(43f, 40f);
        rect.SetAsLastSibling();

        Image background = go.GetComponent<Image>();
        background.color = Color.white;
        background.raycastTarget = true;
        Button button = go.GetComponent<Button>();
        button.targetGraphic = background;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(.48f, .10f, .15f, 1f);
        colors.highlightedColor = new Color(.72f, .17f, .22f, 1f);
        colors.pressedColor = new Color(.87f, .25f, .30f, 1f);
        colors.selectedColor = colors.normalColor;
        colors.disabledColor = new Color(.25f, .14f, .17f, 1f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = .08f;
        button.colors = colors;
        // Draw the X with UI geometry so no font fitting or missing glyph can affect it.
        AddStroke(rect, 45f);
        AddStroke(rect, -45f);
        button.onClick.AddListener(ExitApplication);
    }

    private static void AddStroke(RectTransform parent, float angle)
    {
        GameObject go = new GameObject("Close icon stroke", typeof(RectTransform), typeof(Image));
        go.layer = parent.gameObject.layer;
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(23f, 3f);
        rect.localRotation = Quaternion.Euler(0f, 0f, angle);
        Image stroke = go.GetComponent<Image>();
        stroke.color = Color.white;
        stroke.raycastTarget = false;
    }

    private void ExitApplication()
    {
        if (quitting) return;
        quitting = true;
        Debug.Log("EOSAT: operator requested application exit.");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit(0);
#endif
    }
}
