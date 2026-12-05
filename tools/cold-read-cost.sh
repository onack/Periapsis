#!/usr/bin/env bash
# SPDX-License-Identifier: Apache-2.0
# Copyright 2026 Onack and the Periapsis contributors
# Times the first read of never-read files (plan 2174): one thread against N threads, for the DLLs and the .cfg files of a GameData folder.
# A copy has never been read, so its first read is the "cold" read (what an unzipped build or a mod set after an anti-virus cache clear pays per file; the latency overlaps
# across threads). The GameData folder is only read; the copies are removed at the end.
# Usage: tools/cold-read-cost.sh <GameData folder> [work folder] [threads]
set -euo pipefail
gamedata="${1:?usage: cold-read-cost.sh <GameData folder> [work folder] [threads]}"
workbase="${2:-${TMPDIR:-/tmp}}"
threads="${3:-16}"
[ -d "$gamedata" ] || { echo "no GameData folder at $gamedata" >&2; exit 2; }
work="$(mktemp -d "$workbase/cold-read-XXXXXXXX")"
trap 'rm -rf "$work"' EXIT

now_ms() { echo $(( $(date +%s%N) / 1000000 )); }

for kind in dll cfg; do
    make_copy() {
        local dir="$work/$kind-$1" i=0
        mkdir -p "$dir"
        while IFS= read -r -d '' f; do
            cp "$f" "$dir/${i}_$(basename "$f")"
            i=$((i + 1))
        done < <(find "$gamedata" -type f -iname "*.$kind" -print0)
        echo "$dir"
    }
    serial_dir="$(make_copy serial)"
    parallel_dir="$(make_copy parallel)"
    count="$(find "$serial_dir" -type f | wc -l | tr -d ' ')"
    t0="$(now_ms)"; find "$serial_dir" -type f -print0 | xargs -0 -n 1 -P 1 cat > /dev/null; serial=$(( $(now_ms) - t0 ))
    t0="$(now_ms)"; find "$serial_dir" -type f -print0 | xargs -0 -n 1 -P 1 cat > /dev/null; warm=$(( $(now_ms) - t0 ))
    t0="$(now_ms)"; find "$parallel_dir" -type f -print0 | xargs -0 -n 1 -P "$threads" cat > /dev/null; parallel=$(( $(now_ms) - t0 ))
    echo "$kind: $count files: first read 1 thread $serial ms, $threads threads $parallel ms; re-read 1 thread $warm ms (process start included per file)"
done
