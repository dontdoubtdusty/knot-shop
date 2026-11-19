using System.Runtime.InteropServices;

public class Program
{
    public const string Version = "0.2.0";
    public const string Name = "Dusty's Knot Shop";

    // Reads the command line (--root folder, --shot file.png) and starts the window.
    static void Main(string[] args)
    {
        try
        {
            var app = new ShopApp();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--root" && i + 1 < args.Length) app.Root = args[++i];
                else if (args[i] == "--shot" && i + 1 < args.Length) app.ShotPath = args[++i];
                else if (args[i] == "--select" && i + 1 < args.Length) app.Select = args[++i];
            }
            app.Root ??= FindRoot();
            app.Run();
        }
        catch (Exception e)
        {
            ReportCrash(e);
        }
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

    // There is no console window, so a crash would otherwise close the app without a word.
    // This saves the error to crash.txt next to the app and shows it in a Windows message box.
    private static void ReportCrash(Exception e)
    {
        string file = Path.Combine(AppContext.BaseDirectory, "crash.txt");
        try { File.WriteAllText(file, $"{Name} {Version} crashed at {DateTime.Now}\n\n{e}"); }
        catch (Exception) { file = "(could not be saved)"; }
        MessageBoxW(IntPtr.Zero, $"{e.Message}\n\nThe details were saved to:\n{file}", $"{Name} crashed", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
