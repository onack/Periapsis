#!/bin/sh
# Advisory reminders of the orchestrator's recurring rules (docs/plans/orchestrator-guide.md; plan 1518).
# POSIX counterpart of orchestrator-reminders.ps1 (ADR-015); same modes, same state, same output. See the .ps1 header.
# Usage: orchestrator-reminders.sh <usage|stop|prompt>   (hook payload on stdin)
# Never blocks: always exit 0, and an unreadable payload or response prints nothing (fail open).
# State folder: $PERIAPSIS_ORCH_DIR or ${TMPDIR:-/tmp}/periapsis-orchestrator:
#   cap.txt (today's weekly cap in percent, a bare number, default 100): printf 50 > "${TMPDIR:-/tmp}/periapsis-orchestrator/cap.txt"
#   orchestrator-<session>.marker (makes <session> an orchestrator; written by the usage mode, or by hand)
mode="${1:-usage}"
raw=$(cat 2>/dev/null) || exit 0
[ -n "$raw" ] || exit 0
dir="${PERIAPSIS_ORCH_DIR:-${TMPDIR:-/tmp}/periapsis-orchestrator}"
text=$(printf '%s' "$raw" | sed 's/\\"/"/g')
sid=$(printf '%s' "$text" | grep -o '"session_id"[ ]*:[ ]*"[^"]*"' | head -1 | sed 's/.*:[ ]*"//; s/"$//' | tr -cd 'A-Za-z0-9_-')
marker=""
[ -n "$sid" ] && marker="$dir/orchestrator-$sid.marker"
is_orch=0
[ -n "$marker" ] && [ -f "$marker" ] && is_orch=1

pct() { # $1 = extended regex that the window's object matches
    printf '%s' "$text" | tr '}' '\n' | grep -E "$1" | grep -o '"percentUsed"[ ]*:[ ]*[0-9.]*' | head -1 | sed 's/.*:[ ]*//'
}
rnd() { awk -v x="$1" 'BEGIN{printf "%d", x+0.5}'; }
lt() { awk -v a="$1" -v b="$2" 'BEGIN{exit !(a<b)}'; }

case "$mode" in
usage)
    weekly=$(pct 'Weekly[^"]*all models')
    five=$(pct '5-hour limit')
    ctx=""
    if printf '%s' "$text" | grep -q '"context"'; then
        ctx=$(printf '%s' "$text" | sed 's/.*"context"//' | grep -o '"percentUsed"[ ]*:[ ]*[0-9.]*' | head -1 | sed 's/.*:[ ]*//')
    fi
    [ -n "$weekly$five$ctx" ] || exit 0
    if [ -n "$marker" ] && [ ! -f "$marker" ]; then
        mkdir -p "$dir" 2>/dev/null && printf 'orchestrator' > "$marker" 2>/dev/null
    fi
    cap=100
    if [ -f "$dir/cap.txt" ]; then
        c=$(tr -d ' \r\n' < "$dir/cap.txt")
        case "$c" in ''|*[!0-9.]*) ;; *) lt 0 "$c" && cap="$c" ;; esac
    fi
    out=""
    if [ -n "$weekly" ]; then
        if lt "$weekly" "$cap"; then
            out="weekly $(rnd "$weekly") % < cap $(rnd "$cap") % -> START the next queued task (hitting the limit only pauses an agent; never hold back for margin)"
        else
            out="weekly $(rnd "$weekly") % >= cap $(rnd "$cap") % -> cap reached: start nothing new (running tasks may finish)"
        fi
    fi
    if [ -n "$five" ]; then
        if lt "$five" 80; then s="5-hour $(rnd "$five") % < 80 % -> ok"; else s="5-hour $(rnd "$five") % >= 80 % -> STOP starting work (stop all agents until the window resets)"; fi
        out="${out:+$out; }$s"
    fi
    if [ -n "$ctx" ]; then
        if lt "$ctx" 75; then s="context $(rnd "$ctx") % < 75 % -> ok"; else s="context $(rnd "$ctx") % >= 75 % -> HAND OVER now (guide section 6)"; fi
        out="${out:+$out; }$s"
    fi
    printf '{"hookSpecificOutput":{"hookEventName":"PostToolUse","additionalContext":"Orchestrator usage check: %s."}}\n' "$out"
    ;;
stop)
    [ "$is_orch" = 1 ] && echo 'Orchestrator: a slot is free; check get_usage and start the next queued task unless the owner said stop.'
    ;;
prompt)
    if [ "$is_orch" = 1 ]; then
        echo "- Orchestrator: use the weekly budget to the last percent of the day's cap; the limit only pauses agents."
        echo '- Orchestrator: hand over to a new session at 75 % context (guide section 6).'
        echo '- Orchestrator: do not pull or build in the main checkout unless the owner asks.'
        echo '- Orchestrator: report to the owner in plain language (what changed for them, what was not verified).'
    fi
    ;;
esac
exit 0
