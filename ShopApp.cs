using System.Diagnostics;
using System.Numerics;
using ImGuiNET;
using Raylib_cs;
using rlImGui_cs;

// The window and the main loop: scans in the background and draws the star map with three panels over it:
// the resource bar on top, the outliner (folders sorted by what is loose) on the right, and the selected
// folder's details on the left.
public sealed class ShopApp
{
    public string? Root;
    public string? ShotPath;     // --shot: save a screenshot once the first scan is drawn, then quit
    public string? Select;       // --select: folder name (or "general") to show first, for screenshots

    private const float TopH = 46f, OutW = 310f, DetailW = 540f, Margin = 10f;
    private const string GeneralKey = "*general";

    private readonly StarMap map = new();
    private ScanResult? result;
    private Task<ScanResult>? scanning;
    private string? selected;
    private bool wasFocused = true;
    private int framesSinceResult = -1;
    private Texture2D icon;
    private bool showTidy;

    public void Run()
    {
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.VSyncHint | ConfigFlags.Msaa4xHint);
        Raylib.InitWindow(1500, 900, $"{Program.Name} {Program.Version}");
        Raylib.SetWindowMinSize(1100, 650);
        Raylib.SetExitKey(KeyboardKey.Null);
        Raylib.SetTargetFPS(60);
        string iconFile = Fonts.PathTo("icon.png");
        if (File.Exists(iconFile))
        {
            Image img = Raylib.LoadImage(iconFile); Raylib.SetWindowIcon(img); Raylib.UnloadImage(img);
            icon = Raylib.LoadTexture(iconFile);
            Raylib.GenTextureMipmaps(ref icon);
            Raylib.SetTextureFilter(icon, TextureFilter.Trilinear);
        }

        rlImGui.BeginInitImGui();
        ImGui.StyleColorsDark();
        Fonts.Load();
        rlImGui.EndInitImGui();
        Theme.Apply();
        unsafe { ImGui.GetIO().NativePtr->IniFilename = null; }

