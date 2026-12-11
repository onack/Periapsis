# Task 2279: FAR's save and exposure NREs

Plan: `docs/plans/2279-far-save-exposure.md`.

## Steps done

1. Read plans 2274 and 2276, and the known-bugs P2 FAR entry (deleted now: solved).
2. Measured the loading harness on origin/main: 5 NRE warnings (FAR save 3, exposure 2).
3. Probe (temporary, removed): the NRE's IL offset and the `MonoSingleton` statics at each catch. Found `shuttingDown=True` at the save NRE and a
   second `DisableAll` ahead of each NRE. The IL was read with a scratch reader (outside the repo).
4. Fix: the quit messages go to each object once; the mods quit only at the root's exit; `QuitMods` runs once per provider.
5. Harness after the fix: 0 NRE warnings, `passed: true`.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three result lines, all Passed:
  Data 1064 (0 failed), Sim 5475 (0 failed), ModHost.Native 694 (0 failed, 9 skipped).
- Unit tests for the stand-in fix: `modhost/Tests/QuitMessagesOnceTests.cs`, 2 passed.
- Harness `loading` before and after: see the plan's table.

## Not checked

- A player's session switch (start menu to a game and back) in the owner's game: the harness shows the NRE gone, not a player's run.
- The `.sfs` check asked for: the mod scenario nodes are in `modscenarios.cfg`, not the `.sfs` (see the plan's Open).
