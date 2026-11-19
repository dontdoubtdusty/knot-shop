using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using Raylib_cs;

// The map: every folder is a star system, every file-map section a territory with a border, the shared notes
// (GitHub root) a home star in the middle. Handles the layout, the camera (drag to pan, wheel to zoom),
// clicking stars, the space background and drawing it all behind the panels.
public sealed class StarMap
{
    public sealed class Star
    {
        public Project P = null!;
        public Vector2 Pos;
        public int Cluster = -1;      // index into territories; -1 for home
    }

    private sealed class Territory
    {
        public string Name = "";
        public Vector2 Center;
        public float Radius;
        public Vector4 Tint;
        public List<Star> Stars = new();
        public Vector2[] Hull = Array.Empty<Vector2>();
    }

    private static readonly Vector4[] Tints =
        { Theme.Hex("3fae9a"), Theme.Hex("9a7ad8"), Theme.Hex("d89a4a"), Theme.Hex("5a9ad8"), Theme.Hex("d8607a"), Theme.Hex("7ac85a") };

    private readonly List<Star> stars = new();
    private readonly List<Territory> territories = new();
    private readonly List<(Star A, Star B, bool Long)> lanes = new();
    private string layoutKey = "";

    private Vector2 cam, camTarget;
    private float zoom = 0.6f;
    private bool gliding, fitted;
    private Vector2 pressPos, lastMouse;
    private bool pressing, dragging;
    public Star? Hovered;

    // The screen area the map should fit into (between the panels).
    public Vector4 ViewArea;

    private Texture2D nebula;
    private bool nebulaReady;
    private readonly (Vector2 Pos, float Size, float Phase, float Depth)[] dust;

    public StarMap()
    {
        var rng = new Random(7);
        dust = Enumerable.Range(0, 700).Select(_ => (new Vector2(rng.NextSingle() * 4000 - 2000, rng.NextSingle() * 3000 - 1500),
            rng.NextSingle() < 0.85f ? 1f : 2f, rng.NextSingle() * 6.28f, 0.15f + rng.NextSingle() * 0.35f)).ToArray();
    }

    public IEnumerable<Star> Stars => stars;
    public Star? Find(string name) => stars.FirstOrDefault(s => s.P.Name == name);

    // Lays the stars out again when the set of folders changes; otherwise only swaps in the new scan data,
    // so a rescan never moves anything.
    public void Load(ScanResult r)
    {
        string key = string.Join("|", r.Projects.Select(p => p.Section + "/" + p.Name).OrderBy(s => s));
        if (key == layoutKey)
        {
            foreach (var s in stars) s.P = r.Projects.First(p => p.Name == s.P.Name);
            return;
        }
        layoutKey = key;
        Layout(r);
        if (!fitted) { Fit(); cam = camTarget; fitted = true; }
    }

