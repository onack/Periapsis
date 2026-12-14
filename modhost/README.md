# modhost/ — hosting mods' own code

Two things live here:

- **The plugin host** (plan 288, the files at this folder's root, `Periapsis.ModHost`): loads plugins written *for Periapsis*
  against `api/` into collectible load contexts.
- **The native mod DLL layer** (plan 1610, ADR-020, experimental branch `experimental-native-modssupport` only): runs mods written
  for the original game *from their own compiled DLLs*, by giving them stand-in assemblies with the names they bind to.

Plan 1728: the hand-written per-mod ports under `mods/` (ADR-019) were removed; the native layer is now the only support for those mods, and
the `mods/...` paths named in the plan entries below are history. Plan 1781: the layer is on by default (`PERIAPSIS_MODHOST_NATIVE=0` turns it
off). The Godot head sets `ExternalModules.Provider` (`sim/World/ExternalModules.cs`, the one hook in the
core, plan 1611) to `Runtime/NativeModuleProvider` when a mod is enabled: its folders are the enabled mod set (`NativeModuleProvider.ResolveFolders`;
`PERIAPSIS_MODHOST_NATIVE_MODS` replaces that list for a run, and nothing is installed when neither gives a folder). A part of the controlled vessel
whose MODULE names a class in a loaded DLL runs that class (a DLL that fails to load is logged and the others still run); its experiment run/reset come from the part window and
action groups, its result is stored in the session's science state, its MODULE node in the save (`PERIAPSIS_EXTERNAL_MODULES`). The head sees
the stand-in assemblies only under an extern alias (their global types would shadow ours).

Plan 1730: planet packs and the visual mod's overlays come back through the native host only, in `Bodies/` (`Periapsis.ModHost.Native.Bodies`,
an engine-free data project): the readers of the Kopernicus system node (bodies, orbits, atmospheres, science values, terrain terms, surfaces,
asteroid fields) and of EVE's cloud, night-light and texture nodes. They implement the core's `IBodySystemSource` and `IBodyOverlaySource`,
registered by `NativeBodySources` (`Runtime/`) when `PERIAPSIS_MODHOST_NATIVE=1` through the core's `BodySystemSources.Register` and
`BodyOverlays.Register`. No mod DLL runs for them: the loaders that build the bodies are not run (plan 1730 "Options considered").

Plan 1612: not only the controlled vessel but every craft within 2.5 km runs its DLL modules (one stand-in vessel each, floating origin at the
active one); the world mirrors the sim's clock, warp, latitude/longitude, part poses, the bodies and their orbits; Flight-scene addons start on the
first step; a DLL module's own events and actions are part-window buttons (`External:<id>`) and action-group actions, and the port's duplicate
controls on that part are hidden (the port's behaviour of a supplied module stays idle); resource requests are answered from the mirror and applied
to the vessel's tanks. Proven on DMagic and on Near Future Electrical's `DischargeCapacitor` (`PERIAPSIS_MODHOST_NATIVE_MODS=DMagicOrbitalScience,NearFutureElectrical`).

Plan 1614: the part window shows a DLL module's readouts, sliders (`UI_FloatRange`) and switches (`UI_Toggle`), and an edit sets the module's field
(`onFieldChanged` runs); the editor offers its actions for action groups and the craft file keeps them; its `AddThermalFlux` heats the part in our thermal
model and the part reads our temperature; a vessel switch keeps each stand-in vessel; crafts beyond the load range are unloaded stand-ins whose
`protoVessel` holds their DLL modules' saved nodes.

Plan 1615: the converter base classes (`BaseConverter`, `ModuleResourceConverter`, `ConversionRecipe`, `FloatCurve`, `ModuleCoreHeat`, `Stubs/Assembly-CSharp/Converters.cs`)
run Near Future Electrical's fission reactor from its DLL (fuel use equals config rate x power x time; its core warms; its generator charges), and the
stand-in `ModuleResourceConverter` runs the stock fuel cell equal to our port within 0.1 % (`StandInStockModules`, a comparison seam). The part's model objects
are built from its `.mu` files (names, poses, a `MeshRenderer`/`Material` where a mesh is drawn, lights), so DMagic's seismic hammer and pod start, arm and are
scored by DMagic's own handler: 0.400 alone and 0.578 with an armed pod 100 m away, our port 0.400 and 0.578. Mod code runs under the invariant culture (a
comma-decimal machine read DMagic's `0.4` as 0). A component's `name` is its object's. The editor's part window lists a DLL module's `guiActiveEditor`
fields. Stand-in assembly `UnityEngine.InputLegacyModule` (nothing is ever pressed).

Plan 1616: the hammer's thump reaches our ground (a plane through the landed vessel's lowest point, measured from the assembly origin) and files its result:
24 alone and 34.65 with an armed pod 100 m away, equal to the port; the stand-in's biome lookup works in degrees and gives the map biome under the pad (DMagic
names a seismic subject from the map). A DLL module's editor slider or switch is drawn in the editor's part window; an edit runs in the DLL module, its saved
MODULE node is kept with the part (`ModuleSupport.ExternallyKept` while a provider runs), written into the `.craft` and loaded into the flight's module
(`ExternalPartRequest.CraftModules`). Near Future Electrical's reactor shows its readouts and sliders in the part window (its IMGUI control window is not drawn).
The Godot `-harness science -science-script dmagic` passes with both mods, with DMagic only, with the layer off and on an install without Near Future Electrical.

Plan 1617: a mod's immediate-mode windows (OnGUI) run: the stand-in GUI (`UnityEngine.IMGUIModule`) records every call into a window model (`sim/World/ExternalGui.cs`,
`IExternalModuleProvider.GuiWindows`/`GuiInput`), the Godot HUD draws it (`ExternalGuiLayer`) and sends clicks, slider drags, typing, scrolling and window drags back;
a control is answered by its draw order in its window. Near Future Electrical's reactor control window is drawn from its DLL and its controls reach the reactor. The
stand-in world's axes are the active vessel's assembly frame (bodies and other vessels placed through the attitude), so a direction from a part to a body is the sim's;
the home body is the session's. Near Future Solar's curved panel runs from NearFutureSolar.dll and charges equal to the port (within 0.01 %), whose stock solar
equivalent then stays out of the session.

Plan 1619: a part's title reaches a mod in the chosen language (`Localizer` also has `GetStringByTag`/`TryGetStringByTag`/`CurrentLanguage`), so mod windows show
no tags. The stock toolbar stand-in (`ApplicationLauncher`) becomes Ready after the first flight step and keeps the mods' buttons; `IExternalModuleProvider.ToolbarButtons`/
`ToolbarPress` carry them to the head, whose tool rail shows them with the mods' pictures (Near Future Electrical's capacitor window opens only from there). Text fields
keep a cursor (`ExternalGuiTextEdit`); the Godot layer clips scroll views at their viewport and brings a new or clicked window to the front. Harness:
`-harness editor-part-mods -mods-dll-slider` drags the capacitor's DLL slider in the editor and checks the saved craft.

