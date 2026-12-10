# Advisory reminders of the orchestrator's recurring rules (docs/plans/orchestrator-guide.md; plan 1518).
# Usage: orchestrator-reminders.ps1 <usage|stop|prompt>   (hook payload on stdin)
#   usage : PostToolUse on mcp__ccd_session_mgmt__get_usage. Reads plan.windows[] ("5-hour limit", "Weekly ... all models",
#           percentUsed each) and context.percentUsed from the tool response and prints a verdict per figure as
#           additionalContext. It also marks this session as an orchestrator (only an orchestrator calls get_usage).
#   stop  : SubagentStop. Prints "a slot is free ..." (orchestrator sessions only).
#   prompt: UserPromptSubmit. Prints a 4-line reminder (orchestrator sessions only).
# Never blocks: always exit 0, and an unreadable payload or response prints nothing (fail open).
# State folder: $env:PERIAPSIS_ORCH_DIR or <temp>/periapsis-orchestrator (outside the repo):
#   cap.txt                     today's weekly cap in percent (a bare number, default 100). The orchestrator writes it when the
#                               owner gives one: Set-Content "$env:TEMP\periapsis-orchestrator\cap.txt" 50
#   orchestrator-<session>.marker  makes <session> an orchestrator; written by the usage mode, or by hand.
param([string]$Mode = 'usage')
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $payload = $null
    try { $payload = $raw | ConvertFrom-Json } catch { exit 0 }
    if ($null -eq $payload) { exit 0 }

    $dir = $env:PERIAPSIS_ORCH_DIR
    if ([string]::IsNullOrWhiteSpace($dir)) { $dir = Join-Path ([IO.Path]::GetTempPath()) 'periapsis-orchestrator' }
    $sid = ([string]$payload.session_id) -replace '[^A-Za-z0-9_-]', ''
    $marker = if ($sid) { Join-Path $dir "orchestrator-$sid.marker" } else { $null }
    $isOrch = ($marker -and (Test-Path -LiteralPath $marker))

    function Pct([string]$text, [string]$labelPattern) {
        # the object (text between braces) that holds the label, then its percentUsed
        foreach ($chunk in ($text -split '\}')) {
            if ($chunk -match $labelPattern) {
                $m = [regex]::Match($chunk, '"percentUsed"\s*:\s*([0-9]+(\.[0-9]+)?)')
                if ($m.Success) { return [double]::Parse($m.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
            }
        }
        return $null
    }

    switch ($Mode) {
        'usage' {
            $text = $raw -replace '\\"', '"'   # the response may be a JSON string inside the payload
            $weekly = Pct $text 'Weekly[^"]*all models'
            $five = Pct $text '5-hour limit'
            $ctx = $null
            $ci = $text.IndexOf('"context"')
            if ($ci -ge 0) {
                $m = [regex]::Match($text.Substring($ci), '"percentUsed"\s*:\s*([0-9]+(\.[0-9]+)?)')
                if ($m.Success) { $ctx = [double]::Parse($m.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
            }
            if ($null -eq $weekly -and $null -eq $five -and $null -eq $ctx) { exit 0 }
            if ($marker) {
                if (-not (Test-Path -LiteralPath $dir)) { [void](New-Item -ItemType Directory -Force -Path $dir) }
                if (-not (Test-Path -LiteralPath $marker)) { Set-Content -LiteralPath $marker -Value 'orchestrator' -Encoding ascii }
            }
            $cap = 100.0
            $capFile = Join-Path $dir 'cap.txt'
            if (Test-Path -LiteralPath $capFile) {
                $c = 0.0
                if ([double]::TryParse((Get-Content -LiteralPath $capFile -Raw).Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$c) -and $c -gt 0) { $cap = $c }
            }
            $lines = @()
            if ($null -ne $weekly) {
                $w = [math]::Round($weekly); $cp = [math]::Round($cap)
                if ($weekly -lt $cap) { $lines += "weekly $w % < cap $cp % -> START the next queued task (hitting the limit only pauses an agent; never hold back for margin)" }
                else { $lines += "weekly $w % >= cap $cp % -> cap reached: start nothing new (running tasks may finish)" }
            }
            if ($null -ne $five) {
                $f = [math]::Round($five)
                if ($five -ge 80) { $lines += "5-hour $f % >= 80 % -> STOP starting work (stop all agents until the window resets)" }
                else { $lines += "5-hour $f % < 80 % -> ok" }
            }
            if ($null -ne $ctx) {
                $x = [math]::Round($ctx)
                if ($ctx -ge 75) { $lines += "context $x % >= 75 % -> HAND OVER now (guide section 6)" }
                else { $lines += "context $x % < 75 % -> ok" }
            }
            $msg = "Orchestrator usage check: " + ($lines -join '; ') + "."
            ConvertTo-Json -Compress -InputObject ([ordered]@{ hookSpecificOutput = [ordered]@{ hookEventName = 'PostToolUse'; additionalContext = $msg } })
        }
        'stop' {
            if ($isOrch) { Write-Output 'Orchestrator: a slot is free; check get_usage and start the next queued task unless the owner said stop.' }
        }
        'prompt' {
            if ($isOrch) {
                Write-Output '- Orchestrator: use the weekly budget to the last percent of the day''s cap; the limit only pauses agents.'
                Write-Output '- Orchestrator: hand over to a new session at 75 % context (guide section 6).'
                Write-Output '- Orchestrator: do not pull or build in the main checkout unless the owner asks.'
                Write-Output '- Orchestrator: report to the owner in plain language (what changed for them, what was not verified).'
            }
        }
    }
} catch { }
exit 0