    // Home star at the centre, territories on a ring around it (pushed apart until none overlap),
    // stars inside each territory on a sunflower spiral, sorted by name so positions stay put.
    private void Layout(ScanResult r)
    {
        stars.Clear(); territories.Clear(); lanes.Clear();
        const float Spacing = 125f, Gap = 90f;

        Project? root = r.Projects.FirstOrDefault(p => p.IsRoot);
        Star? home = root == null ? null : new Star { P = root, Pos = Vector2.Zero };
        if (home != null) stars.Add(home);

        var groups = r.Sections.Select(s => r.Projects.Where(p => !p.IsRoot && p.Section == s).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList())
            .Where(g => g.Count > 0).ToList();
        for (int g = 0; g < groups.Count; g++)
        {
            int n = groups[g].Count;
            string section = groups[g][0].Section;
            int paren = section.IndexOf(" (", StringComparison.Ordinal);
            var t = new Territory { Name = paren > 0 ? section.Substring(0, paren) : section, Tint = Tints[g % Tints.Length], Radius = Spacing * MathF.Sqrt(n) * 0.95f + 70f };
            float angle = -MathF.PI / 2 + g * MathF.Tau / groups.Count;
            t.Center = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (t.Radius + 260f);
            territories.Add(t);
        }

        // Push overlapping territories apart, and away from the home star.
        for (int iter = 0; iter < 200; iter++)
        {
            for (int a = 0; a < territories.Count; a++)
            {
                var ta = territories[a];
                float homeMin = ta.Radius + 200f;
                if (ta.Center.Length() < homeMin) ta.Center = Vector2.Normalize(ta.Center + new Vector2(0.01f, 0.01f)) * homeMin;
                for (int b = a + 1; b < territories.Count; b++)
                {
                    var tb = territories[b];
                    Vector2 d = tb.Center - ta.Center;
                    float min = ta.Radius + tb.Radius + Gap, len = d.Length();
                    if (len >= min || len < 0.001f) continue;
                    Vector2 push = Vector2.Normalize(d) * (min - len) / 2f;
                    ta.Center -= push; tb.Center += push;
                }
            }
        }

        for (int g = 0; g < groups.Count; g++)
        {
            var t = territories[g];
            float spin = g * 1.3f;
            for (int i = 0; i < groups[g].Count; i++)
            {
                float rad = Spacing * MathF.Sqrt(i + (groups[g].Count == 1 ? 0f : 0.5f)) * 0.95f, th = i * 2.39996f + spin;
                var s = new Star { P = groups[g][i], Cluster = g, Pos = t.Center + new Vector2(MathF.Cos(th), MathF.Sin(th)) * rad };
                t.Stars.Add(s); stars.Add(s);
                // Lane to the nearest star already placed in this territory.
                Star? near = t.Stars.Take(i).OrderBy(o => Vector2.Distance(o.Pos, s.Pos)).FirstOrDefault();
                if (near != null) lanes.Add((near, s, false));
            }
            t.Hull = Hull(t.Stars.SelectMany(s => Ring(s.Pos, 78f, 16)).ToList());
            if (home != null)
            {
                Star gate = t.Stars.OrderBy(s => s.Pos.Length()).First();
                lanes.Add((home, gate, true));
            }
        }
    }

    private static IEnumerable<Vector2> Ring(Vector2 c, float r, int n) =>
        Enumerable.Range(0, n).Select(i => c + new Vector2(MathF.Cos(i * MathF.Tau / n), MathF.Sin(i * MathF.Tau / n)) * r);