Plan 1620: `NativeLoadCensus` loads every DLL of a corpus into one context and counts, per DLL, the types that load, the methods the JIT compiles
(`RuntimeHelpers.PrepareMethod`, nothing run) and the member references into a stand-in that the stand-ins lack (from the DLL's metadata, as `modsigs`
reads it), ranked by how many DLLs reference each; `ModLoadCensusTests` prints it (`PERIAPSIS_CENSUS_OUT=<file>` writes the full list). The stand-ins it
ranked highest were added (`Stubs/Assembly-CSharp/Loader.cs`, `UniLinq.cs`, `Vector3d` maths, `Color32`, `Vector4`, `Screen`, `Random`, 20 events). Scenes:
`IExternalModuleProvider.EnterScene(ExternalScene)` ends the scene before (scenario modules save, addons not kept by `DontDestroyOnLoad` go, the toolbar is torn
down) and starts the next (scenario modules load their node, the scene's addons start, the toolbar is Ready); the flight's first step enters the flight scene;
`SceneStep` ticks the space centre and editor. `[KSPScenario]` modules are kept in the game's `modscenarios.cfg` (`SaveScenarios`/`LoadScenarios`). The Godot
hub and editor show a mod layer (`Ui/ExternalSceneHost`: toolbar buttons with hover, IMGUI windows). Fourth mod: Near Future Spacecraft's cabin-light colour
changer from NearFutureUtils.dll equals the port. Harness: `-harness editor-part-mods -mods-scene-toolbar` (`PERIAPSIS_MODHOST_NATIVE_MODS=DynamicBatteryStorage`).

Plan 1621: the census counts references into every game-side assembly (`Assembly-CSharp*`, `UnityEngine*`), stood in for or not, with one `ASSEMBLY` line each.
Engine stand-ins (`Stubs/Assembly-CSharp/Engines.cs`: `ModuleEngines`, `ModuleEnginesFX`, `MultiModeEngine`, `ModuleRCS`, `ModuleRCSFX`, `Propellant`) run our sim's
engine rule and report thrust and propellant draw without drawing (`GameHooks.EnginesDrawResources`); Near Future Propulsion's `VariableISPEngine` from its DLL tunes
them like the port. `KSPField.guiUnits` is a property (a field made the attribute unreadable and dropped the field from `Fields`); the world gives
`PartResourceLibrary` the install's densities. `Camera`, `RectTransform`, `RequireComponent`, `Object.Instantiate`, `UnityEvent` in the core module; new stand-ins
`UnityEngine.UIModule`, `UnityEngine.UI` and `UnityEngine.AssetBundleModule` (bundles load nothing yet). `CanvasUiRecorder` adds every active root canvas to the GUI
pass as a window (`GuiRecorder.Contributors`). Text areas wrap and take Enter; selection, copy, cut and paste use the system clipboard (`ExternalClipboard`,
`GUIUtility.systemCopyBuffer`).

Plan 1622: mods' own asset bundles are read (`data/Bundles/BundleFile.cs` since plan 1645, which moved the engine-free reader to the data layer: UnityFS, type trees, every object decoded; `Runtime/BundlePrefabs.cs`: prefabs as asset
objects whose behaviours wake on `Instantiate`), so Dynamic Battery Storage's and SystemHeat's canvas windows open from their prefabs with 0 exceptions. The game's
UI roots (`UIMasterController`: screen canvases whose children are each a window), popup dialogs (built as canvas UI), `PhysicsGlobals` (the install's
`Physics.cfg`), `InputLockManager`, `KeyBinding`, `UISkinDef`, `XKCDColors`, `VesselModule` (type only), the engineer's report and 45 more events
(`Stubs/Assembly-CSharp/GameUi.cs`); a fresh world clears every event's handlers. Canvas windows are laid out by RectTransform anchors and layout groups.
In a flight the stand-in engines follow our ignition, throttle and pressure (`ExternalVesselState.IgnitedParts`, `StaticPressureKpa`); stock engine/RCS
modules beside a DLL module are companion stand-ins (never supplied), so our engine alone burns the propellant.

Plan 1624: mods' `VesselModule` classes are added to every stand-in vessel a flight claims (`NativeModLoader.VesselModules`, `NativeWorld.AttachVesselModules`;
enabled by `GetActivation`/`ShouldBeActive`): Dynamic Battery Storage's `VesselDataManager` builds its vessel data in flight. The hub and editor give the layer
the system's bodies and the air (`IExternalModuleProvider.SupplySceneBodies`/`SupplyAtmosphere`, `sim/World/ExternalSceneBodies.cs`), and the flight gives
the air, so `CelestialBody.GetPressure`/`GetTemperature` read our model. Canvas windows draw images (a sprite's texture name and rectangle; bundle sprites
carry theirs, without pixels), size objects by `ContentSizeFitter` over layout groups, clip to masks and scroll rects and scroll by the wheel; a destroyed
object leaves its parent. `ConfigNode` lists, `Load`/`Save`/`Parse` and vector helpers (`Stubs/Assembly-CSharp/ConfigNodeText.cs`), `Texture2D` pixels and
`Apply`, `HighLogic.UISkin`/`SaveFolder`, `MapView`. The stand-in `FloatCurve` and our `HermiteCurve` evaluate the same keys alike; the VASIMR gaps are the
Near Future port's curve construction (backlog `near-future-isp-curve-tangents`, a `main` fix).

Plan 1625: bundle textures are decoded (`data/Bundles/BundleTextures.cs`; LZMA bundles through `data/Bundles/Lzma.cs`) and any stand-in texture with pixels is
published to the sim's `ExternalTextures` for the head to draw. The head tells the layer the save folder and the map state (`SupplyGameState`). With vessel
modules loaded, every loaded vessel is stepped whole (plain stand-in parts for parts without DLL modules) and the modules' `OnSave`/`OnLoad` node is kept
in the save (`*vessel` entry). New stand-in assembly `UnityEngine.ImageConversionModule` (PNG); interior props, TextMeshPro, material textures and more.

