using System.Globalization;
using System.Text.RegularExpressions;

// Reads the markdown notes: README titles, the file map's names for each project,
// "Open reminders" sections and session log tables. Tolerant of the different log styles projects use.
public static class Notes
{
    private static readonly Regex FullDate = new(@"\b(\d{4})-(\d{2})-(\d{2})\b");
    private static readonly Regex ShortDate = new(@"^\s*(\d{1,2})-(\d{1,2})\s*$");

    // The first "# Title" line of a README, or null.
    public static string? ReadmeTitle(string path)
    {
        if (!File.Exists(path)) return null;
        foreach (string line in File.ReadLines(path).Take(10))
            if (line.StartsWith("# ")) return line.Substring(2).Trim();
        return null;
    }

    // Other names the file map gives each folder: "- `budget`: Big Minty Finances, ..." gives "Big Minty Finances"
    // and "Big Minty"; "### srd-helper (with Kettle)" gives "Kettle"; "### birb-box" followed by "Birb Cube: ..." gives "Birb Cube".
    public static Dictionary<string, List<string>> AliasesFromFileMap(string path)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        void Add(string folder, string alias)
        {
            alias = alias.Trim();
            if (alias.Length < 3 || alias.Length > 40 || alias.Contains('`')) return;
            if (!map.TryGetValue(folder, out var list)) map[folder] = list = new();
            if (!list.Contains(alias, StringComparer.OrdinalIgnoreCase)) list.Add(alias);
        }

