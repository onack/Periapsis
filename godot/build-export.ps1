# SPDX-License-Identifier: Apache-2.0
# Copyright 2026 Onack and the Periapsis contributors
<#
.SYNOPSIS
    Export the Godot head as a runnable build (plan 650). Windows counterpart of build-export.sh.

.DESCRIPTION
    Runs the double-precision editor (GODOT_BIN, from build-engine.ps1) headless with the preset named by
    -Preset (godot/export_presets.cfg) and the double-precision export template from build-export-templates.ps1.
    The C# project is built in the export's own release configuration, so the build carries plan 641's calendar
    version (git query at build time); the script prints it. The output goes to -OutDir, which must be outside the
    repository, and is checked for install content and personal paths.

    The player starts the build like any program: with no arguments it shows the install-folder picker (plan 272).

.PARAMETER OutDir
    Empty or new folder, outside the repository.
.PARAMETER TemplateDir
    Folder with the template (windows_release_x86_64.exe); default <WorkDir>/export-templates of the engine build.
.PARAMETER Preset
    Preset name in export_presets.cfg (default "Windows Desktop"; the other presets need their own template).
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [Parameter(Mandatory = $true)][string]$TemplateDir,
    [string]$GodotBin = $env:GODOT_BIN,
    [string]$Preset = "Windows Desktop",
    [string]$TemplateVersion = "4.7.2.stable.mono.double"
)

$ErrorActionPreference = "Stop"
$godotProject = $PSScriptRoot
$repo = Split-Path $godotProject -Parent

if ([string]::IsNullOrEmpty($GodotBin) -or -not (Test-Path $GodotBin)) { throw "set GODOT_BIN (or -GodotBin) to the double-precision editor from build-engine.ps1" }
if ((Split-Path $GodotBin -Leaf) -notlike "*double*") { throw "$GodotBin is not a double-precision build; stock binaries and templates are single-precision and must not be used" }

# The self-contained publish copies the runtime pack out of godot/.nuget-packages (a deep tree); under a long repository path
# MSBuild fails with "could not copy ... because it was not found" (Windows MAX_PATH). Use a short checkout path or a subst drive.
if ($repo.Length -gt 90) { Write-Warning "repository path is $($repo.Length) characters; if the export's project build fails with MSB3030, use a shorter path (subst X: <repo>)" }
$OutDir = [IO.Path]::GetFullPath($OutDir)
# Plan 1808 pass B: compare whole path segments. A folder named "<repo>-export" starts with the repository's path but is outside it.
$repoSegments = $repo.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
if (($OutDir.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar).StartsWith($repoSegments, [StringComparison]::OrdinalIgnoreCase)) { throw "OutDir must be outside the repository ($repo)" }
if ((Test-Path $OutDir) -and (Get-ChildItem $OutDir -Force | Select-Object -First 1)) { throw "OutDir $OutDir is not empty; use a fresh folder" }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$template = Join-Path $TemplateDir "windows_release_x86_64.exe"
if (-not (Test-Path $template)) { throw "no template at $template; run build-export-templates.ps1" }

# The editor looks for templates in its data folder, by version. Only our own double-precision file goes there.
# The export checks for the debug template too, though only the release one is used: it gets the release file.
$installDir = Join-Path (Join-Path $env:APPDATA "Godot\export_templates") $TemplateVersion
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item $template (Join-Path $installDir "windows_release_x86_64.exe") -Force
Copy-Item $template (Join-Path $installDir "windows_debug_x86_64.exe") -Force

# Plan 2173: the export's C# build takes the version from `git status`, and the editor's import writes .uid/.import files into the tree
# (a "-dirty" build is never offered an update). Import first and refuse a tree that the import changed: the files it makes are committed.
& $GodotBin --headless --path $godotProject --import
if ($LASTEXITCODE -ne 0) { throw "import failed ($LASTEXITCODE)" }
$inside = & git -C $repo rev-parse --is-inside-work-tree 2>$null
if ($LASTEXITCODE -eq 0 -and $inside -eq "true") {
    $changed = & git -C $repo status --porcelain --untracked-files=all
    if ($changed) { throw "the working tree is not clean after the import, so the build would read -dirty (commit the generated .uid/.import files):`n$($changed -join "`n")" }
    Write-Host "tree clean after import"
}

$exe = Join-Path $OutDir "Periapsis.exe"
& $GodotBin --headless --path $godotProject --export-release $Preset $exe
if ($LASTEXITCODE -ne 0) { throw "export failed ($LASTEXITCODE)" }
if (-not (Test-Path $exe)) { throw "export wrote no $exe" }

# Version stamp (plan 641): the head assembly's informational version.
$dll = Get-ChildItem $OutDir -Recurse -Filter "Periapsis.Godot.dll" | Select-Object -First 1
if ($null -eq $dll) { throw "the build holds no Periapsis.Godot.dll: the export's C# project build failed (the engine still exits 0); see its log above" }
Write-Host "Version: $($dll.VersionInfo.ProductVersion)"

# Checks: no install content, no personal paths.
# Symbol files of the referenced projects carry build paths and are no use to a player.
Get-ChildItem $OutDir -Recurse -File -Filter "*.pdb" | Remove-Item -Force
$bad = Get-ChildItem $OutDir -Recurse -File | Where-Object { $_.Extension -in ".mu", ".dds", ".mbm", ".assets", ".ksp", ".craft", ".sfs", ".wav", ".ogg", ".pdb" -or $_.Length -gt 200MB }
if ($bad) { throw "unexpected files in the build: $($bad.FullName -join ', ')" }
$needles = @($env:USERNAME, $env:COMPUTERNAME, $repo) | Where-Object { $_ }
foreach ($file in (Get-ChildItem $OutDir -Recurse -File | Where-Object { $_.Extension -in ".dll", ".json", ".cfg", ".exe", ".pck" })) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $ascii = [Text.Encoding]::ASCII.GetString($bytes)
    $utf16 = [Text.Encoding]::Unicode.GetString($bytes)
    foreach ($n in $needles) {
        if ($ascii.IndexOf($n, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $utf16.IndexOf($n, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            Write-Warning "$($file.Name) contains '$n'"
        }
    }
}
Write-Host "Build: $exe"
