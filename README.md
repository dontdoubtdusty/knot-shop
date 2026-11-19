# Dusty's Knot Shop

A star map of every loose end across the GitHub folder: work not committed, commits not pushed, repos with no remote,
open reminders from the session logs, and shared notes that have drifted from their masters. Each project is a star,
each kind of project a territory, and an outliner lists what needs tying up. Read only, refreshed whenever you come back.

![The star map with the outliner](docs/screenshot.png)

## Install
Local-only, no release. Double-click **Build Knot Shop.bat** in the `knot-shop` folder. It makes the
`Dustys Knot Shop` folder next to the repos and puts a **Dusty's Knot Shop** shortcut on the Desktop and in the Start menu.

Updates: run **Build Knot Shop.bat** again (close the app first).

Uninstall: delete the `Dustys Knot Shop` folder and the two shortcuts. It keeps no settings.

## Usage
A star's colour says its state (red: uncommitted for more than three days, yellow: uncommitted or unpushed, blue:
reminders, purple: notes out of date, green: all tied up, grey ring: not in git); bigger means more uncommitted files.
Click a star, or a name in the outliner, to open its panel: uncommitted files, unpushed commits, reminders, last session
and last commit. Double-click a file to show it in Explorer; **GitHub Desktop** jumps straight to that repo. Drag to
move the map, scroll to zoom. The map scans again each time you switch back to its window.

| Key | Action |
|---|---|
| F5 | Scan again |
| Home | Fit the whole map |
| Esc | Close the panel |

## Known limits
- Windows only. Needs git on the PATH and the .NET 10 runtime.
- "To push" compares with the last fetch; it does not fetch on its own (on purpose: it never touches the repos).
- Reminders are matched to projects by name, so one that names no project, or names it differently, lands under
  General reminders.
- Only the files a project already lists in `claude/` are checked for drift (`versioning.md`, `readme-format.md`).