Plan 1626: `EditorLogic.ship` is the editor's craft (`SupplyEditorCraft`: one stand-in part per craft part with its DLL modules, stock stand-ins and
config resources, rebuilt at most twice a second when the draft changes; `onEditorShipModified` fires). The tracking station and the main menu (after a
return from a game) enter their scenes in the provider with a layer of their own. `PartLoader` lists the database's PART nodes, facility levels are ours
(`SupplyFacilityLevels`), unloaded vessels' saved parts carry their resources. Census items: `AnimationCurve`, `Keyframe`, `Gradient`, `Matrix4x4`,
`QuaternionD`, `ModuleActiveRadiator`, `ModuleDeployableSolarPanel`, `KerbalEVA`, `ActionGroupList` and more (`Stubs/Assembly-CSharp/StockParts.cs`,
`Stubs/UnityEngine.CoreModule/Curves.cs`); several field/property shapes fixed (`GeeASL`, `partTransform`, `currentCameraMode`, `PartResource.flowState`).
A canvas window whose root has a vertical size fitter over a layout group is as high as its rows (Dynamic Battery Storage's window held its content).

Plan 1627: SCANsat starts (its menu addons run with the scene reading as the main menu, which has no toolbar; `ConfigNode.LoadObjectFromConfig`/`
CreateConfigFromObject` with `[Persistent]`) and its space-centre button opens its window; one exception is left, its coverage save through the binary formatter
this runtime has off (an owner decision). New stand-in assembly `UnityEngine.AudioModule`; `GameDatabase.root` (the GameData tree), drag cubes, part-window groups,
resource survey types. A getter a DLL calls beside a field others read is a plain method with the getter's name (`ProtoCrewMember.get_name`). Editor tank fills reach
`EditorLogic.ship`.

Plan 1628: SCANsat's big map is painted and drawn, its window as wide as its content (layout-group widths are measured when no text is in them). A bundle's
script classes are looked up in the latest load first (`BundlePrefabs.CurrentModAssemblies`): a second load of a mod in one process otherwise built its windows
with the first load's classes. On a scene change the toolbar is torn down while the scene's objects still live, and mod-made objects not kept by
`DontDestroyOnLoad` go with the scene (Dynamic Battery Storage's window closes). SystemHeat's window is the box around its root and its upward-growing panel.
Census items: orbit timing, `GL` (dropped), the scaled body, ModuleManager's loader members (`Stubs/Assembly-CSharp/GameLoading.cs`, `Stubs/UnityEngine.CoreModule/Drawing.cs`).

Plan 1629: SCANsat scans in a flight from its own DLL: a flight with no scene before enters the flight scene whole (scenario modules too), the bodies and our
terrain reach the provider before the first part (`IExternalModuleProvider.SupplyTerrain`), the stand-in vessel's orbit follows the sim's state, a point's
latitude and longitude are read from the point (the body's turn told by the mirror), and a body with terrain has a `PQS` that answers with our heights
(SCANsat's painted strip ranks with our heights at 0.95). Prefab events run their serialized listeners (`m_PersistentCalls`). The timing manager's callbacks run
around `FixedUpdate`; ModuleManager starts (a `.dll` name in the mod list is one file in GameData) and its patching thread stops at its mod list (plan 1629).
B9 Animation Modules runs from its DLL. Census stand-ins: `FlightState.cs`, `PartVesselState.cs`, `StockModules.cs`, `DifficultyParameters.cs`, and the new
`UnityEngine.Physics2DModule`. Harness: `-harness science -science-script scansat` (`mods/SCANsat/Head`).

Plan 1631: a mod that saves through the .NET binary formatter (SCANsat's coverage) gets a restricted stand-in instead (`Stubs/Assembly-CSharp/Serialization.cs`):
the mod DLL's type reference is pointed at `Assembly-CSharp` when it loads (`Runtime/ModAssemblyRewriter.cs`, one coded index in its TypeRef table), and the
stand-in reads and writes only primitives and primitive arrays of the published stream format, refusing any record that names a type. The .NET formatter
stays off. Scenario modules save and load their persistent fields. ModuleManager's patching thread runs to its end with 0 patches (the database root keeps
an empty GameData child; our sim applies the patches). A part's EFFECTS node becomes the effect behaviours a loaded mod defines (SmokeScreen), which the
stand-in engines' effect events reach; `GameDatabase.GetModel` gives a .mu file's object tree. Kerbal Actuators runs from its DLL (an eighth mod).

Plan 1633: SmokeScreen's particles come from its own loop (a flight part has a `Rigidbody`; behaviours get `LateUpdate`; a particle system ages and moves its
particles; a .mu root sits at the part's origin) and reach the head through `IExternalModuleProvider.Particles` (the Godot head's `ModParticleNodes`, one
multimesh per system, written only after a step). A part has a prefab made once per definition in the loading scene, and an instance copies its prefab's
serialized fields (`Runtime/SerializedCopy.cs`); every mod's `ModuleManagerPostLoad` runs after the loading addons. `BaseEventList` and `BaseActionList`
are lists (mods call `List` methods on them). B9PartSwitch runs from its DLL (a ninth mod); B9PartSwitch.dll and Restock.dll bind whole (`Stubs/Assembly-CSharp/PartVariants.cs`).

Plan 1634: the census checks a member's static flag, a type's kind (class or value type), attribute named arguments, calls into core-library types made
on a stand-in value (base-type references) and that a field reference resolves on the named class only; it names every uncompiled method and type-load
reason. New stand-in assemblies: `UnityEngine.VehiclesModule` (wheel collider), `Assembly-CSharp-firstpass` (the line library SystemHeat draws with),
`UnityEngine.UnityWebRequestWWWModule` (local-file `WWW`); jobs and native arrays run at once (`Stubs/UnityEngine.CoreModule/Jobs.cs`). Firespitter runs from
its DLL (staging sends `OnActive`; a never-assigned serializable field comes back empty from the prefab copy). B9PartSwitch's subtype selector is an editor
slider (`NativeModuleProvider.Choices`). Stand-ins report name lookups that find nothing (`PeriapsisMiss`).

Plan 1641: planet packs are not run from the body-config mod's DLL; its patched system node is read natively (`mods/Kopernicus/Sim`, through the core's
`IBodySystemSource`), so the outer planets pack's 15 bodies are in the catalogue. The flight-integrator mod loads whole (`Stubs/Assembly-CSharp/FlightIntegrator.cs`,
no-op steps); `AsyncOperation` and the bundles' asynchronous and in-memory loads, and the canvas layout names the texture loader binds to, are stood in for.

Plan 1642: the autopilot mod (MechJeb2), the flight engineer and the alarm clock run from their own DLLs with the toolbar wrapper and click-through blocker
(`Stubs/Assembly-CSharp/FlightComputers.cs`, `AlarmsAndToolbars.cs`, `Smooth.cs`); all bind and compile whole. A provider takes a plugin root (`pluginRoot`)
for the mods' DLLs and their root path, so tests run them from a copy (`Tests/CorpusCopy`) and never write into the corpus. The stock alarm clock is stood in
for with its patch points; a mod that destroys it (the stock alarm-clock disabler) sets `StockAlarmClockDisabled`, which turns Periapsis's own alarm clock
off. Harness: `-harness editor-part-mods -mods-flight-computers`.

Plan 1648: the replacement aerodynamics mod loads whole (new stand-in assemblies `Scale_Redist`, `Unity.Mathematics`, `Unity.Burst`, the two web-request
modules) and runs every hub scene with 0 exceptions, but our aerodynamics stays the flight's (option b; what hosting its model would need is in the plan).
The loading screen runs frames before the menu (`RunLoadingFrames`), supplied bodies exist before any addon starts, and `NativeModLoader.PatchOnlyAssemblies`
(the community fixes) are loaded without starting their addons.

Plan 1650: the visual enhancements mod is not run from its DLLs (they draw with the original engine's shaders from the mod's own shader bundle); its
`EVE_CLOUDS`, `EVE_CITY_LIGHTS` and `EVE_TEXTURE_CONFIG` nodes and the textures they name are read natively (`mods/EVE/Sim`, through the core's
`IBodyOverlaySource`) and the Godot head draws a cloud shell per layer and a night-light shell (`godot/Scripts/BodyOverlayNodes.cs`). Its 11 DLLs: every
type loads (124 of 124), 426 of 519 methods compile, 1,175 of 1,357 game references are present (the misses: the terrain sphere, command buffers,
projectors, material vector setters); no stand-in was added for them.

Plan 1653 (per DLL, no census change: no new type or member a census counts): `KerbalAlarmClock` (its warp stop now reaches the head's warp through
`IExternalModuleProvider.TakeWarpStopRequest`), `KerbalEngineer` (editor ship with attachment nodes, stages and decoupler stand-ins: its simulation
splits the craft into stages; delta-v still 0), `Restock` (the database root's GameData marker lists the stock `Squad*` folders: 177 to 4 blacklist
misses), the stand-in `PartResourceLibrary` (one lock), `TimeWarp.SetRate`, `StageManager.LastStage`.

Plan 1659 (per DLL, no census change): `KerbalEngineer` (delta-v of the stock Kerbal X 6,638.8 against our 6,662.4 m/s: the stand-in engine's
`thrustTransformMultipliers` is filled, resource flow modes come from `RESOURCE_DEFINITION`, parts carry `fuelCrossFeed` and the crossfeed toggle's state,
a fuel line's fed part lists its source, `StageManager.LastStage` is the highest stage; flight parts get parent, stage and fuel-line links),
`FerramAerospaceResearch` (a flight gets through its frames: the stand-in `Transform.SetParent` refuses a parent that would make a cycle, as a vessel
transform parented under its own child hung every walk up the hierarchy; its flight data and settings windows open). Tests start every corpus provider on a
copy (`CorpusCopy`) and `CorpusGuard` fails a test after which the corpus's writable places changed.

Plan 1660: test copies and temp folders live in `run-<pid>-<id>` under the test temp root (`C:\tmp\periapsis-tests`, plan 1632's rule) and go at exit. The
Godot layer draws every line of a multi-line label (the aerodynamics mod's Flight Data rows); a pressed control puts the stand-in pointer on it
(`Input.PeriapsisPointer`), so a drop-down that closes when the pointer is elsewhere stays open (its settings window's stability-assist group); a transform
parented to itself is a quiet no-op (that mod's vessel module does it; plan 1659's refusal still covers a descendant). The autopilot's menu opening at start
is its own saved window state in a reused copy. The building-levels mod (CustomBarnKit) binds whole (`Stubs/Assembly-CSharp/Facilities.cs`, virtual
`GameVariables` limits) and replaces the career variables with its own.

Plan 1663: the career keeps reading the building-levels mod's limits through its port (`mods/CustomBarnKit/Sim`, an `IFacilityLevelSource`: it works with
the layer off); `CustomBarnKitAgreementTests` holds the DLL's `CustomGameVariables` equal to it, 66/66 (22 limits x 3 levels, on the patched database).
A building with another level count is read at the mod's level for the same fraction of the range, as the DLL answers. KSPCommunityFixes binds
`RetractableLadder` and the state-machine members (`KFSMState.OnEnter`/`OnLeave`, `KFSMEvent`, `KerbalFSM.currentState`, the docking port's states);
small shared items (`Texture.mipmapCount`, `Texture2D.Compress`, `Profiler`, `TMPro.TextOverflowModes`, `TMP_InputField.SubmitEvent`).

Plan 1665: the aerodynamics mod's flight model runs on a flying craft. Part model objects carry their meshes (`MeshFilter`, skinned `sharedMesh`) and colliders
(mesh, box, sphere, capsule; a box round the drawn meshes when the reader kept none), the flight camera has a camera, vessel modules hear `OnLoadVessel`
and a loaded vessel's part count change raises `onVesselStandardModification`; the session hands the layer the airflow (`ExternalVesselState.SurfaceVelocity`,
`Mach`, `AirDensity`) and `Krakensbane.GetFrameVelocity` is the surface velocity. The Aeris 4A at 1,000 m, 100 m/s, 5 degrees: the mod voxelises it (250,000
voxels, 0 exceptions) and its wings give 38.8 kN lift, 4.1 kN drag (ours 164.0 and 38.7 kN); its body sections still apply no force (plan 1665's Not done).
`CustomBarnKitAgreementTests` compares each building at each of its own levels (69/69 with the four-level station, plan 1666).

Plan 1680: a mod's autopilot flies the craft. After each flight step the provider runs the controlled vessel's `OnAutopilotUpdate` and `OnFlyByWire`
callbacks on a control state built from the pilot's controls (`ExternalVesselState.PlayerControls`) and hands a changed state to the session
(`IExternalModuleProvider.AutopilotCommand`, `ExternalAutopilotCommand`), which flies its next step with it before control authority is applied
(`DemoFreePlaySession.ExternalAutopilot.cs`). The stand-in vessel gets what an attitude controller reads: its turn rate (axial, so negated through the
reflecting map), moment of inertia (`vessel.MOI`, t·m², our scalar on every axis), orbital velocity and the local north and east in the world's axes, every
part's body turning with it; `ModuleReactionWheel` is a companion stand-in (its torque; without it the autopilot's gains were NaN). The autopilot mod's
attitude hold (orbit normal) closes its error through our controls: 88 to 48 degrees in 20 s on the Kerbal X after launch, 0 exceptions
(`-harness editor-part-mods -mods-flight-computers 1 -mods-autopilot 1`; `ModAutopilotTests` with the fixture mod's fly-by-wire addon).

Plan 1673: the mod's body sections apply force too, and an opt-in hook flies the controlled vessel on the hosted aerodynamics mod's forces instead of ours
(`ExternalModules.ReplaceAerodynamics`, set from `PERIAPSIS_MODHOST_NATIVE_AERO=1`): after each tick the forces and torques the mod put on the stand-in parts
are summed (`IExternalModuleProvider.TakeAeroForces`, kN to N) and the next physics step applies them, scaled by its dynamic pressure; a step with no load
yet (the voxel model takes about 3 s to build) flies on ours. Plan 1681: the stick, trim and stability assist reach the mod's control surfaces (our surface
command into the stand-in vessel's `ctrlState` pitch, yaw, roll, signs measured); a pilot holds level flight. Plan 1682: the assist sizes its command by the
mod's own surface authority (its modules' `ITorqueProvider.GetPotentialTorque`, which agrees with the measured torque change to 15 %; ours is 1.3 to 1.6
times it), the command acts in the tick it is given (a lead torque through a copy of the surfaces' lag), the player's stick fills `FlightInputHandler.state`,
and a scripted pilot flies a 30 degree bank, 90 degree turn and back to level.

Plan 1684: a canvas control's child that holds controls of its own is drawn (SCANsat opens its drop-down lists under the toggle pressed), a control's
caption reads text-mesh labels, and rich-text tags leave captions, labels and titles (`RichTextMarkup`). The autopilot menu's "lost first click" was its
saved window state (the readout already open in a reused copy; the click closed it). Harness: `-mods-scansat-windows` (big map drop-downs and layers),
`-mods-window-sweep` (every button and toggle of every mod window clicked once, recorded).

Plan 1687: `-mods-part-sweep` builds one craft with a part of each part mod (DMagic, Near Future, SystemHeat, Firespitter, B9PartSwitch, Kerbal
Actuators, SmokeScreen; `-mods-part-list a,b,c`), switches a part switch in the editor, launches it, opens every part window and presses every button
and slider once (per-mod table in the plan's task doc). `NativeModuleProvider.BodyStates()` lists the stand-in bodies.

Plan 1688: stand-in bodies carry the original's numbering (`Runtime/BodyNumbering.cs`, from the install's saves' `ORBIT REF`; bodies outside the stock
system after them; `FlightGlobals.Bodies[i]` is body i) and the star its stored spin (432,000 s), so DMagic's magnetometer runs (plan 1687: 703
overflows). The mods' `saves/<game>/` folder is made (Kerbal Actuators lists its sequences there); a part switch's kept subtype reaches the DLL by its
config name (`SavedForDll`; ours keeps the displayed text). `-mods-part-sweep` switches every part switch, fuels the engine and throttles up.

Plan 1690: propellant moves along stack links only, so the sweep stacks SmokeScreen's VS1 under a stock fuel tank (it was surface-mounted, 0 kN).
Stacked, it burns and its flame and smoke reach the provider (`Stack_fed_vs1_engine_burns_and_its_plume_reaches_the_head`: 218 particles in 3 s).
A part is a stand-in only with a DLL module, so the test loads Firespitter for the VS1's `FSVTOLrotator`.

**Flying on the hosted aerodynamics:** start the Godot head with `PERIAPSIS_MODHOST_NATIVE=1`,
`PERIAPSIS_MODHOST_NATIVE_MODS=ModuleManager.4.2.3.dll,ModularFlightIntegrator,FerramAerospaceResearch,KSPCommunityFixes` and
`PERIAPSIS_MODHOST_NATIVE_AERO=1`, on an install whose GameData holds those folders (the mod writes its settings beside itself: use a copy, not a corpus
you keep read-only). Fly as usual: stick, trim and stability assist work; the plane needs more speed and angle of attack than on ours (the mod's lift is
about a quarter of the stock model's for the same plane, plan 1681), so take off faster and expect about 5 to 8 degrees of angle of attack at 200 m/s for
the Aeris 4A. Harness: `-harness editor-part-mods -mods-aero-fly -install <copy>` with the same variables flies the turn from the hangar
(`aero-fly-turn.png`, `aeroFly` in the report). Tests: `FerramAerospaceFromDllTests` with `PERIAPSIS_MOD_CORPUS`, one test per process.

Plan 1683: `vessel.MOI` is per assembly axis (`MomentOfInertia.PerAxis`; the dynamics keep the scalar), `ModuleGimbal` is a companion stand-in whose potential
torque is its engines' thrust over its lever, a mod's `StageManager.ActivateNextStage` is a stage press (`TakeStageRequest`) and `vessel.currentStage` is ours;
every stand-in vessel has a manoeuvre-node solver and `GetBurnVector` turns a node into world axes. `Vessel`/`ShipConstruct` declare `IShipconstruct` and
`PositionTarget` implements `ITargetable`: a mod calls these through the interface without a cast, and a stand-in that lacks it gives
`EntryPointNotFoundException`. Harness `-mods-autopilot ascent` engages the autopilot's ascent guidance on the Kerbal X (it reached an 80 km apoapsis
before its stage simulation ran; circularisation and autostage are open, plan 1683 Not done).

Plan 1686: a mod set whose DLL joins a vessel's control chain (`NativeModLoader.FliesVessels`, from its metadata) gets every part of a loaded vessel as a
stand-in (stock modules as companions, `LaunchClamp` and `ModuleParachute` added), with crossfeed sets from the tree (`Vessel.PeriapsisRebuildCrossfeed`).
A fired stage fires `onStageActivate`, changed vessels `onVesselWasModified`; `vessel.currentStage` is the original's numbering (ours plus one) and a mod's
stage call moves it at once (one stage at a time until ours catches up). Bodies spin (`getRFrmVel` takes a world point), `PartStates` values come from the
autopilot's IL (ACTIVE 1, DEACTIVATED 2), orbits carry `meanMotion`/`ObTAtEpoch`, a starved engine reads as flamed out (`ExternalVesselState.StarvedParts`).
The ascent reaches an 80 km apoapsis with its own autostage; circularisation is open (plan 1686 Not done).

Plan 2008: the load order is the player's. The native host loads the folders in `ModSelection.LoadOrder` (the head's resolved order: the saved
player order, the default rules such as "Ferram Aerospace Research loads last", and dependencies: a DLL loads after every DLL whose assembly it
references, `ModDependencyOrder`). `PERIAPSIS_MODHOST_NATIVE_MODS` (and the `-mods` harness argument) names the SET of mods, not their order: the
listed folders are reordered by the same resolver, so the variable's own order is no longer the load order. In `EnsureWorld` the mods load one at a time
(`StartModsOneByOne`): each mod's loading addons, its `ModuleManagerPostLoad` hooks, and whole frames until it is quiet (`ModLoadBarrier`), with its own
task scheduler (`ModWorkScheduler`) counting the tasks its code starts, and its coroutines held while those tasks run. `PERIAPSIS_MOD_LOAD_BARRIER=0`
restores the old single pass (every mod's addons, then one shared set of frames): the negative control of the load race (plan 2006).
`PERIAPSIS_MOD_TASK_DELAY_MS=<ms>` is a test knob: each task a per-mod scheduler queues waits that long before it runs, which makes the race overlap on
every run.

**Kerbal Inventory System on an EVA person (plans 1937 to 2119).** A person outside is a one-part vessel of `kerbalEVA` and the provider gives it a stand-in part
with KIS's `ModuleKISInventory` and `ModuleKISPickup` (settings from KIS's `settings.cfg`), a crew record, the stock `KerbalEVA` state, a capsule collider, seven bones
under the part (`NativeModuleProvider.Equip.cs`; the head reports its figure's bone poses each frame) and the active-vessel link. The head forwards the keyboard and
mouse (`ExternalInputForwarder`, `NativeModuleProvider.Input.cs`: names, edges, the editor rotation bindings) and draws what KIS shows in the world (its placement
pointer, equipped items: `IExternalModuleProvider.WorldObjects`). What KIS does to the world reaches the sim as intents (`TakeWorldChanges`: `ExternalPartDropped`,
`ExternalVesselPlaced`, `ExternalPartConsumed`, `ExternalPartAttached`, with `ConfirmWorldChange` answering; `Part.decouple` and `Part.Couple` are the stand-ins'), and what a
person carries adds to their mass (`CarriedMassKg`). **Stock interplay (slice 8):** while the provider says the person's KIS backpack is live
(`PersonInventoryLive`) the flight does not offer them the stock backpack panel, the crane (construction mode) or the stock pick-up of placed items
(`DemoFreePlaySession.ExternalPersonKit.cs`), and the loose items of their stock slots go into KIS's backpack when they step out (`GivePersonItem`; the parachute, the
jetpack and the kits the flight reads stay in the stock slots). Harness: `-harness editor-part-mods -mods-part-sweep 1 -mods-part-list KIS_Container2 -mods-kis-items
KIS_wrench,KIS_electricScrewdriver,KIS_guide -mods-kis-gui -mods-kis-drop 0 -mods-skip-presses -sun-elevation 70` with the cut list
`PERIAPSIS_MODHOST_NATIVE_MODS=000_ClickThroughBlocker,000_Harmony,000_KSPBurst,000_SerializationFix,ModuleManager.4.2.3.dll,KIS`; `-mods-kis-attach 1` (with
`-mods-kis-items KIS_bomb1,...`) runs the attach flow, `-mods-kis-stock-pack 1` the stock interplay; a check that fails sets `passed: false`. Tests: `KisInventoryFromDllTests`,
`KerbalStandInTests`, `InputKeyTests`, `WorldChangeTests` (all with `PERIAPSIS_MOD_CORPUS`), `ExternalPersonKitTests` (the flight's side, no install).

**A KAS winch's cable connector on an EVA person (plan 2125).** The person's own module (`KASLinkTargetKerbal`, from KAS's kerbal patch) is the connector's holder, and the
original offers the grab three ways, all from the mod's own DLL: the winch's "Grab connector" in its part window (2 m), the pick-up key (`KASConfig/Winch` in its
`settings.cfg`, Y) while a let-go connector is in reach (the hint "[Y]: Pickup connector"), and a target's "Attach connector" in its window while one is carried; the same key drops
it and the winch's "Return connector" puts it back. What the host supplies for that, generically: the trigger messages of a mod's trigger collider for the controlled person
(`NativeModuleProvider.Triggers.cs`, `Collider.PeriapsisTriggers`), the key as `Event.KeyDown` with `Event.Equals` (`Input`, `GuiRecorder.PassKey`; the claim's KAS keys:
`KasKeyUses`), `GameEvents.onPartActionUICreate`/`Dismiss` while a part's window is read (`NativeModuleProvider.PartWindows.cs`) with `Part.Events` listed in the window, and a mod's
on-screen messages shown by the head (`ScreenMessages(int)`, `Hud.ModHint`). The link itself is the plan 2118 to 2122 rope (the person's part is a flight part: `SpecOf`). Tests:
`KasFromDllTests.ConnectorCarry.cs` (install tier) and `ModHintTriggerTests` (quick). Harness: `PERIAPSIS_KAS_EVA=1 -harness kas-cable -mods KAS -craft <pod and winch craft> -sun-elevation 70`
(`KasCableCheck.Eva.cs`; `PERIAPSIS_KAS_EVA_NEGATIVE=1` must fail).

## Layout (native layer)

| Folder | Assembly | What |
|---|---|---|
| `Stubs/UnityEngine.CoreModule/` | `UnityEngine.CoreModule` | Engine object model (`Object`, `GameObject`, `Transform`, `Component`, `MonoBehaviour`), value types, `Debug`, `Time`, coroutines, and `Periapsis.ModHost.Native.Engine.EngineRuntime`, the loop our tick drives |
| `Stubs/UnityEngine.AnimationModule/` | `UnityEngine.AnimationModule` | Legacy `Animation`/`AnimationState` (clip times only, no posing) |
| `Stubs/UnityEngine.PhysicsModule/` | `UnityEngine.PhysicsModule` | Placeholders (`Rigidbody`, `Collider`, `RaycastHit`, `Physics`) so types that name them load; plan 1615: `Physics.Raycast` asks the host's ground plane |
| `Stubs/UnityEngine.InputLegacyModule/` | `UnityEngine.InputLegacyModule` | Plan 1615: legacy `Input` (no key is ever down) |
| `Stubs/UnityEngine.UIModule/` | `UnityEngine.UIModule` | Plan 1621: `Canvas`, `CanvasGroup`, `CanvasRenderer`, `RenderMode`, `RectTransformUtility` |
| `Stubs/UnityEngine.UI/` | `UnityEngine.UI` | Plan 1621: canvas UI controls, layout and event-system types, and `Periapsis.ModHost.Native.Gui.CanvasUiRecorder` (canvases into the GUI model) |
| `Stubs/UnityEngine.AssetBundleModule/` | `UnityEngine.AssetBundleModule` | Plan 1621: `AssetBundle`; plan 1622: loads answer from the host's bundle reader (`PeriapsisReader`) |
| `Stubs/UnityEngine.ImageConversionModule/` | `UnityEngine.ImageConversionModule` | Plan 1625: `ImageConversion` (PNG read and write) |
| `Stubs/UnityEngine.AudioModule/` | `UnityEngine.AudioModule` | Plan 1627: `AudioClip`, `AudioSource` (settings and a playing flag; nothing is heard) |
| `Stubs/UnityEngine.IMGUIModule/` | `UnityEngine.IMGUIModule` | Plan 1617: `GUI`, `GUILayout`, `GUILayoutUtility`, `GUIStyle`, `GUISkin`, `GUIContent`, `Event`, recording into `Periapsis.ModHost.Native.Gui.GuiRecorder` |
| `Stubs/UnityEngine.TextRenderingModule/` | `UnityEngine.TextRenderingModule` | Plan 1617: `FontStyle`, `TextAnchor`, `Font` |
| `Stubs/Assembly-CSharp/` | `Assembly-CSharp` | Game-API stand-in: `PartModule` with `[KSPField]`/`[KSPEvent]`/`[KSPAction]` reflection, `ConfigNode`, `Part`, `Vessel`, `CelestialBody`, `FlightGlobals`, `GameEvents`, science types, `ModuleScienceExperiment` as a base class, and `Periapsis.ModHost.Native.Game.GameHooks` (where it asks our data) |
| `Runtime/` | `Periapsis.ModHost.Native` | `NativeModLoadContext` (binding), `NativeModLoader` (finds DLLs, part modules, addons, scenario modules; `Resolve` behind the flag), `NativeWorld` (mirrors our sim and data), `NativePartHost` (one part with DLL modules), `NativeModuleProvider` (the session's provider, scenes), `NativeLoadCensus` (plan 1620) |
| `Tests/` | `Periapsis.ModHost.Native.Tests` | Fast lifecycle/reflection tests with `Tests/TestMod` (a fixture "mod" compiled against the stubs), and the DMagic corpus test |

## Binding rules (measured, not assumed)

`docs/analysis-tools/modsigs <mod.dll>` prints what a DLL binds to: assembly references with version and key, type and member references
with decoded signatures, attribute usages with named arguments and their enum constants. DMagic.dll references `Assembly-CSharp`,
`UnityEngine.CoreModule`, `UnityEngine.AnimationModule`, `UnityEngine.PhysicsModule` at version 0.0.0.0 with no public key, and
`mscorlib`/`System`/`System.Core` 4.0.0.0 (which .NET 8 unifies to its facades). So:

- each stand-in is an unsigned assembly of exactly that simple name, version 0.0.0.0, and a type lives in the assembly the mod's type
  reference names (not forwarded);
- fields stay fields and properties stay properties, with the exact parameter and return types, or the JIT throws
  `MissingFieldException`/`MissingMethodException` the first time it compiles a method that uses the member. That is per method, so a
  missing member breaks only the paths that reach it: the runtime logs it as the engine logs a script exception;
- enum values a mod compiles in must match the original's; each is labelled `[C]`/`[P]`/`[H]` where defined.

## Provenance (ADR-020)

Never opened, loaded or reflected over: the original game's or the engine vendor's assemblies. Sources: mod DLL metadata (`modsigs`),
mods' published source, the archived modder API reference, the engine vendor's public script reference, our own sim. Every name in
`Stubs/` is a loader literal (a compiled mod refers to it); project prose uses `docs/06-terminology.md`.

## Running

```
dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj                     # fast tests
PERIAPSIS_MOD_CORPUS=<install root with GameData/DMagicOrbitalScience> dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj
```

### The standard `-mods` list (plan 1966)

Briefs and harness runs say "the standard list" (plan 1891's 55-mod list, plan 1962 had to rebuild it). No written copy of that list exists in `docs/plans/`, `godot/Scripts/Harness` or any
other repo file, so this is the list as it stands now: the owner's mod-test install (`KSP-modtest`, read only), its `GameData` folder, minus the two stock folders
(`Squad`, `SquadExpansion`) and the ModuleManager cache files and the FAR data file that sit beside the mods. That is 58 mod folders and 2 DLL files (60 entries).
A count from another day (51 folders in plans 1786 and 1962, 55 in the brief) will not match: the install has changed since, so re-read `GameData` when it matters.

```
PERIAPSIS_MODHOST_NATIVE_MODS=000_ClickThroughBlocker,000_Harmony,000_KSPBurst,000_SerializationFix,001_ToolbarControl,999_KSP-Recall,999_Scale_Redist.dll,B9_Aerospace,B9_Aerospace_HX,B9AnimationModules,B9PartSwitch,BoulderCo,CommunityCategoryKit,CommunityResourcePack,CommunityTechTree,ContractConfigurator,CTTP,CustomBarnKit,DeployableEngines,DMagicOrbitalScience,DynamicBatteryStorage,EnvironmentalVisualEnhancements,FerramAerospaceResearch,Firespitter,FuelTanksPlus,JSI,KAS,KerbalChangelog,KerbalEngineer,KIS,Kopernicus,KSPCommunityFixes,KSPTextureLoader,MechJeb2,MechJebForAll,Mk2Expansion,ModularFlightIntegrator,ModuleManager.4.2.3.dll,NearFutureAeronautics,NearFutureConstruction,NearFutureElectrical,NearFutureLaunchVehicles,NearFutureProps,NearFuturePropulsion,NearFutureSolar,NearFutureSpacecraft,OPM,ProceduralParts,ReStock,ReStockPlus,ROUtils,SCANsat,SmokeScreen,StockAlarmClockDisabler,SystemHeat,TriggerTech,TweakScale,TweakScaleCompanion,WildBlueIndustries,XenonHallThrusters
```

Use it as `-mods <the same list>` for a harness run, or set `PERIAPSIS_MODHOST_NATIVE_MODS` to it (with `PERIAPSIS_MODHOST_NATIVE=1`) for a test or a launch. The ONLY place this list lives is here: when the install changes, update this line and say so.

## Joints (plan 2126)

A mod's `ConfigurableJoint`, `SpringJoint` or `FixedJoint` is a record the stand-ins keep; `NativeModuleProvider.SyncVesselLinks` hands the ones that join parts of two vessels to the flight as vessel links (a rigid bar or a limited joint; `NativeModuleProvider.Joints.cs` holds the joint-specific part). A link carries the joint's break force (`breakForce` in kN, times 1000; a rigid bar with none reads the module's configured `linkBreakForce`). The flight breaks a link when the force it carries in a physics tick exceeds that (`IExternalVesselLinks.IsHeld`), and the provider then destroys the joint, sends `OnJointBreak` and asks the part's link source to let go. Links are point masses: angular limits, springs and dampers are recorded and not simulated; a joint between two parts of one craft is no link (one rigid body). Test: `KasFromDllTests.Joints.cs`, `VesselLinkBreakTests`.

## Part-list filters (plan 2158)

The editor scene start fires `GameEvents.onGUIEditorToolbarReady` (after the engineer's report event) over `PartCategorizer.Instance.filters`, which starts with the function category (`#autoLOC_453547`). A mod adds a subcategory with a test and a picture (`AddCustomSubcategoryFilter`: Community Category Kit's filters, one per `CCKExtraFilterConfig` item); `NativeModuleProvider.PartFilters()` runs each test once over the loaded part list and hands the head `ExternalPartFilter` records, which the editor's part list draws as icon-bar buttons (`CataloguePanel.SetModFilters`). Filters of the last editor start go at the next one. Harness: `-harness editor-part-mods -mods-category-filters 1`; test `EditorShipTests.A_category_kit_filter_reaches_the_head_with_its_parts_and_picture`.

## Procedural fairings (plan 2333)

Procedural Fairings runs from its own DLL. In the editor each side builds its mesh around the payload from the editor ship's part poses (`ExternalEditorCraftPart.AssemblyPose`); the head draws the mod's rebuilt meshes (`NativeModuleProvider.EditorGeneratedMeshes`, `EditorScene.RefreshHiddenObjects`). On save and launch `ExternalModules.KeepReshapedModuleStates` writes the module state and pose of every part a mod reshaped into the craft file, as the original's craft file holds them, so the sides close into one nose in flight. Staging: the mod's `Part.AddImpulse` is an impulse on the part's body, a mod's load reaches a free piece (`DemoFreePlaySession.ApplyExternalLoadToPiece`), and a part weighs its module mass (`RefreshModuleMass`). A side staged while resting on the ground takes no push (known-bugs). Harness: `-harness editor-part-mods -mods-fairings`; tests `ProceduralFairingsFromDllTests`.

## Editor limits (plan 2340)

Hangar Extender runs from its own DLL. When the editor scene starts the host makes the editor-limit stand-ins (`EditorBounds`, `EditorCamera`, `VABCamera`, `SPHCamera`) with fixed seed values and a stand-in building, before the mod's addons start, and destroys them when the scene ends. What a mod changes is reported as factors on those seeds (`IExternalModuleProvider.EditorLimits`, `ExternalEditorLimits`: camera distance and height, build space, building shown and its scale; `Identity` when nothing changed). The Godot editor applies them (`VesselEditor.Limits.cs`, `EditorCamera.ScaleLimits`, `EditorScene.HallScale`, `EditorInterior.BuildingScale`) and keeps its own defaults without a mod. Harness: `-harness editor-part-mods -mods-editor-limits [-show-building]`; tests `HangarExtenderFromDllTests`.

## Nuclear thermal engines and cryogenic tanks (plan 2345)

Kerbal Atomics is configs only; its engines run on the sim's own engine, generator and alternator code, with B9PartSwitch, DeployableEngines and CryoTanks from their DLLs. An alternator with a negative rate is a draw in proportion to thrust (the engines' -2 EC/s against their +2 EC/s generator). CryoTanks' cooling draws its configured charge and, switched off, its tanks boil off at the config rate. The engines' heat glow (`FXModuleThrottleEffects`) is not driven (known-bugs). Tests `NuclearThermalEngineFromDllTests`, `ElectricalSystem076Tests.Alternator_WithNegativeRate_DrawsInProportionToThrust`.

**Mod tests and mod sets (plan 2335):** a test that reads a mod is `[ModFact("<folder>", ...)]`; the rules for running them across two machines are in `docs/43-mod-compatibility.md` section 6.

## Life support and background simulation (plan 2360)

The all-in-one life-support mod (`Kerbalism`, with `KerbalismConfig`, `000_Harmony` and `KSPCommunityFixes`) binds whole (636 types, 4,612 methods, 0 stand-in members missing) and its scenario starts in the space centre, editor and flight with no exception; a crewed pod in orbit runs its vessel step every tick. Its start-up needed `Localizer.ReplaceTags` (bound by reflection into a delegate), `AssetBase.GetPrefab(string)` returning an object, the experiment ids and catalogue from the patched database outside a flight, and the stand-in world's placeholder vessel of unknown type (the mod takes a ship at the body's centre for a broken craft). Proto parts carry their loader entry and prefabs their config's seat count.

Crew life support (slice 2) works on a loaded craft. What it took, all generic:

- **Run-time mod-list names.** `NativeModListNames` runs the "instantly" addons of the assemblies that declare `ModuleManagerAddToModList` (made, sent `Start`, destroyed) with the database reading the unpatched configs of the run's folders, before it calls the hook, as the original's loading order has it. The mod's `Loader` then adds `ProfileDefault` and the 13 `Feature*` names and the profile's part patches apply. A start that throws is in `Failures`. `ConfigDatabase.ForInstall` keys its cache on whether a list source is set.
- **Prefab additions.** A light prefab carries `ModuleCommand` or `KerbalEVA` when its config has one (the mod gives supplies at load only to crewed command parts), an instance takes the resources a mod added to its prefab (`NativePartHost.AddPrefabAdditions`), and a craft part saved without `RESOURCE` nodes holds what the editor would give it (`CraftResourceBuilder.ResourcesForInstance` reads `EditorPartResources.Of`, which asks the provider). A part module added to a part's object as a plain component knows its part (not listed in `Modules`).
- **Direct tank writes.** The mod's resource cache sets `PartResource.amount` instead of calling `RequestResource`. A loaded part's tanks are noted after each mirror and the difference at `TakeResourceChanges` (less what requests recorded) is an own change.
- **Started parts.** `Part.started` is true once a part's start has run (the mod evaluates a loaded vessel only when its root part has started).
- **Breathable air.** `CelestialBody.atmosphereContainsOxygen` is true for the home world's air only [H: no body data this repository reads says which air holds oxygen].

The mod takes a person it first meets away from the pad for a rescue (not simulated, no supplies used), so a flight starts on the pad, as a launch does. Its resource cache puts back, once, an amount changed outside it. A flight the head boots straight into builds its craft before the mod's scenario first loads: at the flight's scene start each loaded part takes the tanks its prefab gained since (`NativePart.AdoptPrefabResources`, reported through `TakeAddedResources`, added by the session), full prefabs carry the command and person modules as light ones do, and every proto part's loader entry gets a prefab. The saved flight state (`HighLogic.CurrentGame.flightState`) lists the flight's vessels, each with its id, before the scenarios load in the flight scene (the original's order), so the mod's record of a vessel exists when its process controllers start. A crewed craft left unloaded in orbit uses its supplies at the profile's rates under 1,000x warp (the mod's own background simulation; no host change). The planner works in the editor: the editor ship's vessel is kept out of `FlightGlobals.Vessels`, `ShipConstruction.ShipManifest` is the editor craft's crew manifest (command seats filled from the roster's available crew), light prefabs are inactive (a module a mod adds to a prefab does not run), and a toolbar button's `toggleButton.Value` follows its state; a button added with no callbacks is named by its assembly and kept across scenes. Supplies survive a save and resume. `Graphics.SetRenderTarget` sets `RenderTexture.active` and `Texture2D.ReadPixels` copies that texture's software pixels, so icons a mod scales by drawing and reading back keep their picture. A part instance carries the command module its prefab got from its config, not the person module (KIS's person inventory broke on it). A loaded part's snapshot (`ProtoPartSnapshot.resources`) follows its tanks each step, so the mod's first look at a resumed or booted-straight-in flight, which meets the vessel once as unloaded and reads its habitat's air from the snapshots, no longer throws. `CommNet.HopType.Home` is 2 (found by running the mod's link check with each value; only 2 reads `direct_link`), so a hop home is a direct link. The stock `ModuleDataTransmitter` runs as a companion beside the mod's modules, with its transmit buttons and action, so a craft with an antenna has a data rate and sends its experiment data home. Over two years of warp the reaction wheel fails at the time the mod drew for it. A layout area a mod paints on the screen layer (`GUILayout.BeginArea` with a style or a text, outside any window) is kept off the head's panels like a window (`GuiRecorder.KeptOffHeadPanels`), and every flight panel of a mod head (the right-hand column's too) is a reserved panel, so the monitor sits clear of the readouts and the tool rail. Its Harmony patches (recorded, not applied) touch the planner, a heat mod's processes, the sentinel telescope and the stock network's update; none of the above depends on them. Still open: the monitor's vessel rows have no icons, and the head warns of a missing `crewReport` experiment per pod (known-bugs). Comms: each loaded vessel's `vessel.connection` is the sim's network link (`ExternalVesselState.CommLink`: with the network off, connected straight home at full signal), `CommNetNetwork.Initialized` is true and `Instance.CommNet` an empty graph, so a mod's comms see a link. A tank amount above its maximum spawns full, with a warning (a part switch's smaller default subtype). An experiment runs to its drive. `GUI.BeginGroup` and `GUILayout.BeginArea` paint a style that has a background with no text too (the monitor is an area in the skin's window style). Radiation works (1.11e-6 rad/s in a 100 km orbit, accumulated by the crew). Reliability modules run and fail over a long flight. Tests `KerbalismFromDllTests`, `KerbalismDependencyTests`, `KerbalismLifeSupportFlightTests` (rates, the pad, death without Oxygen, comms with an antenna, failures over two years), `WindowPlacementTests` (painted screen areas); harness `-harness life-support-flight -site pad`.
