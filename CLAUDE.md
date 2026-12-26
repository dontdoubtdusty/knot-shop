# CLAUDE.md

The shared rules in `D:\My Documents\rpret\GitHub\CLAUDE.md` also apply; this file wins where they disagree.

## What this is
Dusty's Knot Shop: a read-only Windows board (C# .NET 10, Raylib-cs + ImGui.NET, same look as Kettle) that scans every
folder under `GitHub` and lists loose ends: uncommitted files, commits not pushed, no remote, open reminders from the root
and project session logs, the newest session row, and project copies of `versioning.md` / `readme-format.md` that differ
from the masters in `GitHub/claude`. It never writes to any repo.

## Run, build, test
- Owner runs it from the Desktop shortcut made by `Build Knot Shop.bat` (publishes to `GitHub\Dustys Knot Shop`).
- The scanned root is the first folder above the exe holding `CLAUDE.md` and `claude/file-map.md`; `--root <dir>` overrides.
- Check changes with `dotnet build -c Release`, then
  `bin\Release\net10.0-windows\KnotShop.exe --shot out.png [--select <folder>|general]` (scans, draws, saves, quits).

## Version
`Version` in `Program.cs`. Rules in `../claude/versioning.md`.

## Files
- `Scanner.cs`: finds folders (skips build outputs: no `.git` and an exe at the top), runs git, finds versions, matches logs.
- `Notes.cs`: markdown reading (README title, file-map names, sections and build outputs, open reminders, session tables, dates).
- `ShopApp.cs`: window, background scan, rescan on F5 and on regaining focus; top resource bar, outliner (right), detail panel (left).
- `StarMap.cs`: the star map: territories from file-map sections, sunflower layout per territory, lanes, camera (drag, wheel, Home), nebula and dust background, star drawing; `Icons` (drawn shapes).
- Window, fullscreen, screenshot, ImGui setup, crash report and args come from Birb Engine (`../birb-engine`, ProjectReference).
- `Theme.cs`: Dusk colors plus the map look (space, panels, teal edge, gold), fonts.
- `resources/icon.png`, `icon.ico`: drawn by a PowerShell System.Drawing script (rope with a knot and a frayed end).

## Rules
- Read only: never commit, stage, fetch or edit anything in the repos it scans. `git --no-optional-locks` keeps it off
  GitHub Desktop's index lock.
- How reminders find their project: a reminder whose text before the first colon names a project goes only there;
  otherwise every project it names gets it. Names are the folder, the README title (dropped when two folders share it)
  and names from the root file map. Unmatched reminders show under General reminders.
