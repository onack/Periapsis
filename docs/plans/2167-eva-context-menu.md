# 2167: the right-click menu of a person on EVA has too much in it

**Status:** owner's report 2026-12-03 (playing with all mods). Stage 1 (audit, below) and stage 2 for the three items the owner already decided are done on branch `2167-eva-context-menu`. Everything marked **owner's call** waits for the owner's answer; nothing else was removed.

## Problem (owner, 2026-12-03)

The part window of a person on EVA (right click on the person) lists far more than it needs to, and "Take data" shows twice. Decisions already made by the owner:

1. **Board** and **Grab ladder** are not menu entries: they are the board and ladder keys and their on-screen prompts only. (**decided**, done)
2. **Discard Sample**, **Discard Report** and similar per-result entries are not entries of their own: the Review window offers the discard (its Reset button). (**decided**, done)
3. **Take data** belongs on the craft's parts (a pod, an experiment, in reach of the person). It is not on the person's own menu. (**decided**, done)

## Stage 1: audit

### Method

New harness script `-harness science -science-script evamenu` (`ScienceCheck.EvaMenu.cs`): the person goes outside the Aeris 4A (or the Kerbal X with `-craft`), the script lists the action list (`GetAvailableActions`, id, label, enabled or why not) and the buttons the window draws for (a) the person's own window fresh, (b) holding one result, (c) holding two results (Surface Sample and EVA Report), (d) the Review window of a result, (e) the cockpit with the person beside it, (f) every part of the craft with the person beside it (identical lists are grouped), with a picture of each. Runs: the stock install alone, and the standard `-mods` list (modhost README, 60 entries, `PERIAPSIS_MODHOST_NATIVE=1`) on a writable copy of the owner's modded install, both on the Aeris 4A; the modded run again on the Kerbal X (pods, chutes, shields, ladders, dish, legs). The state before the change was run from a worktree of `origin/main` with only the harness files copied in. Line numbers are those of `main` at 76995357, before this branch.

