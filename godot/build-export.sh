#!/usr/bin/env bash
# SPDX-License-Identifier: Apache-2.0
# Copyright 2026 Onack and the Periapsis contributors
#
# Export the Godot head as a runnable build (plan 650). Linux and macOS counterpart of build-export.ps1.
# Runs the double-precision editor (GODOT_BIN, from build-engine.sh) headless with the host's preset and the
# double-precision template from build-export-templates.sh. The C# project is built by the export in its release
# configuration, so the build carries plan 641's calendar version; this prints it.
#
# Usage: godot/build-export.sh <out-dir outside the repo, new or empty> <template-dir> [template-version]
# NOT EXERCISED on the machine this was written on (Windows): treat the first run on each platform as a check.
set -euo pipefail

out_dir="${1:?out dir required}"
template_dir="${2:?template dir required}"
template_version="${3:-4.7.2.stable.mono.double}"
godot_project="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(dirname "$godot_project")"
godot_bin="${GODOT_BIN:?set GODOT_BIN to the double-precision editor from build-engine.sh}"

case "$(basename "$godot_bin")" in
    *double*) ;;
    *) echo "$godot_bin is not a double-precision build; stock binaries and templates are single-precision and must not be used" >&2; exit 1 ;;
esac
mkdir -p "$out_dir"
out_dir="$(cd "$out_dir" && pwd)"
case "$out_dir/" in "$repo"/*) echo "out dir must be outside the repository" >&2; exit 1 ;; esac
[ -z "$(ls -A "$out_dir")" ] || { echo "out dir $out_dir is not empty; use a fresh folder" >&2; exit 1; }

case "$(uname -s)" in
    Linux*)
        preset="Linux"; template_file="linux_release.x86_64"; output="$out_dir/Periapsis.x86_64"
        data_root="${XDG_DATA_HOME:-$HOME/.local/share}/godot/export_templates" ;;
    Darwin*)
        preset="macOS"; template_file="macos.zip"; output="$out_dir/Periapsis.zip"
        data_root="$HOME/Library/Application Support/Godot/export_templates" ;;
    *) echo "unsupported host: $(uname -s); use build-export.ps1 on Windows" >&2; exit 1 ;;
esac

[ -f "$template_dir/$template_file" ] || { echo "no template at $template_dir/$template_file; run build-export-templates.sh" >&2; exit 1; }
# The editor looks for templates in its data folder, by version. Only our own double-precision file goes there.
mkdir -p "$data_root/$template_version"
cp "$template_dir/$template_file" "$data_root/$template_version/$template_file"
# The export checks for the debug template too, though only the release one is used: it gets the release file.
[ "$preset" != "Linux" ] || cp "$template_dir/$template_file" "$data_root/$template_version/linux_debug.x86_64"

# Plan 2173: the export's C# build takes the version from `git status`, and the editor's import writes .uid/.import files into the tree
# (a "-dirty" build is never offered an update). Import first and refuse a tree that the import changed: the files it makes are committed.
"$godot_bin" --headless --path "$godot_project" --import
if [ "$(git -C "$repo" rev-parse --is-inside-work-tree 2>/dev/null || true)" = "true" ]; then
    changed="$(git -C "$repo" status --porcelain --untracked-files=all)"
    if [ -n "$changed" ]; then
        echo "the working tree is not clean after the import, so the build would read -dirty (commit the generated .uid/.import files):" >&2
        echo "$changed" >&2
        exit 1
    fi
    echo "tree clean after import"
fi

"$godot_bin" --headless --path "$godot_project" --export-release "$preset" "$output"
[ -e "$output" ] || { echo "export wrote no $output" >&2; exit 1; }
# The macOS export is a zip holding Periapsis.app; unpack it so the checks below see the files (ditto keeps the bundle's attributes).
if [ "$preset" = "macOS" ]; then
    ditto -x -k "$output" "$out_dir"
    rm "$output"
    output="$out_dir/Periapsis.app"
fi

dll="$(find "$out_dir" -name Periapsis.Godot.dll | head -n 1)"
[ -n "$dll" ] || { echo "the build holds no Periapsis.Godot.dll: the export's C# project build failed (the engine still exits 0)" >&2; exit 1; }
echo "Assembly: $dll (the version is in the log's first line and on every screen)"

# Symbol files of the referenced projects carry build paths and are no use to a player.
find "$out_dir" -name '*.pdb' -type f -delete
# Checks: no install content, no personal paths.
if find "$out_dir" \( -name '*.mu' -o -name '*.dds' -o -name '*.mbm' -o -name '*.assets' -o -name '*.ksp' -o -name '*.craft' -o -name '*.sfs' -o -name '*.wav' -o -name '*.ogg' -o -name '*.pdb' \) | grep -q .; then
    echo "unexpected files in the build" >&2; exit 1
fi
for needle in "$USER" "$(hostname)" "$repo"; do
    [ -n "$needle" ] || continue
    if grep -rIl -F -- "$needle" "$out_dir" >/dev/null 2>&1; then echo "WARNING: text files of the build contain '$needle'" >&2; fi
done
echo "Build: $output"
