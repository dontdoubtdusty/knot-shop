using BirbEngine;

public class Program
{
    public const string Version = "0.2.2";
    public const string Name = "Dusty's Knot Shop";

    // Reads the command line (--root folder, --shot file.png, --select folder) and starts the window.
    // Birb Engine's App.Run saves any crash to crash.txt next to the app and shows it in a message box.
    static void Main(string[] args)
    {
        App.Run(Name, Version, () =>
        {
            var a = new Args(args);
            var app = new ShopApp { Root = a.Value("--root"), ShotPath = a.Value("--shot"), Select = a.Value("--select") };
            app.Root ??= FindRoot();
            app.Run();
        });
    }

    // The GitHub folder: the first folder above the app that holds CLAUDE.md and claude/file-map.md.
    // The published copy lives in GitHub\Dustys Knot Shop, so its parent is the answer.
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && File.Exists(Path.Combine(dir.FullName, "claude", "file-map.md")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return @"D:\My Documents\rpret\GitHub";
    }
}
