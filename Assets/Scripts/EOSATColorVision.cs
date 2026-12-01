using UnityEngine;

// Shared semantic palette. No camera filters, shader swaps or scene changes.
public static class EOSATColorVision
{
    private const string Preference = "EOSAT.ColorVisionMode.v1";
    private static int mode = -1;
    private static readonly string[] Names = { "Default", "Protanopia", "Deuteranopia", "Tritanopia" };
    // Five colors: X, Y, Z, Earth direction, Sun direction. Proposed palettes,
    // not a medical correction or certification of accessibility.
    private static readonly Color[][] Palettes = {
        new[] { new Color(.90f,.49f,.47f), new Color(.47f,.78f,.57f), new Color(.47f,.66f,.90f), new Color(.48f,.82f,.84f), new Color(.98f,.72f,.38f) },
        new[] { Hex("F4B347"), Hex("55D5E5"), Hex("B8A1FF"), Hex("F4F4F4"), Hex("FFDF86") },
        new[] { Hex("EDA43C"), Hex("53D8E8"), Hex("B8A1FF"), Hex("F4F4F4"), Hex("FFE49A") },
        new[] { Hex("F48791"), Hex("56D8B4"), Hex("F3E1B8"), Hex("74BDE5"), Hex("F7F7F7") }
    };
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearCache() { mode = -1; }
    public static int Mode { get { if (mode < 0) mode = Mathf.Clamp(PlayerPrefs.GetInt(Preference, 0), 0, Names.Length - 1); return mode; } }
    public static string Name => Names[Mode];
    public static bool Enabled => Mode != 0;
    public static void SetMode(int value)
    {
        value = Mathf.Clamp(value, 0, Names.Length - 1);
        if (value == Mode) return;
        mode = value;
        PlayerPrefs.SetInt(Preference, mode);
        PlayerPrefs.Save();
    }
    public static void Next() { SetMode((Mode + 1) % Names.Length); }
    public static Color Vector(int i) => Palettes[Mode][Mathf.Clamp(i, 0, 4)];
    public static Color Positive(Color original) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex("70E5BD") : Hex("78DDF5"), original.a);
    public static Color Caution(Color original) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex("FFC2CB") : Hex("FFD078"), original.a);
    public static Color Selection(Color original) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex("20594E") : Hex("244E79"), original.a);
    public static Color Outline(Color original) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex("9BEAD2") : Hex("B4E3FF"), original.a);
    public static Color Warning(Color original, bool bright = false) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex(bright ? "9E394B" : "722C3D") : Hex(bright ? "956014" : "694211"), original.a);
    public static Color WarningFlash(Color original) => !Enabled ? original : WithAlpha(Mode == 3 ? Hex("FF788C") : Hex("FFB641"), original.a);
    public static string RGB(Color color) => ColorUtility.ToHtmlStringRGB(color);
    private static Color WithAlpha(Color c, float a) { c.a = a; return c; }
    private static Color Hex(string value) { ColorUtility.TryParseHtmlString("#" + value, out Color c); return c; }
}
