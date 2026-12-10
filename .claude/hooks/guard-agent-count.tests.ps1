# Tests for guard-agent-count.ps1. Run: powershell -NoProfile -File .claude/hooks/guard-agent-count.tests.ps1
$hook = Join-Path $PSScriptRoot 'guard-agent-count.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ("agent-guard-test-" + [guid]::NewGuid().ToString('N'))
$env:PERIAPSIS_AGENT_SESSION_DIR = Join-Path $root 's1'
$env:PERIAPSIS_ALLOW_AGENTS = ''
$env:PERIAPSIS_AGENT_HOUR = '12'
$fail = 0
function Run([string]$mode, [string]$stdin) {
    $stdin | powershell -NoProfile -ExecutionPolicy Bypass -File $hook $mode 2>$null | Out-Null
    return $LASTEXITCODE
}
function Check([string]$name, $got, $want) { if ($got -ne $want) { Write-Output "FAIL $name expected $want got $got"; $script:fail++ } }
function Pre { Run 'pre' (@{ tool_name = 'Agent'; tool_use_id = 'x'; tool_input = @{ description = 'new' } } | ConvertTo-Json -Compress) }
# One agent record: $finished writes "finished":true; $ageMin sets the log's last write.
function Agent([string]$session, [string]$id, [bool]$finished, [int]$ageMin, [bool]$noMeta = $false) {
    $dir = Join-Path (Join-Path $root $session) 'subagents'
    [void](New-Item -ItemType Directory -Force -Path $dir)
    $log = Join-Path $dir "agent-$id.jsonl"
    Set-Content -LiteralPath $log -Value '{}' -Encoding utf8
    (Get-Item -LiteralPath $log).LastWriteTimeUtc = [DateTime]::UtcNow.AddMinutes(-$ageMin)
    if (-not $noMeta) {
        $meta = [ordered]@{ description = "d$id" }
        if ($finished) { $meta.finished = $true }
        Set-Content -LiteralPath (Join-Path $dir "agent-$id.meta.json") -Value ($meta | ConvertTo-Json -Compress) -Encoding utf8
    }
}

Check 'no folder allows' (Pre) 0
Agent 's1' 'a1' $false 1; Agent 's1' 'a2' $false 2
Check 'two running allow' (Pre) 0
Agent 's2' 'b1' $false 0; Agent 's2' 'b2' $false 0; Agent 's2' 'b3' $false 0
Check 'another session''s agents do not count' (Pre) 0
Agent 's1' 'a3' $false 0
Check 'three running in this session deny' (Pre) 2
Agent 's1' 'a2' $true 0
Check 'finished agent frees slot' (Pre) 0
Agent 's1' 'a2' $false 45
Check 'stopped agent (quiet 45 min, never finished) frees slot' (Pre) 0
Agent 's1' 'a4' $false 0 $true
Check 'log without meta counts' (Pre) 2
$env:PERIAPSIS_ALLOW_AGENTS = '5'
Check 'override allows' (Pre) 0
$env:PERIAPSIS_ALLOW_AGENTS = ''
$env:PERIAPSIS_AGENT_HOUR = '23'
Check 'night limit 6 allows a fourth' (Pre) 0
$env:PERIAPSIS_AGENT_HOUR = '6'
Check 'early morning is still night' (Pre) 0
$env:PERIAPSIS_AGENT_HOUR = '7'
Check '07:00 is day again' (Pre) 2
$env:PERIAPSIS_AGENT_HOUR = '12'
Set-Content -LiteralPath (Join-Path (Join-Path (Join-Path $root 's1') 'subagents') 'agent-a4.meta.json') -Value '{not json' -Encoding utf8
Check 'corrupt meta still counts' (Pre) 2
Check 'malformed pre refused' (Run 'pre' 'not json') 2
Check 'post is a no-op' (Run 'post' 'not json') 0
Check 'stop is a no-op' (Run 'stop' '{}') 0
$env:PERIAPSIS_AGENT_SESSION_DIR = ''
Check 'no transcript path allows' (Run 'pre' '{"tool_name":"Agent"}') 0
Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
if ($fail -eq 0) { Write-Output 'all passed' }
exit $(if ($fail) { 1 } else { 0 })
