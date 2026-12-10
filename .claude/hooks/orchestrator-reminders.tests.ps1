# Tests for orchestrator-reminders.ps1 and its .sh counterpart. Run: powershell -NoProfile -File .claude/hooks/orchestrator-reminders.tests.ps1
# The .sh runs too when a POSIX sh with grep/sed/awk is found (Git for Windows' bash, or bash/sh on PATH outside System32).
$dirHooks = $PSScriptRoot
$orch = Join-Path ([IO.Path]::GetTempPath()) ("orch-test-" + [guid]::NewGuid().ToString('N'))
$env:PERIAPSIS_ORCH_DIR = $orch
$fail = 0
function Check([string]$name, [bool]$ok, [string]$detail) { if (-not $ok) { Write-Output "FAIL $name $detail"; $script:fail++ } }

$runners = @()
$runners += , @('ps1', { param($mode, $stdin) $stdin | powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dirHooks 'orchestrator-reminders.ps1') $mode 2>$null })
$bash = $null
foreach ($c in @('C:\Program Files\Git\bin\bash.exe', 'C:\Program Files (x86)\Git\bin\bash.exe')) { if (Test-Path -LiteralPath $c) { $bash = $c; break } }
if (-not $bash) { $g = Get-Command bash -ErrorAction SilentlyContinue; if ($g -and $g.Source -notmatch 'System32') { $bash = $g.Source } }
if ($bash) {
    $shPath = (Join-Path $dirHooks 'orchestrator-reminders.sh') -replace '\\', '/'
    $runners += , @('sh', { param($mode, $stdin) $stdin | & $bash $shPath $mode 2>$null }.GetNewClosure())
} else { Write-Output 'note: no bash found, the .sh counterpart was not tested' }

function Usage([string]$session, $five, $weekly, $ctx, [bool]$asString) {
    $resp = [ordered]@{ plan = [ordered]@{ windows = @(
                [ordered]@{ label = '5-hour limit'; percentUsed = $five },
                [ordered]@{ label = ('Weekly ' + [char]0xB7 + ' all models'); percentUsed = $weekly }) }
        context = [ordered]@{ percentUsed = $ctx } }
    if ($asString) { $resp = ConvertTo-Json -Depth 10 -Compress -InputObject $resp }
    ConvertTo-Json -Depth 10 -Compress -InputObject ([ordered]@{ session_id = $session; hook_event_name = 'PostToolUse'; tool_name = 'mcp__ccd_session_mgmt__get_usage'; tool_response = $resp })
}
function Msg($out) { $t = ($out | Out-String).Trim(); if (-not $t) { return '' }; try { return (ConvertFrom-Json $t).hookSpecificOutput.additionalContext } catch { return "UNPARSEABLE: $t" } }

foreach ($r in $runners) {
    $n = $r[0]; $run = $r[1]
    if (Test-Path -LiteralPath $orch) { Remove-Item -LiteralPath $orch -Recurse -Force }

    # no marker yet: prompt and stop print nothing
    Check "$n prompt before marker" ([string]::IsNullOrWhiteSpace(($run.Invoke('prompt', '{"session_id":"s1"}') | Out-String))) ''
    Check "$n stop before marker" ([string]::IsNullOrWhiteSpace(($run.Invoke('stop', '{"session_id":"s1"}') | Out-String))) ''

    # usage: defaults (cap 100), weekly 98, 5-hour 82, context 77
    $m = Msg ($run.Invoke('usage', (Usage 's1' 82 98 77 $false)))
    Check "$n weekly start" ($m -match 'weekly 98 % < cap 100 % -> START') $m
    Check "$n 5-hour stop" ($m -match '5-hour 82 % >= 80 % -> STOP') $m
    Check "$n context handover" ($m -match 'context 77 % >= 75 % -> HAND OVER') $m
    # the response given as a JSON string (escaped quotes) reads the same
    $m = Msg ($run.Invoke('usage', (Usage 's1' 30 40 10 $true)))
    Check "$n string response weekly" ($m -match 'weekly 40 % < cap 100 %') $m
    Check "$n 5-hour ok" ($m -match '5-hour 30 % < 80 % -> ok') $m
    Check "$n context ok" ($m -match 'context 10 % < 75 % -> ok') $m

    # cap file
    New-Item -ItemType Directory -Force -Path $orch | Out-Null
    Set-Content -LiteralPath (Join-Path $orch 'cap.txt') -Value '50' -Encoding ascii
    $m = Msg ($run.Invoke('usage', (Usage 's1' 10 60 10 $false)))
    Check "$n cap reached" ($m -match 'weekly 60 % >= cap 50 % -> cap reached') $m
    $m = Msg ($run.Invoke('usage', (Usage 's1' 10 49 10 $false)))
    Check "$n under cap" ($m -match 'weekly 49 % < cap 50 % -> START') $m
    Set-Content -LiteralPath (Join-Path $orch 'cap.txt') -Value 'junk' -Encoding ascii
    $m = Msg ($run.Invoke('usage', (Usage 's1' 10 60 10 $false)))
    Check "$n bad cap falls back to 100" ($m -match 'cap 100 %') $m

    # the usage call marked s1 as an orchestrator
    $p = ($run.Invoke('prompt', '{"session_id":"s1"}') | Out-String)
    Check "$n prompt four reminders" (([regex]::Matches($p, '(?m)^- ')).Count -eq 4) $p
    Check "$n prompt mentions hand over" ($p -match '75 % context' -and $p -match 'main checkout' -and $p -match 'plain language' -and $p -match 'last percent') $p
    $s = ($run.Invoke('stop', '{"session_id":"s1"}') | Out-String)
    Check "$n stop slot message" ($s -match 'a slot is free') $s
    # another session is not an orchestrator
    Check "$n other session silent" ([string]::IsNullOrWhiteSpace(($run.Invoke('prompt', '{"session_id":"s2"}') | Out-String))) ''

    # fail open on unreadable input: no output (the exit code is checked for ps1 below)
    foreach ($bad in @('', 'not json', '{"session_id":"s1"}')) {
        $o = ($run.Invoke('usage', $bad) | Out-String)
        Check "$n usage unreadable '$bad'" ([string]::IsNullOrWhiteSpace($o)) $o
    }
    Check "$n prompt malformed" ([string]::IsNullOrWhiteSpace(($run.Invoke('prompt', 'not json') | Out-String))) ''
}

'not json' | powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dirHooks 'orchestrator-reminders.ps1') usage 2>$null | Out-Null
Check 'ps1 exit 0 on garbage' ($LASTEXITCODE -eq 0) "exit $LASTEXITCODE"
if ($bash) {
    'not json' | & $bash ((Join-Path $dirHooks 'orchestrator-reminders.sh') -replace '\\', '/') usage 2>$null | Out-Null
    Check 'sh exit 0 on garbage' ($LASTEXITCODE -eq 0) "exit $LASTEXITCODE"
}
if (Test-Path -LiteralPath $orch) { Remove-Item -LiteralPath $orch -Recurse -Force }
if ($fail -eq 0) { Write-Output 'all passed' }
exit $(if ($fail) { 1 } else { 0 })
