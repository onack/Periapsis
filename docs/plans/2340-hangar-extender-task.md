# Task 2340: Hangar Extender widens our editor

Plan: `docs/plans/2340-hangar-extender.md`.

- [x] Stand-ins for the editor's limit objects and the engine members the DLL binds to (census: 0 missing, 0 blocked methods).
- [x] Host makes the limit objects at the editor scene's start, destroys them at its end, and reports `EditorLimits` as factors.
- [x] Sim relay `ExternalEditorLimits` / `IExternalModuleProvider.EditorLimits`.
- [x] Godot editor applies the factors to the camera's limits, the hall and the building's visibility; room defaults without a mod.
- [x] Tests `HangarExtenderFromDllTests` (install tier), negative control included.
- [x] Harness `editor-part-mods -mods-editor-limits`, with and without the mod, pictures at the farthest zoom.
- [x] Docs: compatibility note, docs/43, known-bugs, project plan.