        StartScan();
        float time = 0;
        while (!Raylib.WindowShouldClose())
        {
            float dt = Raylib.GetFrameTime();
            time += dt;
            CollectScan();
            RescanOnReturn();
            HandleKeys();
            map.ViewArea = new Vector4(Margin + (selected != null ? DetailW : 0), TopH + Margin, Raylib.GetScreenWidth() - OutW - Margin * 2, Raylib.GetScreenHeight() - Margin);
            var clicked = map.Update(dt, !ImGui.GetIO().WantCaptureMouse);
            if (clicked != null) selected = clicked.P.Name;

            Raylib.BeginDrawing();
            map.DrawBackground(time);
            rlImGui.Begin();
            map.Draw(selected, time);
            DrawTopBar();
            DrawOutliner();
            DrawDetailPanel();
            DrawHoverTip();
            rlImGui.End();
            Raylib.EndDrawing();

            if (ShotPath != null && framesSinceResult >= 0 && ++framesSinceResult == 30)
            {
                Image img = Raylib.LoadImageFromScreen();
                Raylib.ExportImage(img, ShotPath);
                Raylib.UnloadImage(img);
                break;
            }
        }
        rlImGui.Shutdown();
        Raylib.CloseWindow();
    }

    // F5 scans again, Home fits the whole map, Esc closes the detail panel.
    private void HandleKeys()
    {
        if (ImGui.GetIO().WantTextInput) return;
        if (Raylib.IsKeyPressed(KeyboardKey.F5)) StartScan();
        if (Raylib.IsKeyPressed(KeyboardKey.Home)) map.Fit();
        if (Raylib.IsKeyPressed(KeyboardKey.Escape)) selected = null;
    }

    // Starts a scan in the background so the window keeps drawing; ignored while one is running.
    private void StartScan()
    {
        if (scanning != null) return;
        string root = Root!;
        scanning = Task.Run(() => Scanner.Scan(root));
    }

    // Picks up a finished scan and hands it to the map.
    private void CollectScan()
    {
        if (scanning == null || !scanning.IsCompleted) return;
        if (scanning.IsFaulted) throw scanning.Exception!.InnerException ?? scanning.Exception;
        result = scanning.Result;
        scanning = null;
        map.Load(result);
        if (framesSinceResult < 0)
        {
            framesSinceResult = 0;
            if (Select != null) Choose(Select == "general" ? GeneralKey : Select);
        }
        if (selected != null && selected != GeneralKey && result.Projects.All(p => p.Name != selected)) selected = null;
    }

    // Coming back to the window (say, after committing in GitHub Desktop) scans again.
    private void RescanOnReturn()
    {
        bool focused = Raylib.IsWindowFocused();
        if (focused && !wasFocused && result != null && (DateTime.Now - result.At).TotalSeconds > 5) StartScan();
        wasFocused = focused;
    }

    // Selects a folder and glides the map to it.
    private void Choose(string key)
    {
        selected = key;
        var star = map.Find(key);
        if (star != null) map.FocusOn(star);
    }

    // Starts a floating panel: dark translucent body with a teal edge.
    private static bool BeginPanel(string id, Vector2 pos, Vector2 size, ImGuiWindowFlags extra = ImGuiWindowFlags.None)
    {
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Panel);
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.WithAlpha(Theme.Edge, 0.7f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 3f);
        bool open = ImGui.Begin(id, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | extra);
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
        return open;
    }

    // A teal header strip across the panel with a title on the left and an optional number on the right.
    // Returns true when the strip is clicked.
    private static bool Strip(string title, string? right = null, Vector4? titleColor = null)
    {
        Vector2 p = ImGui.GetCursorScreenPos();
        float w = ImGui.GetContentRegionAvail().X;
        float h = ImGui.GetTextLineHeight() + 8;
        bool clicked = ImGui.InvisibleButton("##strip" + title, new Vector2(w, h));
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p, p + new Vector2(w, h), Theme.U(Theme.Strip), 2f);
        dl.AddRectFilled(p, p + new Vector2(3, h), Theme.U(Theme.Edge));
        dl.AddText(p + new Vector2(10, 4), Theme.U(titleColor ?? Theme.Gold), title);
        if (right != null) dl.AddText(p + new Vector2(w - ImGui.CalcTextSize(right).X - 8, 4), Theme.U(Theme.Tx), right);
        ImGui.Dummy(new Vector2(w, 0));
        return clicked;
    }

    // The resource bar: icon, app name, then a counter per kind of loose end, scan time and Refresh on the right.
    private void DrawTopBar()
    {
        float w = Raylib.GetScreenWidth();
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new Vector2(w, TopH));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.03f, 0.05f, 0.07f, 0.96f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 0));
        ImGui.Begin("##top", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddLine(new Vector2(0, TopH - 1), new Vector2(w, TopH - 1), Theme.U(Theme.WithAlpha(Theme.Edge, 0.8f)), 1.5f);

        ImGui.SetCursorPos(new Vector2(8, 5));
        if (icon.Id != 0) { rlImGui.ImageSize(icon, new Vector2(36, 36)); ImGui.SameLine(0, 10); }
        ImGui.SetCursorPosY(10);
        ImGui.PushFont(Fonts.Title);
        ImGui.TextColored(Theme.Gold, Program.Name);
        ImGui.PopFont();
        ImGui.SameLine(0, 30);

        ImGui.PushFont(Fonts.Label);
        if (result != null)
        {
            var ps = result.Projects;
            Counter(0, ps.Sum(p => p.Changes.Count), Theme.Hot, "Uncommitted files", $"in {ps.Count(p => p.Changes.Count > 0)} folders");
            Counter(1, ps.Sum(p => p.Ahead), Theme.Warn, "Commits not pushed", $"in {ps.Count(p => p.Ahead > 0)} repos");
            Counter(4, ps.Count(p => p.IsRepo && p.PushNote != null), Theme.Mut, "Repos with no remote or never pushed", "");
            Counter(2, ps.Sum(p => p.Reminders.Count) + result.General.Count, Theme.Acc, "Open reminders", "from the session logs");
            Counter(3, ps.Sum(p => p.Drift.Count), Theme.Duel, "Shared note copies out of date", "versioning.md, readme-format.md");
        }

        string when = scanning != null ? "Scanning..." : result != null ? $"Scanned {result.At:HH:mm}" : "";
        float btnW = ImGui.CalcTextSize("Refresh").X + 20, fitW = ImGui.CalcTextSize("Fit map").X + 20, whenW = ImGui.CalcTextSize(when).X;
        ImGui.SetCursorPos(new Vector2(w - btnW - fitW - whenW - 40, 15));
        ImGui.TextColored(Theme.Mut, when);
        ImGui.SetCursorPos(new Vector2(w - btnW - fitW - 20, 10));
        if (ImGui.Button("Fit map")) map.Fit();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Home");
        ImGui.SameLine(0, 8);
        ImGui.BeginDisabled(scanning != null);
        if (ImGui.Button("Refresh")) StartScan();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("F5. Also scans again whenever you come back to this window.");
        ImGui.PopFont();
        ImGui.End();
    }

    // One counter in the top bar: icon and number, a tooltip saying what it counts.
    private static void Counter(int shape, int n, Vector4 color, string what, string detail)
    {
        ImGui.SetCursorPosY(0);
        Vector2 p = ImGui.GetCursorScreenPos();
        string text = n.ToString();
        Vector2 sz = ImGui.CalcTextSize(text);
        float mid = TopH / 2f;
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Icons.Draw(dl, shape, new Vector2(p.X + 8, p.Y + mid), 6.5f, n > 0 ? color : Theme.Mut);
        dl.AddText(new Vector2(p.X + 22, p.Y + mid - sz.Y / 2f), Theme.U(n > 0 ? Theme.Tx : Theme.Mut), text);
        ImGui.InvisibleButton("##c" + shape, new Vector2(22 + sz.X + 4, TopH - 2));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(detail.Length > 0 ? $"{what}\n{detail}" : what);
        ImGui.SameLine(0, 24);
    }

    // The outliner: one strip per kind of loose end, the folders under it, click to select and fly there.
    private void DrawOutliner()
    {
        if (result == null) return;
        float w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        BeginPanel("##outliner", new Vector2(w - OutW - Margin, TopH + Margin), new Vector2(OutW, h - TopH - Margin * 2));
        ImGui.PushFont(Fonts.Title);
        ImGui.TextColored(Theme.Tx, "Outliner");
        ImGui.PopFont();
        ImGui.Spacing();

        var ps = result.Projects;
        Group("Uncommitted", ps.Where(p => p.Changes.Count > 0).OrderByDescending(p => p.Changes.Count).Select(p => (p, p.Changes.Count.ToString())), 0);
        Group("Not pushed", ps.Where(p => p.Ahead > 0).Select(p => (p, p.Ahead.ToString())), 1);
        Group("No remote", ps.Where(p => p.IsRepo && p.PushNote != null).Select(p => (p, "")), 4);

        var withRem = ps.Where(p => p.Reminders.Count > 0).Select(p => (p, p.Reminders.Count.ToString())).ToList();
        int remTotal = withRem.Count + (result.General.Count > 0 ? 1 : 0);
        if (remTotal > 0)
        {
            ImGui.PushFont(Fonts.Label);
            Strip("Reminders", remTotal.ToString());
            ImGui.PopFont();
            if (result.General.Count > 0) Entry(GeneralKey, "General (no project)", result.General.Count.ToString(), Theme.Acc, 2);
            foreach (var (p, n) in withRem) Entry(p.Name, Display(p), n, Theme.Acc, 2);
            ImGui.Spacing();
        }

        Group("Notes out of date", ps.Where(p => p.Drift.Count > 0).Select(p => (p, "")), 3);

        var tidy = ps.Where(p => p.Score == 0).ToList();
        if (tidy.Count > 0)
        {
            ImGui.PushFont(Fonts.Label);
            if (Strip(showTidy ? "All tied up" : "All tied up (click to show)", tidy.Count.ToString(), Theme.Ok)) showTidy = !showTidy;
            ImGui.PopFont();
            if (showTidy) foreach (var p in tidy) Entry(p.Name, Display(p), "", StarMap.StatusColor(p), -1);
        }
        ImGui.End();
    }

    private static string Display(Project p) => p.IsRoot ? "Shared notes" : p.Title.Length > 0 ? p.Title : p.Name;

    // One outliner strip and its rows; nothing when the list is empty.
    private void Group(string title, IEnumerable<(Project P, string N)> rows, int shape)
    {
        var list = rows.ToList();
        if (list.Count == 0) return;
        ImGui.PushFont(Fonts.Label);
        Strip(title, list.Count.ToString());
        ImGui.PopFont();
        foreach (var (p, n) in list) Entry(p.Name, Display(p), n, StarMap.StatusColor(p), shape);
        ImGui.Spacing();
    }

    // One outliner row: a small icon in the folder's status color, the name, a number on the right.
    private void Entry(string key, string name, string n, Vector4 color, int shape)
    {
        float w = ImGui.GetContentRegionAvail().X;
        Vector2 p = ImGui.GetCursorScreenPos();
        ImGui.PushID(key + shape);
        if (ImGui.Selectable("##e", selected == key, ImGuiSelectableFlags.None, new Vector2(w, 24))) Choose(key);
        ImGui.PopID();
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        if (shape >= 0) Icons.Draw(dl, shape, p + new Vector2(12, 12), 5f, color);
        else dl.AddCircleFilled(p + new Vector2(12, 12), 4f, Theme.U(color));
        dl.AddText(p + new Vector2(26, 2), Theme.U(selected == key ? Theme.Gold : Theme.Tx), name);
        if (n.Length > 0)
        {
            float nw = ImGui.CalcTextSize(n).X;
            dl.AddText(p + new Vector2(w - nw - 6, 2), Theme.U(color), n);
        }
    }

    // Hovering a star shows its name and one line per kind of loose end.
    private void DrawHoverTip()
    {
        var s = map.Hovered;
        if (s == null) return;
        Project p = s.P;
        var lines = new List<string>();
        if (p.Changes.Count > 0) lines.Add($"{p.Changes.Count} uncommitted" + (p.OldestChange.HasValue ? $", oldest {Notes.Ago(p.OldestChange.Value)}" : ""));
        if (p.Ahead > 0) lines.Add($"{p.Ahead} commits not pushed");
        if (p.IsRepo && p.PushNote != null) lines.Add(p.PushNote);
        if (!p.IsRepo) lines.Add("Not in git");
        if (p.Reminders.Count > 0) lines.Add($"{p.Reminders.Count} reminders");
        if (p.Drift.Count > 0) lines.Add("Shared notes out of date");
        if (lines.Count == 0) lines.Add("All tied up");
        ImGui.BeginTooltip();
        ImGui.TextColored(Theme.Gold, Display(p) + (p.Version != null ? $"  v{p.Version}" : ""));
        foreach (string l in lines) ImGui.TextColored(Theme.Tx, l);
        ImGui.EndTooltip();
    }

    // The left panel for the selected folder (or the general reminders), with a close button.
    private void DrawDetailPanel()
    {
        if (result == null || selected == null) return;
        float h = Raylib.GetScreenHeight();
        BeginPanel("##detail", new Vector2(Margin, TopH + Margin), new Vector2(DetailW, h - TopH - Margin * 2));
        Project? p = selected == GeneralKey ? null : result.Projects.FirstOrDefault(x => x.Name == selected);

        // Header: name in gold on a strip, close button on the right.
        ImGui.PushFont(Fonts.Title);
        Strip(p == null ? "General reminders" : Display(p), null, Theme.Gold);
        ImGui.PopFont();
        Vector2 wmax = ImGui.GetWindowPos() + new Vector2(ImGui.GetWindowWidth(), 0);
        ImGui.SetCursorScreenPos(wmax + new Vector2(-46, 12));
        if (CloseButton()) { selected = null; ImGui.End(); return; }
        ImGui.SetCursorScreenPos(ImGui.GetWindowPos() + new Vector2(ImGui.GetStyle().WindowPadding.X, 58));

        ImGui.BeginChild("body", Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.None);
        if (p == null) GeneralBody(); else DetailBody(p);
        ImGui.EndChild();
        ImGui.End();
    }

    // A small framed square with a drawn X.
    private static bool CloseButton()
    {
        Vector2 p = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton("close", new Vector2(28, 28));
        bool hover = ImGui.IsItemHovered();
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddRect(p, p + new Vector2(28, 28), Theme.U(hover ? Theme.Hot : Theme.Edge), 3f);
        uint x = Theme.U(hover ? Theme.Hot : Theme.Tx);
        dl.AddLine(p + new Vector2(9, 9), p + new Vector2(19, 19), x, 2f);
        dl.AddLine(p + new Vector2(19, 9), p + new Vector2(9, 19), x, 2f);
        if (hover) ImGui.SetTooltip("Close (Esc)");
        return clicked;
    }

    // Reminders in the root log that name no folder.
    private void GeneralBody()
    {
        Wrapped("Open reminders in GitHub/claude/session-log.md that do not name a project folder.", Theme.Mut);
        Section($"Reminders ({result!.General.Count})");
        foreach (var r in result.General) Bullet(Clean(r.Text), Theme.Tx);
    }

    // Everything loose about one folder, section by section.
    private static void DetailBody(Project p)
    {
        ImGui.PushFont(Fonts.Label);
        var facts = new List<string>();
        if (!p.IsRoot && p.Title.Length > 0 && p.Title != p.Name) facts.Add(p.Name);
        facts.Add(p.Section);
        if (p.Version != null) facts.Add($"v{p.Version} ({p.VersionFile})");
        if (p.IsRepo) facts.Add($"branch {p.Branch}");
        if (p.LastCommit.HasValue) facts.Add($"last commit {Notes.Ago(p.LastCommit.Value)}");
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Mut, string.Join("   ", facts));
        ImGui.PopTextWrapPos();
        ImGui.PopFont();

        ImGui.Spacing();
        if (ImGui.Button("Open folder")) Launch("explorer.exe", $"\"{p.Dir}\"");
        if (p.IsRepo)
        {
            ImGui.SameLine();
            if (ImGui.Button("GitHub Desktop")) Launch("x-github-client://openLocalRepo/" + Uri.EscapeDataString(p.Dir), null);
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy path")) ImGui.SetClipboardText(p.Dir);

        if (p.Error != null) { Section("Problem"); Wrapped(p.Error, Theme.Hot); }

        bool anything = false;
        if (p.Changes.Count > 0)
        {
            anything = true;
            Section($"Uncommitted changes ({p.Changes.Count})");
            if (p.OldestChange.HasValue) Wrapped($"Oldest change: {Notes.Ago(p.OldestChange.Value)}. Double-click a file to show it in Explorer.", Theme.Mut);
            foreach (var c in p.Changes.Take(400)) ChangeLine(p, c);
            if (p.Changes.Count > 400) Wrapped($"...and {p.Changes.Count - 400} more.", Theme.Mut);
        }

        if (p.Ahead > 0)
        {
            anything = true;
            Section($"Committed but not pushed ({p.Ahead})");
            foreach (string s in p.AheadSubjects) Bullet(s, Theme.Tx);
        }
        else if (p.IsRepo && p.PushNote != null)
        {
            Section("Push");
            Wrapped(p.PushNote, Theme.Mut);
        }

        if (p.Reminders.Count > 0)
        {
            anything = true;
            Section($"Reminders ({p.Reminders.Count})");
            foreach (var group in p.Reminders.GroupBy(r => r.Source))
            {
                ImGui.PushFont(Fonts.Label);
                ImGui.TextColored(Theme.Mut, group.Key == "root log" ? "From GitHub/claude/session-log.md" : "From this project's claude/session-log.md");
                ImGui.PopFont();
                foreach (var r in group) Bullet(Clean(r.Text), Theme.Tx);
            }
        }

        if (p.Drift.Count > 0)
        {
            anything = true;
            Section("Shared notes out of date");
            foreach (string d in p.Drift) Bullet(d, Theme.Duel);
            Wrapped("These are whole-file copies; copy the master over them.", Theme.Mut);
        }

        if (p.LastSession != null)
        {
            var s = p.LastSession;
            Section("Last session");
            string when = s.Date.HasValue ? $"{s.DateText} ({Notes.Ago(s.Date.Value)})" : s.DateText;
            Wrapped($"{when}, from the {s.Source}", Theme.Mut);
            Wrapped($"{s.Label}: {Clean(s.Text)}", Theme.Tx);
        }

        if (p.LastCommit.HasValue)
        {
            Section("Last commit");
            Wrapped($"{p.LastCommit.Value:yyyy-MM-dd HH:mm}  {p.LastCommitSubject}", Theme.Tx);
        }

        if (!anything)
        {
            ImGui.Spacing();
            Wrapped("Nothing loose here.", Theme.Ok);
        }
    }

    // One changed file: the git code in color, then the path. Double-click shows it in Explorer.
    private static void ChangeLine(Project p, Change c)
    {
        (string word, Vector4 color) = c.Code switch
        {
            "??" => ("new", Theme.Ok),
            var x when x.Contains('D') => ("deleted", Theme.Hot),
            var x when x.Contains('A') => ("added", Theme.Ok),
            var x when x.Contains('R') => ("renamed", Theme.Acc),
            _ => ("changed", Theme.Warn),
        };
        ImGui.PushFont(Fonts.Label);
        ImGui.TextColored(color, word);
        ImGui.PopFont();
        ImGui.SameLine(80);
        ImGui.PushID(c.Path);
        if (ImGui.Selectable(c.Path, false, ImGuiSelectableFlags.AllowDoubleClick) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            string full = Path.Combine(p.Dir, c.Path.TrimEnd('/').Replace('/', '\\'));
            if (File.Exists(full) || Directory.Exists(full)) Launch("explorer.exe", $"/select,\"{full}\"");
            else Launch("explorer.exe", $"\"{p.Dir}\"");
        }
        ImGui.PopID();
    }

    // A section heading: a slim teal strip with the title.
    private static void Section(string text)
    {
        ImGui.Dummy(new Vector2(0, 8));
        ImGui.PushFont(Fonts.Label);
        Strip(text.ToUpperInvariant(), null, Theme.Edge);
        ImGui.PopFont();
    }

    private static void Wrapped(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // A wrapped bullet line.
    private static void Bullet(string text, Vector4 color)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
        ImGui.Dummy(new Vector2(0, 2));
    }

    // Markdown marks read badly as plain text, so backticks and bold stars are dropped.
    private static string Clean(string s) => s.Replace("`", "").Replace("**", "");

    // Opens a program, folder or URL with Windows.
    private static void Launch(string target, string? args)
    {
        try
        {
            var psi = args == null ? new ProcessStartInfo(target) { UseShellExecute = true } : new ProcessStartInfo(target, args) { UseShellExecute = true };
            Process.Start(psi);
        }
        catch (Exception) { }
    }
}
