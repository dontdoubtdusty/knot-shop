@echo off
rem Makes a fast (Release) copy of Dusty's Knot Shop in the "Dustys Knot Shop" folder next to this repo (outside it),
rem then puts a "Dusty's Knot Shop" shortcut on the Desktop and in the Start menu.
rem The app scans the folder its copy sits in (GitHub), so keep the output folder directly under GitHub.
rem Run it again after changing the code. Close the app first, or the old copy can't be replaced.

rem Read this script's folder before any cd: started by a relative path, %~dp0 is re-resolved against the new folder.
set "HERE=%~dp0"
for %%I in ("%HERE%..") do set "APP=%%~fI\Dustys Knot Shop"
cd /d "%HERE%"

dotnet publish -c Release -r win-x64 --self-contained false -o "%APP%"
if errorlevel 1 (
    echo.
    echo Build failed. See the errors above.
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$app = (Resolve-Path '%APP%').Path;" ^
  "$exe = Join-Path $app 'KnotShop.exe';" ^
  "$shell = New-Object -ComObject WScript.Shell;" ^
  "foreach ($folder in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))) {" ^
  "  $link = $shell.CreateShortcut((Join-Path $folder 'Dusty''s Knot Shop.lnk'));" ^
  "  $link.TargetPath = $exe; $link.WorkingDirectory = $app; $link.IconLocation = $exe + ',0'; $link.Save() }"

echo.
echo Done. Start Dusty's Knot Shop from the Desktop or the Start menu.
pause
