# Orchestrator guide

How to run a day of Periapsis work as the orchestrator: the owner tests and reports, you queue the work, delegate it to
agents in git worktrees, merge the results to `main`, and keep the owner's checkout fresh. Start each day with a new
session pointed at this file, so the orchestrator's own context stays small.

`AGENTS.md` loads automatically through `CLAUDE.md`, for agents too. Read `docs/plans/how-to-implement-a-plan.md`. This guide adds
only what the orchestrator does; it doesn't repeat those.

## 1. Start of the day

- Read `docs/plans/needs-mod-run.md` (open mod-test runs this machine can do; plan 2335). The rules are in `docs/43-mod-compatibility.md` section 6.

1. Ask the owner for **today's weekly-usage cap**, e.g. "today's max is 50 %", if they haven't given one.
2. Check usage with `get_usage`. Note the weekly percent and the 5-hour window.
3. Do not pull or build in the main checkout: the owner tests there and updates it themself (owner, 2026-11-07). Only when
   they ask: `git -C <repo> fetch -q`, then `git -C <repo> merge --ff-only origin/main`, then `dotnet build <repo>/godot`
   (plain `git pull` fails with "Cannot rebase onto multiple branches").
4. Read the open entries in `docs/plans/known-bugs.md` and the stubs in `docs/plans/backlog/`. They are the queue, except
   stubs marked as an idea, "later" or "not decided" in the stub or its README row: those wait for the owner's go
   (2026-10-31: pod Collect All was implemented from the queue and reverted).

## 2. Budget rules (hard)

- **Weekly cap:** keep starting tasks while weekly usage is below the owner's cap for the day. With no cap given, run until
  usage actually stops the work; the 100 % reading is not a stop (owner, 2026-11-07: "you can go above 100%"). After a
  weekly reset the day's cap is the pacing rule, not a question to the owner: the week starts Saturday 09:00 and day N may
  use up to N/7 of it (14 %, 29 %, 43 %, 57 %, 71 %, 86 %, 100 %); write it to the hooks' `cap.txt` (plan 1518). Tasks already running may
  finish past it. Never stop early "to leave margin"; the owner has corrected this more than once.
- **Use it to the last percent.** At 95, 98 or 99 % of the cap, still start the next task. Hitting the limit is harmless: a
  running agent only pauses and resumes after the reset, nothing is lost. "Only 2 % left" or "it might not finish" is never a
  reason to hold back (2026-11-06: stopped at 98 % with 12 h left, the owner asked why). The only things that stop new starts
  are the owner saying so and the 5-hour rule below.
- **5-hour window:** at **80 %** of the 5-hour window, stop all agents and start nothing until it resets.
- **Parallel agents:** at most **3** at once; the laptop struggles with more. Fill every free slot while the budget
  allows.
- **A time-critical task runs alone** (owner, 2026-11-28): an agent whose result is a timing (load time, frame cost,
  profiling, a before/after in ms) has the machine to itself. Start no other agent while it runs, and let running ones
  finish before starting it; other agents' builds and test runs skew its numbers.