What the original does is taken from the install's own `kerbalEVA.cfg` where it names a module (`ModuleScienceExperiment` three times: Take Surface Sample / EVA Report / Perform EVA Science, each with its discard and review names; `ModuleScienceContainer`; `ModuleEvaChute`; `KerbalEVA`), from plans 2123 and 2125 (the measured KSPEvent flags of the KAS events: `guiActiveUnfocused`, `externalToEVAOnly`, range 2 m) and, where marked **[H]**, from the original's known behaviour without a measurement here (the stock experiment module's `DeployExperiment`, `ReviewDataEvent` and `ResetExperiment` are `guiActive`; `CollectDataExternalEvent`, `ResetExperimentExternal`, `DeployExperimentExternal` are `guiActiveUnfocused` with `externalToEVAOnly`). No decompiled source was read.

### A. The person's own menu

Stock install and standard mod list gave the same rows, except row 14 (modded only). Rows 7 to 11 appear per held result; the state "two results" is what produced the owner's duplicate.

| # | Entry | Source | Original | Recommendation |
|---|---|---|---|---|
| 1 | Plant flag | our own: `DemoFreePlaySession.AddEvaActions`, `DemoFreePlaySession.Eva.cs:1091` (`ActionEvaPlantFlag`) | the person's own event, shown while on the ground; has a key (`crew.plant_flag`) | **decided: kept** (owner 2026-12-08; keeps its key) |
| 2 | Board | our own: `Eva.cs:1093` (`ActionBoard`, plan 358) | the board key and its prompt; the original's seat part shows a board event to a person in reach [H] | **decided: removed** (menu entry, its `ExecuteAction` case and the constant are gone; `Board()` and the prompt stay) |
| 3 | Jetpack on / off | our own: `Eva.cs:1095` (`ActionEvaToggleJetpack`) | the R key (`crew.toggle_jetpack`); the original also lists it in the person's window [H] | **decided: removed (keys only)** (owner 2026-12-08, plan 2176; entry, case and constant gone; `ToggleEvaJetpack` and the R key stay) |
| 4 | Helmet off / on | our own: `Eva.cs:1097` (`ActionEvaHelmet`, plan 395) | no key; a menu-only action | keep |
| 5 | Lamp on / off | our own: `Eva.cs:1098` (`ActionEvaLamp`) | the U key (`crew.eva_lamp`) | **decided: removed (keys only)** (owner 2026-12-08, plan 2176; entry, case and constant gone; `ToggleEvaLamp` and the U key stay) |
| 6 | Grab ladder / Let go of ladder | our own: `Eva.cs:1099` (`ActionEvaLadder`) | the F key (`crew.grab_ladder`); no on-screen ladder prompt exists today (the crew panel has none), so the ladder is key-only now: a prompt is a follow-up if the owner wants one | **decided: removed** (entry, case and constant gone; `GrabLadder`, `ReleaseLadder` and the key stay) |
| 7 | Open parachute / Cut parachute | our own: `Eva.cs:1102` (`ActionEvaChute`); module `ModuleEvaChute` on the person | the P key (`crew.eva_chute`) | **decided: kept** (owner 2026-12-08; keeps its key) |
| 8 | Take Surface Sample, EVA Report (run) | our own port of `ModuleScienceExperiment`: `AddScienceActions`, `ScienceRun.cs:962` (`ScienceRun:k`, label from the module's `experimentActionName`) | `DeployExperiment`, `guiActive` [H] | keep |
| 9 | Perform EVA Science, greyed "needs an EVA science kit" | same row, third `ModuleScienceExperiment` of `kerbalEVA.cfg`; drawn greyed all the time without a kit | shown with the experiment; hidden when `hideUIwhenUnavailable` says so, which `kerbalEVA.cfg` does not set | **decided: hidden while the person carries no kit** (owner 2026-12-08, plan 2177; shown and enabled with a kit); the person's own part window follows the same rule (plan 2186) |
| 10 | Review Sample / Review Report | our own: `ScienceRun.cs:965` (`ScienceReview:k`, only while a result is held) | `ReviewDataEvent`, `guiActive` [H] | keep (the way into the Review window) |
| 11 | **Take data** (once per held result: twice with two) | our own: `ScienceRun.cs:970` (`ScienceTake:k`, label from the module's `collectActionName`), enabled for `ScienceActor.Self` and `Outside` | `CollectDataExternalEvent` is `guiActiveUnfocused` + `externalToEVAOnly` [H]: an entry of the craft's part, not of the person's own | **decided: removed for the person** (kept for a person in reach of a craft's part; the Review window's Take button stays) |
| 12 | **Discard Sample / Discard Report** (`resetActionName`) | our own: `ScienceRun.cs:977` (`ScienceReset:k`, shown while the module is deployed or holds a result) | `ResetExperiment`, `guiActive` [H] | **decided: removed while a result is held** (the Review window's Reset button, `ScienceDialogButton.Reset`, is the discard); a deployed experiment with no result held still offers its reset |
| 13 | Review stored data (0), greyed "empty" | our own port of `ModuleScienceContainer`: `ScienceRun.cs:985` (`ScienceContainerReview`, shown to any actor while the part has a container) | `ReviewDataEvent` of the container; hidden while it holds nothing [H] | **decided for the person: hidden while empty** (owner 2026-12-08, plan 2186; the cockpit's row 19 is still the owner's call) |
| 14 | Inventory | the DLL of KIS (modded only): `External:21:e:ToggleInventoryEvent`, from `NativePart.Events` (`NativeModuleProvider.cs:6631`) | KIS's `ToggleInventoryEvent`, `guiActive` (the host passes `guiActive` events for the controlled part) | keep (a mod's own button, the host honours its flags). Note: our own window also draws the person's slots (plan 447) beside KIS's own inventory: two inventories, not one entry twice |

The person's window also shows an Inventory grid, Resources, Crew and Science sections above the Actions list. They are not entries and are not part of this plan.

### B. A craft's parts with a person in reach

Stock Aeris 4A and Kerbal X; the standard mod list added **no** entries to any of these parts (the Kerbal X's modded parts, ReStock's pod and chutes included, list the same rows). Rows are our own code throughout.

| # | Entry | Parts | Source | Original | Recommendation |
|---|---|---|---|---|---|
| 15 | Board | any part with a free seat | our own: `PartActions.cs:278` (plan 323, `WhyCannotBoardPart`) | the board key and prompt | **decided: removed** (the owner named "Board"; the pod's row was the same entry; `BoardPart` stays the prompt's path, tests call it directly) |
| 16 | Take data | cockpit, other containers (`ScienceContainerCollect`, `ScienceRun` partner `ScienceTake:k` on an experiment holding a result) | our own: `ScienceRun.cs:993`, `:970` | `CollectDataExternalEvent`, guiActiveUnfocused + externalToEVAOnly [H] | **decided: kept, once** (a test shows exactly one on the cockpit and exactly one on the thermometer holding a result; "off: no data" while the container is empty) |
| 17 | Store Experiments | cockpit | our own: `ScienceRun.cs:991` | `StoreDataExternalEvent`, external [H] | keep |
| 18 | Crew Report (run) | cockpit | our own: `ScienceRun.cs:962` | `DeployExperimentExternal`, external [H] | keep |
| 19 | Review Stored Data (0), greyed "empty" | cockpit | our own: `ScienceRun.cs:985` | hidden while empty [H] | owner's call (as row 13) |
| 20 | Discard (`ScienceReset:k`) on an experiment holding a result | experiments | our own: `ScienceRun.cs:977` | `ResetExperimentExternal`, external [H] | **decided: removed while a result is held** (Review window) |
| 21 | Control from here, greyed "board the craft to use this" | cockpit, pods, docking ports | our own: `PartActions.cs` (plan 1380); plan 581 rewrote "not controlled" to this text | `guiActive` only: not offered to a person outside [H] | **decided: hidden** (owner 2026-12-08, plan 2178) |
| 22 | Go EVA: name (greyed "not available") and Transfer crew: name (greyed) | a crewed pod, one pair per crew member | our own: `PartActions.cs` (`ActionGoEvaPrefix`, plan 535, `AddTransferCrewAction`, plan 758) | `guiActive` only [H] | **decided: hidden** while a person is outside (owner 2026-12-08, plan 2178) |
| 23 | Transfer resources, greyed | tanks, pods, shields | our own: plan 758 | `guiActive` only [H] | **decided: hidden** while a person is outside (owner 2026-12-08, plan 2178) |
| 24 | Lights on / off, greyed | pods, gear bays, ladder bay, docking port | our own: `ToggleLight` | `guiActive` only [H] | **decided: hidden** (owner 2026-12-08, plan 2178) |
| 25 | Activate engine, Thrust limit, Stage decoupler, Decouple here, Crossfeed, Arm / Deploy / Cut parachute, Deploy mode, Retract / Deploy gear, Steering, Direction, Undock here (all greyed "board the craft to use this") | engines, decouplers, chutes, legs, gear bays, ports | our own: `PartActions.cs` (plan 581's rewrite of "not controlled") | `guiActive` only: not offered to a person outside [H] | **decided: hidden** (owner 2026-12-08, plan 2178) |
| 26 | Extend ladder, Deploy antenna, Open (docking shield), panel / radiator / drill / bay toggles, enabled within reach, greyed "too far away" beyond | ladder bay, dish, ports, ... | our own: plan 581's `IsEvaReachableDeployAction` | the deployables the original lets an EVA reach (plan 581) | keep |

### C. The native host's flags (`NativePart.Events`, `NativeModuleProvider.cs:6631`)

The host filter is `e.active && (controlled ? e.guiActive : e.guiActiveUnfocused && (byPerson || !e.externalToEVAOnly))`. It honours `active` (an inactive event is never listed), `guiActive` for the controlled part (so the person's own menu gets no `guiActiveUnfocused`-only event: KAS's `KASLinkTargetKerbal`, all `externalToEVAOnly`, is not on the person's menu in the run), `guiActiveUnfocused` and `externalToEVAOnly` for another vessel (plan 2123: `externalToEVAOnly` events are for a person outside only), and `unfocusedRange` as the reach. Findings:

- **No attribute flag that hides an entry is ignored**, and no entry is shown twice: an event the session already offers as the experiment's own (`ScienceRole`) is held back, a part-level button a module also keeps is listed once (`NativeModuleProvider.cs:6644`), port controls a module supplies itself are removed (`IsPortDuplicate`). The only twice-shown row of the owner's report was the port's own `Take data` (rows 8 and 11 above), not a native event. **No host fix was needed.**
- Differences from the original that add entries, left as owner's call: an out-of-range `guiActiveUnfocused` event is **shown greyed** with "too far away" (the original hides it beyond `unfocusedRange` [H]); `guiActiveUncommand` is not read by the filter (it would add entries, so not touched); `requireFullControl` and a blank `guiName` are not read either.

### Summary of the audit

26 rows (14 in A, 12 in B). **Decided by the owner, done:** rows 2, 6, 11, 12 (person's menu), 15, 20 (craft parts), and row 16 confirmed once. **Keep:** rows 4, 8, 10, 14, 17, 18, 26 (and 1 with the recommendation to keep). **Owner's call:** rows 1, 3, 5, 7 (have keys), 19 (greyed empty, cockpit). Rows 9 and 13 for the person decided, plan 2186. **Rows 21 to 25 decided by the owner 2026-12-08, hidden (plan 2178):** the greyed "board the craft to use this" rows on the craft's parts, with the Go EVA / Transfer rows, are not offered to a person outside. **Host bugs found: none.**

## Stage 2: changes (the decided items only)

- `sim/Presentation/DemoFreePlaySession.Eva.cs` (`AddEvaActions`): no Board and no Grab ladder / Let go of ladder entry. `PartActions.cs`: the pod's Board row, the `ActionBoard` and `ActionEvaLadder` constants and their `ExecuteAction` cases are removed; `Board()`, `BoardPart`, `WhyCannotBoard`, `GrabLadder` and `ReleaseLadder` stay (keys, prompts, tests).
- `DemoFreePlaySession.ScienceRun.cs` (`AddScienceActions`): the Take data row is offered to a person outside only (`ScienceActor.Outside`), not to `Self`; the reset row (Discard Sample, Discard Report) is offered only while the module is deployed and holds no result. The Review window already had Reset and Take data (`DialogButtons`), unchanged.
- Harness: `ScienceCheck.EvaMenu.cs` (new script `evamenu`); the `kits` script's window check now reads "Review data, no Reset entry" and presses Reset in the review dialog; the eva `controls` and `collide` checks read "no Board / ladder entry" and board through the key's session call.
- Host fixes: none (see C).

## Tests

- `EvaControls358Tests.The_person_menu_offers_flag_jetpack_helmet_lamp_and_parachute_but_not_board_or_ladder` (the whole list, exact order); `The_menu_jetpack_entry_flips_the_switch_and_the_board_key_is_refused_far_from_the_hatch`.
- `EvaVesselCollision323Tests.A_person_beside_the_pod_can_board_it_without_a_window_entry_and_the_prompt_rule_agrees`; `EvaActionsPerf464Tests` (no Board row on the person).
- `EvaPartWindow581Tests.Install_PersonHoldingTwoResults_HasNoTakeOrDiscardEntries_TheReviewWindowOffersThem` and `Install_CraftPartShowsTakeDataOnce_AndNoDiscardEntry_ToAPersonInReach` (install-backed).

## Outcome

Tests: the quick tier prints three `Passed!` lines (Data 1395, Sim 6359, ModHost 669; 0 failed); the targeted Science, Eva, PartWindow, PartAction and Board classes: 526 passed, 1 skipped, 0 failed. Harness (stock install, `--max-fps 30`, temp saves): `-harness science -science-script kits` 39 of 39 checks (it was 39 before; the container check needed its window shown again now that the pod window no longer rebuilds when the Board row appears); `-harness eva -eva-script collide` with a one-part pod: all steps pass; `-eva-script controls`: the person's-menu step passes, `jetpackStartsOff` and `jump` fail the same way on `origin/main` (not touched here). The localisation strings of the three removed texts (Board, Grab ladder, Let go of ladder) are gone from all seven tables (`OwnTextTests` checks it). 0 build warnings.

Pictures (sun 80 degrees, 1280x720, the person holding a Surface Sample and an EVA Report): `C:/tmp/2167-shots/person-menu-before.png` and `person-menu-after.png`, `review-window-after.png`, `pod-menu-before.png` and `pod-menu-after.png`. Before: Plant flag, Board, Jetpack, Helmet, Lamp, Grab ladder, Open parachute, the two runs, two Review, two Take data, two Discard rows. After: Plant flag, Jetpack, Helmet, Lamp, Open parachute, the two runs (greyed, results held), two Review rows, Perform EVA Science (greyed), Review stored data (greyed). The Review window keeps Keep, Transmit, Reset and Take data. The cockpit with the person beside it shows Take data once.
