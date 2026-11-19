using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

// One line of git status: the two-letter code (M, A, D, ??, ...) and the path.
public record Change(string Code, string Path);

// A reminder bullet from a session log, with where it came from.
public record Reminder(string Text, string Source);

// The newest session found for a project: its date, the text of the row, and which log it came from.
public record Session(DateTime? Date, string DateText, string Label, string Text, string Source);

// Everything the scan found for one folder.
public sealed class Project
{
    public string Name = "";
    public string Dir = "";
    public string Title = "";                 // product name from the README title, or empty
    public List<string> Aliases = new();      // names that refer to this project in the logs
    public bool IsRepo, IsRoot;
    public string Branch = "";
    public string? Version, VersionFile;
    public List<Change> Changes = new();
    public DateTime? OldestChange;
    public int Ahead;
    public List<string> AheadSubjects = new();
    public string? PushNote;                  // set when there is no remote or the branch was never pushed
    public DateTime? LastCommit;
    public string LastCommitSubject = "";
    public List<Reminder> Reminders = new();
    public Session? LastSession;
    public List<string> Drift = new();        // shared note copies that differ from the master
    public string? Error;
    public string Section = "Uncharted";      // file map section, drawn as a territory on the map

    // How much this folder needs attention; the list is sorted by it, highest first.
    public int Score =>
        (Changes.Count > 0 ? 1000 + Math.Min(Changes.Count, 99) : 0) + (Ahead > 0 ? 500 : 0)
        + Reminders.Count * 20 + Drift.Count * 10 + (IsRepo && PushNote != null ? 5 : 0);
}

// The result of one scan of the GitHub folder.
public sealed class ScanResult
{
    public List<Project> Projects = new();
    public List<Reminder> General = new();    // reminders that name no project
    public List<string> Sections = new();     // territory names in file map order
    public DateTime At = DateTime.Now;
    public TimeSpan Took;
}