        string[] lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length; i++)
        {
            Match bullet = Regex.Match(lines[i], @"^- `([\w.-]+)`: ([^,.(]+)");
            if (bullet.Success)
            {
                string name = bullet.Groups[2].Value.Trim();
                Add(bullet.Groups[1].Value, name);
                string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 3) Add(bullet.Groups[1].Value, words[0] + " " + words[1]);
                continue;
            }
            Match head = Regex.Match(lines[i], @"^### ([\w.-]+)(?: \(with ([^)]+)\))?\s*$");
            if (!head.Success) continue;
            string folder = head.Groups[1].Value;
            if (head.Groups[2].Success) Add(folder, head.Groups[2].Value);
            string next = lines.Skip(i + 1).FirstOrDefault(l => l.Trim().Length > 0) ?? "";
            int colon = next.IndexOf(':');
            if (colon > 0 && !next.StartsWith("-")) Add(folder, next.Substring(0, colon));
        }
        return map;
    }

    // The file map's "## Section" groups in order, each with the folders listed under it
    // ("### folder" headings, "### a, b" headings and "- `folder`:" bullets). Used as the map's territories.
    public static List<(string Section, List<string> Folders)> SectionsFromFileMap(string path)
    {
        var list = new List<(string, List<string>)>();
        if (!File.Exists(path)) return list;
        List<string>? current = null;
        foreach (string line in File.ReadLines(path))
        {
            if (line.StartsWith("## ")) { current = new(); list.Add((line.Substring(3).Trim(), current)); continue; }
            if (current == null) continue;
            if (line.StartsWith("### "))
            {
                foreach (string part in line.Substring(4).Split(','))
                {
                    string name = part.Trim().Split(' ')[0];
                    if (Regex.IsMatch(name, @"^[\w.-]+$")) current.Add(name);
                }
                continue;
            }
            Match bullet = Regex.Match(line, @"^- `([\w.-]+)`:");
            if (bullet.Success) current.Add(bullet.Groups[1].Value);
        }
        return list;
    }

    // Folder names on file-map bullet lines that call them build outputs.
    public static HashSet<string> BuildOutputsFromFileMap(string path)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return set;
        foreach (string line in File.ReadLines(path))
        {
            if (!line.StartsWith("- ")) continue;
            int at = line.IndexOf("build output", StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            foreach (Match m in Regex.Matches(line.Substring(0, at), @"`([^`/\\]+)`")) set.Add(m.Groups[1].Value);
        }
        return set;
    }

    // True when the text names any of the given names as a whole word (dotburg does not match dotburg-app).
    public static bool Mentions(string text, IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            if (Regex.IsMatch(text, @"(?<![\w-])" + Regex.Escape(name) + @"(?![\w-])", RegexOptions.IgnoreCase)) return true;
        }
        return false;
    }

    // The bullets under "## Open reminders", up to the next heading. Continuation lines join their bullet.
    public static List<string> OpenReminders(string text)
    {
        var list = new List<string>();
        bool inside = false;
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith("#"))
            {
                inside = raw.TrimStart('#').Trim().Equals("Open reminders", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inside) continue;
            if (raw.StartsWith("- ")) list.Add(raw.Substring(2).Trim());
            else if (raw.StartsWith("  ") && list.Count > 0 && raw.Trim().Length > 0) list[^1] += " " + raw.Trim();
        }
        return list;
    }

    // One row of the root session table: date, which projects it covers, and its "Next" cell.
    public record RootRow(DateTime? Date, string DateText, string Project, string Next);

    // Rows of the root log table: | # | Date | Project | Done | Next |.
    public static List<RootRow> RootRows(string text)
    {
        var rows = new List<RootRow>();
        foreach (string line in text.Replace("\r", "").Split('\n'))
        {
            string[] cells = Cells(line);
            if (cells.Length < 5 || !int.TryParse(cells[0], out _)) continue;
            rows.Add(new RootRow(ParseDate(cells[1], null), cells[1], cells[2], cells[^1]));
        }
        return rows;
    }

    // The newest session in a project log. Handles numbered tables (last column is shown, labelled with its header)
    // and "## 2026-11-12 (...)" headings. Short dates like "11-11" take the year from the file's date.
    public static Session? NewestSession(string text, DateTime fileTime, string source)
    {
        Session? best = null;
        string[] header = Array.Empty<string>();
        void Consider(Session s)
        {
            if (best == null || (s.Date ?? DateTime.MinValue) >= (best.Date ?? DateTime.MinValue)) best = s;
        }

        foreach (string line in text.Replace("\r", "").Split('\n'))
        {
            string[] cells = Cells(line);
            if (cells.Length >= 3 && cells[0] == "#") { header = cells; continue; }
            if (cells.Length >= 3 && int.TryParse(cells[0], out _))
            {
                string label = header.Length == cells.Length ? header[^1] : "Notes";
                Consider(new Session(ParseDate(cells[1], fileTime), cells[1], label, cells[^1], source));
                continue;
            }
            if (line.StartsWith("## "))
            {
                Match m = FullDate.Match(line);
                if (m.Success) Consider(new Session(ParseDate(m.Value, fileTime), m.Value, "Session", line.Substring(3).Trim(), source));
            }
        }
        return best;
    }

    // Splits a markdown table row into trimmed cells; empty for anything that is not a row.
    private static string[] Cells(string line)
    {
        string t = line.Trim();
        if (!t.StartsWith("|") || !t.EndsWith("|") || t.StartsWith("|--") || t.StartsWith("|---")) return Array.Empty<string>();
        return t.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
    }

    // "2026-11-12" or "11-12" (year from the fallback date) to a date, or null.
    private static DateTime? ParseDate(string cell, DateTime? fallback)
    {
        Match full = FullDate.Match(cell);
        if (full.Success && DateTime.TryParseExact(full.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        Match shortDate = ShortDate.Match(cell);
        if (shortDate.Success && fallback.HasValue)
        {
            int month = int.Parse(shortDate.Groups[1].Value), day = int.Parse(shortDate.Groups[2].Value);
            if (month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(fallback.Value.Year, month))
                return new DateTime(fallback.Value.Year, month, day);
        }
        return null;
    }

    // "today", "yesterday", "5 days ago", "3 weeks ago".
    public static string Ago(DateTime when)
    {
        int days = (DateTime.Today - when.Date).Days;
        return days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            < 14 => $"{days} days ago",
            < 60 => $"{days / 7} weeks ago",
            _ => $"{days / 30} months ago",
        };
    }
}