- Check `get_usage` before every new start.
- **Reminder hooks (plan 1518, advisory only, never block).** `.claude/hooks/orchestrator-reminders.ps1` (`.sh` twin; tests
  `orchestrator-reminders.tests.ps1`) does three things. After each `get_usage` it prints a verdict per figure (weekly vs the
  day's cap: START or cap reached; 5-hour at 80 %: STOP; no context verdict since plan 2262). On a finished agent (`SubagentStop`) it says
  a slot is free. On each owner message (`UserPromptSubmit`) it prints a 4-line reminder of the budget, hand-over, main-checkout
  and plain-language rules. The last two run only in an orchestrator session, which is any session that has called `get_usage`
  (the hook drops `orchestrator-<session id>.marker` in the state folder at the first call; so the first prompt of a day carries
  no reminder). **Setting the day's cap:** when the owner gives one, write the bare number into `cap.txt` in the state folder,
  `%TEMP%\periapsis-orchestrator\cap.txt` on Windows (`${TMPDIR:-/tmp}/periapsis-orchestrator/cap.txt` elsewhere; the Write tool
  does it), e.g. `50`. Without the file the cap is 100 %. Write it again when the owner changes the cap.

## 3. When the owner reports something

The owner streams bugs and ideas while testing. For each one:
- **Write it down at once** in `docs/plans/known-bugs.md` (defects) or as a stub in `docs/plans/backlog/` (features).
  Include what they saw, the likely cause if you can tell, and the decided fix. Record owner design choices as such.
- If an agent is already working in that area, send the item to it with `SendMessage` instead of a new entry.
- Commit notes on a branch in a small notes worktree and let them collect (owner, 2026-10-22). Push them to `main` when
  there are enough, when the owner says so, or with a feature merge you are pushing anyway. An agent that needs an
  unpushed note gets its text in the brief.
- If the owner says "don't start anything today", only write notes.
- An agent whose push to `main` is refused by the permission check hands over a committed worktree. The orchestrator
  may push it (owner, 2026-10-23: the push rule keeps agents off `main`, not the orchestrator); run the diff-stat guard
  against a fresh `origin/main` first.
- Observations the owner leaves uncommitted in the main checkout are committed by the orchestrator from a fresh
  worktree (copy the files, re-apply index rows by hand rather than copying a whole stale file).
- Answer questions from the code when you can: a quick Grep or Read is cheaper than an agent.

### 3a. Bug reports on GitHub issues (owner, 2026-11-24)

The owner files bugs with the pause menu's Report bug button as issues on `KSP-Periapsis/Periapsis`. Use the GitHub CLI
(`gh`, signed in as the owner), not the browser:
1. **Read** `gh issue view <n> -R KSP-Periapsis/Periapsis --json title,body,assignees`. The attached `log.txt` is a
   private attachment: download it with `curl -sL -H "Authorization: token $(gh auth token)" -o <scratchpad>/i<n>/log.txt <url>`
   and count its `WARNING`/`ERROR` lines grouped (`sort | uniq -c`), not only the tail in the body. Compare the build
   (`Version:` line) with the branch tip: an error already fixed after that build is not new work.
2. **Start**: assign it to the owner (`gh issue edit <n> --add-assignee onack`) and set its status to
   In progress before the agent starts. The status (Todo, In progress, Done) is the button under the issue title, not a
   project field: `gh` cannot see it, so set it in the in-app browser (click the button, pick In progress). Put the issue number in the brief and the plan doc.
3. **Fix** as any other plan (sections 4 and 5). Other errors in the same log that are separate problems get their own
   plan; name them in the issue as a comment.
4. **Close** only when the owner confirms it is gone, or when the fix is verified by a harness run that reproduced it
   first: `gh issue close <n> --comment "<commit> (plan NNN): <cause and fix in one or two sentences>"`. If an error the
   issue showed remains with a new cause, say so and link the new issue instead of leaving it open silently.

## 4. Starting an agent

- Give each agent 1–3 closely related entries. Bigger batches make the agent's own context grow and cost more tokens
  per fix. Keep the groups apart by files, so two agents never edit the same area.
  Name what the others are working on, so the agent stays off it.
- Use `model: "sonnet"`, `run_in_background: true`, and the brief template in section 7.
- **Big refactors (renames, moves across many files) run alone** (owner, 2026-10-31): start one only when no other agent
  is running, and start nothing else until it has merged.
- Defaults: the original game's behaviour, values from install data or owner observations, guesses labelled `[H]`.
- **Fewer photo checks** (owner, 2026-10-31: "please less photo-tests"): by default ask for no screenshot at all; check by
  numbers. Ask for one only when the change is purely visual and the owner has to judge the look. Don't add extra
  bodies or views to a check the owner didn't ask for.
- **Visual checks:** one good image beats twenty poor ones (owner). Ask for a screenshot only when the result is visual,
  and then for one: a well-framed shot at normal quality showing the change, plus a "before" only when the difference
  needs comparing. Agents check everything else by numbers in the harness JSON, and open an image only when the
  numbers can't answer the question. Don't ask for shots at several resolutions or of every step.

## 5. When an agent reports

1. If it merged: leave the main checkout alone unless the owner asked for a pull and build (section 1).
2. Read the report critically. Check what was not run (full suite, harness, netstandard build) and say so to the owner.
   If a merge skipped `sim` netstandard2.1, build it yourself.
3. Tell the owner in a few lines: what changed for them, what wasn't verified, and any decision they need to make. Send
   one or two screenshots with `SendUserFile` when they show the change.
4. Fill the freed slot, budget allowing.
- "Waiting on its own background work" notices and leftover-timer notices need one short line or none. If an agent keeps
  sending timer notices after merging, stop it with `TaskStop`.
- When several merges have skipped the install-backed check, run `dotnet test <repo>/Periapsis.sln --filter "Tier=Install"`
  once yourself in the background with `PERIAPSIS_KSP_INSTALL` set. The install-free tests run on GitHub on every push
  (`.github/workflows/tests.yml`, plan 2265), so check the run there before pushing.
  **At night (22:00 to 07:00) skip the install-backed check** (owner, 2026-12-10): merge on the quick tier plus each agent's
  targeted tests, and use the freed CPU and memory for more agents (a full run's ModHost test host takes up to 30 GB).
  A scheduled task starts one install-backed run on main at 06:00 covering the night's merges, so it is done by 07:00; then go back to the daytime interval.
  An agent whose task is a full-run failure may still run the projects it fixes.
- After many merges, run a harness sweep like plans 460 and 497.

## 6. Long sessions: rely on compaction, keep the state note current (owner, 2026-12-10)

There is no context threshold for a handover any more (it was 50 %, then 75 %; dropped 2026-12-10 because
auto-compaction keeps a long session working). Compaction may blur or drop older chat, so nothing the orchestrator
needs may live only in the chat:
- Write an owner decision or answer at once into the repo (AGENTS.md, this guide, a plan, `owner-test-list.md`) or the
  orchestrator's memory.
- Write what you told a running agent (a decision, a changed scope) into the state note in the session's notes folder,
  and update the note after every merge (main's hash, running agents with worktree and branch, the queue).

**Merged branches (owner, 2026-12-10).** The orchestrator deletes a plan's local branch (`git branch -D`, its own
command) once that plan is merged, without asking. Check first that it really is merged: the plan's commit is on
`origin/main` (`git log origin/main --grep "^Plan NNN"` finds it after a fetch) and no running agent uses the branch.

A handover is still the owner's call or for a session that has lost track. Then:
1. Push any notes (known-bugs, backlog stubs, guide changes) so the queue lives in the repo, not in the session.
2. Write a short hand-over brief: running agents (plan number, worktree, what is left, their agent names for
   `SendMessage`), the open queue in order, owner decisions waiting for an answer, today's cap and current usage.
3. Start a new orchestrator session with `start_session` (initiation `user_asked` — this rule is the owner's standing
   request; context `fresh`) pointed at this guide plus the brief, and tell the owner in one line, with its link.
   Never `hand_off_to_session`: it forks this whole conversation, so the successor starts as full as this one
   (2026-12-09: a hand-off opened at 83 % context).
   Then pin the new orchestrator in the sidebar and unpin this session (`ccd_sidebar` `set_pinned`; owner, 2026-12-09).
4. Stop starting work here; let running agents finish and forward their reports to the new session, then stop.

## 7. Stopping

- When the owner asks to stop (reboot, meeting), `TaskStop` every agent. Unmerged work stays in their worktrees. Resume
  later with `SendMessage` to the same agent ("resume where you left off").
- At the end of the day, list what merged, what is mid-flight, and the open queue.

## 7. Brief template

```
Periapsis Godot head (repo <repo>: the main checkout, i.e. the folder the session starts in; write its absolute path into the brief). Follow AGENTS.md's "Agent working
rules", and follow docs/plans/how-to-implement-a-plan.md. The owner has pre-approved this; avoid permission prompts.

Command rules: Grep/Glob/Read/Edit/Write tools for all file work, ONLY inside your worktree (a hook refuses edits in the
main checkout). Each shell call is ONE command with absolute paths (git -C <path> ..., dotnet build/test <abs>, one
direct Godot launch, one copy command). No cd, &&, ;, heredocs, temp files, rm or scripts. Never pass -foreground.

Worktree: git -C <repo> worktree add -b NNN-<slug> C:\tmp\wNNN<x> origin/main (never under the scratchpad: the path is too long), then
copy the .nupkg files of <repo>/godot/.nuget-local into the worktree's godot/.nuget-local with one copy command. That
folder is tracked (it holds a README), so it always exists: copying the folder itself nests it as
godot/.nuget-local/.nuget-local (most agents did on 2026-10-22 and 2026-10-26); never stage a nested .nuget-local. Take the next free plan number
(check git log origin/main and docs/plans); renumber on a collision. Number plans one by one within your parity, odd or even (`docs/43-mod-compatibility.md` section 6, plan 2335), with no gaps (owner, 2026-11-01: from about
plan 800 orchestrators stepped by 10, then 100, to leave room for follow-up slices; that was a habit, not a rule). A follow-up slice of a
plan simply takes the next free number too. Every plan number that is merged has a plan doc (`docs/plans/NNN-<slug>.md`, plus its task
doc when the change is non-trivial), even a small fix: never brief an agent "no plan doc needed" (owner, 2026-11-01: plans 930 to 990
were merged with only commit messages, and the plans folder looked as if they did not exist). A one-file tweak too small for a plan takes no
plan number at all.

Task: <entries from known-bugs.md by title, "read each in full">, <owner decisions>, <tests wanted; at most one screenshot, only if visual>.
Other agents are working on <areas>; stay off them. Remove each fixed known-bugs entry.

Godot launches: Godot options first, then `--`, then the harness args (`-harness <scenario> -install <install> ...`); without
the `--` Godot ignores -harness and opens a visible start menu (2026-10-31). Always --audio-driver Dummy --max-fps 30.
Harness runs use temp -saves/-content-settings/-game-settings and low quality (unless visual).
Set PERIAPSIS_KSP_INSTALL for install-backed tests.

When done, merge to main yourself: squash from fresh origin/main, diff-stat guard, build sim net8.0 and netstandard2.1
plus godot, commit with "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>", push. Report concisely.
```

## 8. Useful paths and facts

- **Install (read-only):** for example `C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program`; pass the local path in `PERIAPSIS_KSP_INSTALL` and `-install`.
- **600-part benchmark craft:** `tools/bench/CPU Test 600 v23_5.craft`, a CurseForge shareable made for CPU testing. Its
  source and licence note are in `tools/bench/README.md`. Point `PERIAPSIS_BENCH_CRAFT` or `-craft` at it.
- **Reference launch distances (plan 1541):** since plan 1485 a harness frame is one physics tick at the default 30 Hz, so a plain `launch` reads Kerbal X **3887.1957 m**
  (264.7869 m/s) and CPU Test 600 with `PERIAPSIS_LAUNCH_STAGE_EVERY=2` **2525.2172 m** (111.4847 m/s). The old figures below are the 60 Hz step and come back with `-physics-hz 60`
  (measured 2026-11-07: 3896.5934 m and 2553.2867 m). Kerbal X by step: `-physics-hz 30` 3887.1957 m, `60` 3896.5934 m, `120` 3894.6635 m (the figures depend on the step, within 0.25 %,
  and do not converge monotonically: the old 3896.50 m was a 60 Hz reading, not a truth to approach). `48618c36` already read 3887.1957 m: the shift is plan 1485's step size (0.25 % and 1.1 %), not a regression.
  Old figures: Kerbal X `launch` 3896.50 m; CPU Test 600 with a stage every 2 s 2551.73 m (2585.14 m before plan 677's burning
  dropped stages, 2587.33 m before plan 639's separation collisions; plans 662 and 680 checked the changes are legitimate; plan 693's chute safety left it unchanged). Re-check them after physics or performance changes.
- **Full suite:** the install-free tests run on GitHub on every push (`tests.yml`, plan 2265), not on this machine. The local
  check is the Install tier (`--filter "Tier=Install"`); the whole suite took about 20 minutes when it was run here (before plan 2265;
  the Install tier alone is not timed yet). Long runs mean load, not a hang (plan 444).
- **Wiki values:** use them only when the owner opens a page in the browser pane. Read it with `get_page_text`, and label
  the values `[P]` with the URL.
- **Unity is frozen.** Godot is the only head worked on.