// Walks the GitHub folder: runs git in every repo, reads versions, session logs, reminders,
// and compares shared note copies with their masters. Read only: it never changes a file.
public static class Scanner
{
    private static readonly string[] SharedNotes = { "versioning.md", "readme-format.md" };
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "node_modules", ".git", "dist", "Library", "Temp", "packages", ".vs" };

    // Scan every folder under root and return what was found.
    public static ScanResult Scan(string root)
    {
        var sw = Stopwatch.StartNew();
        var result = new ScanResult();
        var aliases = Notes.AliasesFromFileMap(Path.Combine(root, "claude", "file-map.md"));

        // Folders the file map calls build outputs ("- `Birb Box`, `Birb Cube`: build outputs ...") are not projects,
        // and neither is the root's own claude/ notes folder.
        var outputs = Notes.BuildOutputsFromFileMap(Path.Combine(root, "claude", "file-map.md"));
        var dirs = Directory.GetDirectories(root)
            .Where(d => !Path.GetFileName(d).StartsWith('.') && !Path.GetFileName(d).Equals("claude", StringComparison.OrdinalIgnoreCase))
            .Where(d => IsRepo(d) || (!IsBuildOutput(d) && !outputs.Contains(Path.GetFileName(d))))
            .ToList();

        var projects = new Project[dirs.Count];
        Parallel.For(0, dirs.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            projects[i] = ScanFolder(dirs[i], root, aliases);
        });
        result.Projects.AddRange(projects);

        // Two folders with the same product name (dotburg and dotburg-app are both "Dotburg") cannot be told
        // apart by it: drop it as a name to match in the logs, and show the folder after it in the list.
        foreach (var same in result.Projects.Where(p => p.Title.Length > 0).GroupBy(p => p.Title, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            foreach (var p in same)
            {
                string title = p.Title;
                p.Aliases.RemoveAll(a => a.Equals(title, StringComparison.OrdinalIgnoreCase) && !a.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
                p.Title = $"{p.Title} ({p.Name})";
            }
        }

        Project rootProject = ScanFolder(root, root, aliases);
        rootProject.Name = "GitHub (shared notes)";
        rootProject.IsRoot = true;
        rootProject.Aliases = new() { "root" };
        rootProject.Version = null;
        result.Projects.Add(rootProject);

        rootProject.Section = "Home";
        var bySection = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, folders) in Notes.SectionsFromFileMap(Path.Combine(root, "claude", "file-map.md")))
            foreach (string f in folders) bySection.TryAdd(f, section);
        foreach (var p in result.Projects.Where(p => !p.IsRoot))
            if (bySection.TryGetValue(p.Name, out string? s)) p.Section = s;
        result.Sections = result.Projects.Where(p => !p.IsRoot).Select(p => p.Section).Distinct()
            .OrderBy(s => s == "Uncharted" ? int.MaxValue : bySection.Values.ToList().IndexOf(s)).ToList();

        AttachRootLog(result, Path.Combine(root, "claude", "session-log.md"));

        result.Projects.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        result.Took = sw.Elapsed;
        return result;
    }

    private static bool IsRepo(string dir) => Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"));

    // A folder with no git and an exe at its top is a published app copy (Kettle, Dotburg Town, ...), not a project.
    private static bool IsBuildOutput(string dir) => Directory.EnumerateFiles(dir, "*.exe").Any();

    // Everything about one folder except the root session log, which is matched afterwards.
    private static Project ScanFolder(string dir, string root, Dictionary<string, List<string>> aliases)
    {
        var p = new Project { Name = Path.GetFileName(dir), Dir = dir, IsRepo = IsRepo(dir) };
        try
        {
            p.Title = Notes.ReadmeTitle(Path.Combine(dir, "README.md")) ?? "";
            p.Aliases.Add(p.Name);
            if (p.Title.Length > 0 && !p.Title.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) p.Aliases.Add(p.Title);
            if (aliases.TryGetValue(p.Name, out var extra)) p.Aliases.AddRange(extra.Where(a => !p.Aliases.Contains(a, StringComparer.OrdinalIgnoreCase)));

            if (p.IsRepo) ReadGit(p);
            if (dir != root) FindVersion(p);

            string projectLog = Path.Combine(dir, "claude", "session-log.md");
            if (dir != root && File.Exists(projectLog))
            {
                string text = File.ReadAllText(projectLog);
                p.Reminders.AddRange(Notes.OpenReminders(text).Select(r => new Reminder(r, "project log")));
                p.LastSession = Notes.NewestSession(text, File.GetLastWriteTime(projectLog), "project log");
            }

            if (dir != root)
            {
                foreach (string note in SharedNotes)
                {
                    string copy = Path.Combine(dir, "claude", note), master = Path.Combine(root, "claude", note);
                    if (File.Exists(copy) && File.Exists(master) && Normalize(File.ReadAllText(copy)) != Normalize(File.ReadAllText(master)))
                        p.Drift.Add($"claude/{note} differs from the master in GitHub/claude");
                }
            }
        }
        catch (Exception e)
        {
            p.Error = e.Message;
        }
        return p;
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n").TrimEnd();

    // Branch, uncommitted changes, commits not on the remote, and the last commit.
    private static void ReadGit(Project p)
    {
        var (headOk, head) = Git(p.Dir, "rev-parse --abbrev-ref HEAD");
        bool hasCommits = headOk && head.Trim() != "HEAD";
        p.Branch = hasCommits ? head.Trim() : "no commits yet";

        var (_, status) = Git(p.Dir, "status --porcelain=v1");
        foreach (string line in status.Split('\n'))
        {
            if (line.Length < 4) continue;
            string code = line.Substring(0, 2).Trim();
            string path = line.Substring(3).Trim().Trim('"');
            int arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) path = path.Substring(arrow + 4).Trim('"');
            p.Changes.Add(new Change(code, path));
            string full = Path.Combine(p.Dir, path.Replace('/', Path.DirectorySeparatorChar));
            DateTime? t = File.Exists(full) ? File.GetLastWriteTime(full) : Directory.Exists(full) ? Directory.GetLastWriteTime(full) : null;
            if (t.HasValue && (p.OldestChange == null || t < p.OldestChange)) p.OldestChange = t;
        }

        if (!hasCommits) { p.PushNote = "No commits yet"; return; }

        var (logOk, last) = Git(p.Dir, "log -1 --format=%cI%x1f%s");
        if (logOk)
        {
            string[] parts = last.Trim().Split('\x1f');
            if (DateTime.TryParse(parts[0], out var when)) p.LastCommit = when;
            if (parts.Length > 1) p.LastCommitSubject = parts[1];
        }

        var (upOk, ahead) = Git(p.Dir, "rev-list --count @{u}..HEAD");
        if (upOk && int.TryParse(ahead.Trim(), out int n))
        {
            p.Ahead = n;
            if (n > 0) p.AheadSubjects = Git(p.Dir, "log --format=%s -n 30 @{u}..HEAD").Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            return;
        }
        var (_, remotes) = Git(p.Dir, "remote");
        p.PushNote = string.IsNullOrWhiteSpace(remotes) ? "No remote: nothing here is backed up online" : $"Branch {p.Branch} has never been pushed";
    }

    // Runs one git command in a folder. --no-optional-locks keeps it from fighting GitHub Desktop over the index lock.
    private static (bool Ok, string Output) Git(string dir, string args)
    {
        var psi = new ProcessStartInfo("git", $"--no-optional-locks -c core.quotepath=off {args}")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi)!;
        var err = proc.StandardError.ReadToEndAsync();
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        err.Wait();
        return (proc.ExitCode == 0, output);
    }

    // The version patterns each project keeps (see claude/versioning.md), tried shallow files first.
    private static readonly (Func<string, bool> Match, Regex Pattern)[] VersionRules =
    {
        (f => Path.GetFileName(f) == "index.html", new Regex(@"class=""ver""[^>]*>\s*v?(\d+\.\d+(?:\.\d+)?)")),
        (f => Path.GetFileName(f) == "package.json", new Regex(@"""version""\s*:\s*""(\d+\.\d+(?:\.\d+)?)""")),
        (f => f.EndsWith(".user.js"), new Regex(@"@version\s+(\d+\.\d+(?:\.\d+)?)")),
        (f => f.EndsWith(".cs"), new Regex(@"\bVersion\s*=\s*""[^""\d]*(\d+\.\d+(?:\.\d+)?)")),
        (f => f.EndsWith(".py"), new Regex(@"__version__\s*=\s*""(\d+\.\d+(?:\.\d+)?)""")),
    };

    // Finds the project's version number in its code, the same places versioning.md lists.
    private static void FindVersion(Project p)
    {
        var files = new List<(int Depth, int Rule, string File)>();
        CollectFiles(p.Dir, 0, files);
        foreach (var (_, _, file) in files.OrderBy(f => f.Depth).ThenBy(f => f.Rule))
        {
            var info = new FileInfo(file);
            if (info.Length > 400_000) continue;
            int rule = Array.FindIndex(VersionRules, r => r.Match(file));
            Match m = VersionRules[rule].Pattern.Match(File.ReadAllText(file));
            if (!m.Success) continue;
            p.Version = m.Groups[1].Value;
            p.VersionFile = Path.GetRelativePath(p.Dir, file);
            return;
        }
    }

    // Gathers files that could hold a version, up to three folders deep, skipping build and package folders.
    private static void CollectFiles(string dir, int depth, List<(int, int, string)> into)
    {
        foreach (string f in Directory.EnumerateFiles(dir))
        {
            int rule = Array.FindIndex(VersionRules, r => r.Match(f));
            if (rule >= 0) into.Add((depth, rule, f));
        }
        if (depth >= 3) return;
        foreach (string d in Directory.EnumerateDirectories(dir))
            if (!SkipDirs.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.')) CollectFiles(d, depth + 1, into);
    }

    // Hands the root log's reminders and session rows to the projects they name; unnamed reminders go to General.
    private static void AttachRootLog(ScanResult result, string logPath)
    {
        if (!File.Exists(logPath)) return;
        string text = File.ReadAllText(logPath);

        foreach (string r in Notes.OpenReminders(text))
        {
            // A reminder that opens with a project name ("Big Minty (Nov 18): ...") belongs to that project only;
            // otherwise every project it mentions gets it.
            int colon = r.IndexOf(':');
            string lead = colon > 0 && colon <= 60 ? r.Substring(0, colon) : "";
            var hits = result.Projects.Where(p => !p.IsRoot && lead.Length > 0 && Notes.Mentions(lead, p.Aliases)).ToList();
            if (hits.Count == 0) hits = result.Projects.Where(p => !p.IsRoot && Notes.Mentions(r, p.Aliases)).ToList();
            if (hits.Count == 0) result.General.Add(new Reminder(r, "root log"));
            foreach (var p in hits) p.Reminders.Add(new Reminder(r, "root log"));
        }

        foreach (var row in Notes.RootRows(text))
        {
            foreach (var p in result.Projects.Where(p => Notes.Mentions(row.Project, p.Aliases)))
            {
                var s = new Session(row.Date, row.DateText, "Next", row.Next, "root log");
                if (p.LastSession == null || (s.Date ?? DateTime.MinValue) >= (p.LastSession.Date ?? DateTime.MinValue)) p.LastSession = s;
            }
        }
    }
}