    // Convex hull (Andrew's monotone chain), counter-clockwise.
    private static Vector2[] Hull(List<Vector2> pts)
    {
        pts = pts.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (pts.Count < 3) return pts.ToArray();
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var h = new List<Vector2>();
        foreach (var p in pts) { while (h.Count >= 2 && Cross(h[^2], h[^1], p) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
        int lower = h.Count + 1;
        for (int i = pts.Count - 2; i >= 0; i--) { var p = pts[i]; while (h.Count >= lower && Cross(h[^2], h[^1], p) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
        h.RemoveAt(h.Count - 1);
        return h.ToArray();
    }

    private Vector2 ViewCenter => new((ViewArea.X + ViewArea.Z) / 2f, (ViewArea.Y + ViewArea.W) / 2f);
    public Vector2 ToScreen(Vector2 w) => ViewCenter + (w - cam) * zoom;
    private Vector2 ToWorld(Vector2 s) => cam + (s - ViewCenter) / zoom;

    // Zoom and centre so every territory fits the view area.
    public void Fit()
    {
        if (stars.Count == 0) return;
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var t in territories) foreach (var p in t.Hull) { min = Vector2.Min(min, p - new Vector2(0, 40)); max = Vector2.Max(max, p); }
        foreach (var s in stars) { min = Vector2.Min(min, s.Pos - new Vector2(90)); max = Vector2.Max(max, s.Pos + new Vector2(90)); }
        float vw = ViewArea.Z - ViewArea.X, vh = ViewArea.W - ViewArea.Y;
        zoom = Math.Clamp(MathF.Min(vw / (max.X - min.X), vh / (max.Y - min.Y)), 0.2f, 2.5f);
        camTarget = (min + max) / 2f;
        gliding = true;
    }

    // Glide the camera to a star.
    public void FocusOn(Star s) { camTarget = s.Pos; gliding = true; }

    // Mouse input on the map: drag pans, wheel zooms around the cursor, a click (no drag) on a star selects it.
    // mouseFree is false while the mouse is over a panel. Returns the clicked star, if any.
    public Star? Update(float dt, bool mouseFree)
    {
        Vector2 m = Raylib.GetMousePosition();
        Star? clicked = null;
        Hovered = mouseFree && !dragging ? HitTest(m) : null;

        float wheel = Raylib.GetMouseWheelMove();
        if (mouseFree && wheel != 0)
        {
            Vector2 before = ToWorld(m);
            zoom = Math.Clamp(zoom * MathF.Pow(1.15f, wheel), 0.2f, 2.5f);
            cam += before - ToWorld(m);
            camTarget = cam; gliding = false;
        }

        bool down = Raylib.IsMouseButtonDown(MouseButton.Left) || Raylib.IsMouseButtonDown(MouseButton.Right) || Raylib.IsMouseButtonDown(MouseButton.Middle);
        if (down && !pressing && mouseFree) { pressing = true; dragging = false; pressPos = m; lastMouse = m; }
        if (pressing && down)
        {
            if (Vector2.Distance(m, pressPos) > 4f) dragging = true;
            if (dragging) { cam -= (m - lastMouse) / zoom; camTarget = cam; gliding = false; }
            lastMouse = m;
        }
        if (pressing && !down)
        {
            if (!dragging) clicked = HitTest(m);
            pressing = dragging = false;
        }

        if (gliding)
        {
            cam = Vector2.Lerp(cam, camTarget, 1f - MathF.Exp(-dt * 8f));
            if (Vector2.Distance(cam, camTarget) < 0.5f) { cam = camTarget; gliding = false; }
        }
        return clicked;
    }

    // The star under a screen point: its glow or its name label.
    private Star? HitTest(Vector2 m)
    {
        Star? best = null; float bestD = float.MaxValue;
        foreach (var s in stars)
        {
            Vector2 p = ToScreen(s.Pos);
            float d = Vector2.Distance(p, m);
            bool onLabel = zoom >= 0.35f && MathF.Abs(m.X - p.X) < 70 && m.Y > p.Y && m.Y < p.Y + 44;
            if ((d < 20f || onLabel) && d < bestD) { best = s; bestD = d; }
        }
        return best;
    }

    // Space: a near-black fill, a nebula texture drifting slowly behind, and twinkling dust at three depths.
    public void DrawBackground(float time)
    {
        if (!nebulaReady) MakeNebula();
        int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        Raylib.ClearBackground(Theme.Ray(Theme.Space));

        Vector2 off = -cam * zoom * 0.12f;
        float size = MathF.Max(w, h) * 1.6f;
        var src = new Rectangle(0, 0, nebula.Width, nebula.Height);
        var dst = new Rectangle(w / 2f + off.X - size / 2f, h / 2f + off.Y - size / 2f * 0.6f, size, size * 0.6f);
        Raylib.DrawTexturePro(nebula, src, dst, Vector2.Zero, 0f, Color.White);

        foreach (var (pos, sz, phase, depth) in dust)
        {
            Vector2 p = new Vector2(w / 2f, h / 2f) + (pos - cam * depth) * (0.5f + zoom * depth);
            p.X = ((p.X % w) + w) % w; p.Y = ((p.Y % h) + h) % h;
            float a = 0.35f + 0.35f * MathF.Sin(time * 1.3f + phase);
            Raylib.DrawRectangleV(p, new Vector2(sz), new Color((byte)200, (byte)215, (byte)255, (byte)(a * 255 * depth * 2f)));
        }
    }

    // Builds the nebula once: two layers of smooth fractal noise tinted violet and blue-teal, fading at the edges.
    private unsafe void MakeNebula()
    {
        const int W = 480, H = 288;
        IntPtr data = Marshal.AllocHGlobal(W * H * 4);
        byte* px = (byte*)data;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W, v = y / (float)H;
                float a = MathF.Pow(Fbm(u * 4f, v * 2.6f, 1), 2.2f), b = MathF.Pow(Fbm(u * 3f + 9f, v * 2f + 4f, 2), 2.4f);
                float edge = MathF.Min(MathF.Min(u, 1 - u), MathF.Min(v, 1 - v)) * 6f;
                edge = Math.Clamp(edge, 0f, 1f);
                float r = (a * 120 + b * 30) * edge, g = (a * 40 + b * 90) * edge, bl = (a * 150 + b * 120) * edge;
                int i = (y * W + x) * 4;
                px[i] = (byte)Math.Clamp(r, 0, 255); px[i + 1] = (byte)Math.Clamp(g, 0, 255); px[i + 2] = (byte)Math.Clamp(bl, 0, 255); px[i + 3] = 255;
            }
        var img = new Image { Data = (void*)data, Width = W, Height = H, Mipmaps = 1, Format = PixelFormat.UncompressedR8G8B8A8 };
        nebula = Raylib.LoadTextureFromImage(img);
        Raylib.SetTextureFilter(nebula, TextureFilter.Bilinear);
        Marshal.FreeHGlobal(data);
        nebulaReady = true;
    }

    // Fractal value noise in 0..1 from a fixed seed.
    private static float Fbm(float x, float y, int seed)
    {
        float sum = 0, amp = 0.5f, norm = 0;
        for (int o = 0; o < 5; o++) { sum += Noise(x, y, seed + o * 31) * amp; norm += amp; x *= 2.03f; y *= 2.03f; amp *= 0.5f; }
        return sum / norm;
    }

    private static float Noise(float x, float y, int seed)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float xf = x - xi, yf = y - yi;
        float u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
        float Hash(int a, int b) { uint h = (uint)(a * 374761393 + b * 668265263 + seed * 1442695041); h = (h ^ (h >> 13)) * 1274126177; return (h ^ (h >> 16)) / (float)uint.MaxValue; }
        return Lerp(Lerp(Hash(xi, yi), Hash(xi + 1, yi), u), Lerp(Hash(xi, yi + 1), Hash(xi + 1, yi + 1), u), v);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }

    // Territories, lanes, stars and their labels, drawn into ImGui's background layer (behind every panel).
    public void Draw(string? selected, float time)
    {
        ImDrawListPtr dl = ImGui.GetBackgroundDrawList();

        foreach (var t in territories)
        {
            var pts = t.Hull.Select(ToScreen).ToArray();
            if (pts.Length < 3) continue;
            dl.AddConvexPolyFilled(ref pts[0], pts.Length, Theme.U(Theme.WithAlpha(t.Tint, 0.07f)));
            dl.AddPolyline(ref pts[0], pts.Length, Theme.U(Theme.WithAlpha(t.Tint, 0.75f)), ImDrawFlags.Closed, 2f);
            Vector2 top = pts.OrderBy(p => p.Y).First();
            string name = t.Name.ToUpperInvariant();
            ImGui.PushFont(Fonts.Label);
            Vector2 sz = ImGui.CalcTextSize(name);
            Vector2 c = ToScreen(t.Center);
            dl.AddText(new Vector2(c.X - sz.X / 2f, top.Y - sz.Y - 6), Theme.U(Theme.WithAlpha(t.Tint, 0.95f)), name);
            ImGui.PopFont();
        }

        foreach (var (a, b, isLong) in lanes)
        {
            Vector2 pa = ToScreen(a.Pos), pb = ToScreen(b.Pos);
            dl.AddLine(pa, pb, Theme.U(isLong ? new Vector4(0.45f, 0.75f, 0.95f, 0.22f) : new Vector4(0.55f, 0.85f, 1f, 0.45f)), isLong ? 1.5f : 1.8f);
        }

        foreach (var s in stars) DrawStar(dl, s, s.P.Name == selected, s == Hovered, time);
    }

    // The color that says what state a folder is in.
    public static Vector4 StatusColor(Project p)
    {
        if (p.Error != null) return Theme.Hot;
        if (p.Changes.Count > 0) return p.OldestChange < DateTime.Now.AddDays(-3) ? Theme.Hot : Theme.Warn;
        if (p.Ahead > 0) return Theme.Warn;
        if (p.Reminders.Count > 0) return Theme.Acc;
        if (p.Drift.Count > 0) return Theme.Duel;
        if (!p.IsRepo) return Theme.Mut;
        return Theme.Ok;
    }

    // One star: a glow sized by how much is loose, a bright core, a turning ring when selected,
    // the name underneath and a row of small counts (files, to push, reminders, drift).
    private void DrawStar(ImDrawListPtr dl, Star s, bool selected, bool hovered, float time)
    {
        Project p = s.P;
        Vector2 c = ToScreen(s.Pos);
        Vector4 col = StatusColor(p);
        float k = Math.Clamp(zoom, 0.55f, 1.4f);
        float r = (s.Cluster < 0 ? 9f : 6f + MathF.Min(p.Changes.Count, 40) * 0.18f) * k;

        float pulse = p.Changes.Count > 0 && col == Theme.Hot ? 1f + 0.12f * MathF.Sin(time * 3f) : 1f;
        dl.AddCircleFilled(c, r * 4.2f * pulse, Theme.U(Theme.WithAlpha(col, 0.05f)), 32);
        dl.AddCircleFilled(c, r * 2.6f * pulse, Theme.U(Theme.WithAlpha(col, 0.12f)), 32);
        dl.AddCircleFilled(c, r * 1.6f, Theme.U(Theme.WithAlpha(col, 0.35f)), 24);
        dl.AddCircleFilled(c, r, Theme.U(Theme.Mix(col, new Vector4(1, 1, 1, 1), 0.55f)), 20);
        if (!p.IsRepo) dl.AddCircle(c, r * 1.9f, Theme.U(Theme.WithAlpha(Theme.Mut, 0.6f)), 24, 1f);

        if (selected || hovered)
        {
            float rr = r * 2.4f + 6f, spin = time * 0.9f;
            uint ring = Theme.U(Theme.WithAlpha(Theme.Gold, selected ? 0.95f : 0.5f));
            for (int i = 0; i < 4; i++)
            {
                float a0 = spin + i * MathF.PI / 2f;
                dl.PathArcTo(c, rr, a0, a0 + 0.9f, 10);
                dl.PathStroke(ring, ImDrawFlags.None, 2f);
            }
        }

        if (zoom < 0.32f) return;
        string name = p.IsRoot ? "Shared notes" : p.Title.Length > 0 ? p.Title : p.Name;
        ImGui.PushFont(Fonts.Label);
        Vector2 sz = ImGui.CalcTextSize(name);
        Vector2 at = new(c.X - sz.X / 2f, c.Y + r * 1.7f + 4);
        dl.AddText(at + new Vector2(1, 1), Theme.U(new Vector4(0, 0, 0, 0.9f)), name);
        dl.AddText(at, Theme.U(selected ? Theme.Gold : Theme.Tx), name);

        var counts = new List<(int N, Vector4 Col, int Shape)>();
        if (p.Changes.Count > 0) counts.Add((p.Changes.Count, col == Theme.Hot ? Theme.Hot : Theme.Warn, 0));
        if (p.Ahead > 0) counts.Add((p.Ahead, Theme.Warn, 1));
        if (p.Reminders.Count > 0) counts.Add((p.Reminders.Count, Theme.Acc, 2));
        if (p.Drift.Count > 0) counts.Add((p.Drift.Count, Theme.Duel, 3));
        if (counts.Count > 0)
        {
            float total = counts.Sum(x => 12 + ImGui.CalcTextSize(x.N.ToString()).X + 8) - 8;
            float x = c.X - total / 2f, y = at.Y + sz.Y + 3;
            foreach (var (n, cc, shape) in counts)
            {
                Icons.Draw(dl, shape, new Vector2(x + 5, y + sz.Y / 2f), 4.5f, cc);
                dl.AddText(new Vector2(x + 12, y), Theme.U(cc), n.ToString());
                x += 12 + ImGui.CalcTextSize(n.ToString()).X + 8;
            }
        }
        ImGui.PopFont();
    }
}

// Small drawn icons used on the map, the top bar and the outliner: 0 file square, 1 push arrow,
// 2 reminder dot with a ring, 3 notes diamond, 4 remote-missing broken ring.
public static class Icons
{
    public static void Draw(ImDrawListPtr dl, int shape, Vector2 c, float r, Vector4 col)
    {
        uint u = Theme.U(col);
        switch (shape)
        {
            case 0:
                dl.AddRectFilled(c - new Vector2(r * 0.8f, r), c + new Vector2(r * 0.8f, r), u, 1f);
                break;
            case 1:
                dl.AddTriangleFilled(c + new Vector2(0, -r), c + new Vector2(r, r * 0.2f), c + new Vector2(-r, r * 0.2f), u);
                dl.AddRectFilled(c + new Vector2(-r * 0.35f, r * 0.2f), c + new Vector2(r * 0.35f, r), u);
                break;
            case 2:
                dl.AddCircleFilled(c, r * 0.55f, u, 12);
                dl.AddCircle(c, r, u, 16, 1.2f);
                break;
            case 3:
                dl.AddQuadFilled(c + new Vector2(0, -r), c + new Vector2(r, 0), c + new Vector2(0, r), c + new Vector2(-r, 0), u);
                break;
            default:
                dl.PathArcTo(c, r, 0.4f, MathF.Tau - 0.4f, 14);
                dl.PathStroke(u, ImDrawFlags.None, 1.5f);
                break;
        }
    }
}
