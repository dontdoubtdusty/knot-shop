using System.Numerics;
using ImGuiNET;
using Raylib_cs;

// The Dusk colors (same as Kettle) and the style applied to every ImGui widget.
public static class Theme
{
    public static readonly Vector4 Bg = Hex("2d3640"), Pn = Hex("343f4a"), Pn2 = Hex("3d4a57"), Ln = Hex("4a5866"),
        Tx = Hex("e4e9ee"), Mut = Hex("a3b0bd"), Acc = Hex("7cc4e8"), Hot = Hex("ff9d8d"), Ok = Hex("82dcb2"),
        Warn = Hex("f0cd7a"), Duel = Hex("c3a8f5");

    // The star map look: near-black space, translucent dark panels with teal edges, amber titles.
    public static readonly Vector4 Space = Hex("070b12"), Panel = new(0.05f, 0.08f, 0.10f, 0.93f), Edge = Hex("3fae9a"),
        Strip = Hex("163a36"), Gold = Hex("e8c26a");

    public static Vector4 Hex(string rgb)
    {
        int v = Convert.ToInt32(rgb, 16);
        return new Vector4(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
    }

    public static Vector4 WithAlpha(Vector4 c, float a) => new(c.X, c.Y, c.Z, a);
    public static Vector4 Mix(Vector4 a, Vector4 b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, 1f);
    public static uint U(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);
    public static Color Ray(Vector4 c) => new((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), (byte)255);

    // Colors and shapes for every ImGui widget.
    public static void Apply()
    {
        ImGuiStylePtr s = ImGui.GetStyle();
        s.WindowRounding = 0f; s.ChildRounding = 6f; s.FrameRounding = 4f; s.ScrollbarRounding = 6f;
        s.WindowBorderSize = 0f; s.ChildBorderSize = 0f; s.FrameBorderSize = 1f;
        s.WindowPadding = new Vector2(14, 12); s.FramePadding = new Vector2(10, 5); s.ItemSpacing = new Vector2(8, 6);
        s.ScrollbarSize = 11f;
        Vector4 hover = Mix(Pn2, Tx, 0.08f), pressed = Mix(Pn2, Tx, 0.16f);
        var c = s.Colors;
        c[(int)ImGuiCol.Text] = Tx;
        c[(int)ImGuiCol.TextDisabled] = Mut;
        c[(int)ImGuiCol.WindowBg] = Bg;
        c[(int)ImGuiCol.ChildBg] = new Vector4(0, 0, 0, 0);
        c[(int)ImGuiCol.PopupBg] = Pn;
        c[(int)ImGuiCol.Border] = Ln;
        c[(int)ImGuiCol.FrameBg] = Pn2;
        c[(int)ImGuiCol.FrameBgHovered] = hover;
        c[(int)ImGuiCol.FrameBgActive] = hover;
        c[(int)ImGuiCol.Button] = Pn2;
        c[(int)ImGuiCol.ButtonHovered] = hover;
        c[(int)ImGuiCol.ButtonActive] = pressed;
        c[(int)ImGuiCol.Header] = Pn2;
        c[(int)ImGuiCol.HeaderHovered] = hover;
        c[(int)ImGuiCol.HeaderActive] = pressed;
        c[(int)ImGuiCol.CheckMark] = Acc;
        c[(int)ImGuiCol.ScrollbarBg] = new Vector4(0, 0, 0, 0);
        c[(int)ImGuiCol.ScrollbarGrab] = Ln;
        c[(int)ImGuiCol.ScrollbarGrabHovered] = Mut;
        c[(int)ImGuiCol.ScrollbarGrabActive] = Mut;
        c[(int)ImGuiCol.Separator] = Ln;
        c[(int)ImGuiCol.TextSelectedBg] = WithAlpha(Acc, 0.35f);
    }
}

// Quicksand for reading text, Chakra Petch for labels, chips and headings.
public static class Fonts
{
    public static ImFontPtr Body, Label, Title;

    // Latin with accents plus general punctuation (curly quotes, dashes, ellipses) and arrows. Pinned for the
    // app's lifetime because ImGui keeps the pointer.
    private static readonly ushort[] RangeData = { 0x0020, 0x017F, 0x2000, 0x206F, 0x2190, 0x21FF, 0 };
    private static System.Runtime.InteropServices.GCHandle ranges;

    // Passed to Birb Engine's ImGuiHost.Setup, which runs it while the font atlas is open. The first font added becomes the default.
    public static void Load()
    {
        ranges = System.Runtime.InteropServices.GCHandle.Alloc(RangeData, System.Runtime.InteropServices.GCHandleType.Pinned);
        IntPtr r = ranges.AddrOfPinnedObject();
        ImGuiIOPtr io = ImGui.GetIO();
        Body = io.Fonts.AddFontFromFileTTF(PathTo("fonts/Quicksand-SemiBold.ttf"), 18f, default, r);
        Label = io.Fonts.AddFontFromFileTTF(PathTo("fonts/ChakraPetch-Medium.ttf"), 15f, default, r);
        Title = io.Fonts.AddFontFromFileTTF(PathTo("fonts/ChakraPetch-Medium.ttf"), 22f, default, r);
    }

    private static string PathTo(string relative) => BirbEngine.Paths.Resource(relative);
}
