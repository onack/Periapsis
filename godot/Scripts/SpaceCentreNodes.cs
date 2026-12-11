// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Scene;
using Periapsis.Sim.Collision;

namespace Periapsis.GodotHead;

/// <summary>
/// The space-centre facilities (plan 262): the pad, runway and buildings from the install, drawn under one site node that is a
/// child of the home body's spin root, so the site is carried by the body's spin without any per-frame work.
/// </summary>
/// <remarks>
/// <para><b>Pose.</b> The site node's position and basis come from the shared <see cref="SpaceCentreSiteFrame"/> (body-fixed east, up
/// north at the pad marker), through <c>GodotFrames</c>. A facility node's own placement is a Unity-authored TRS in site-local
/// numbers, converted per node as a part model's nodes are, so the site node's basis must take that converted space to the world:
/// <c>A = M·E·S·M⁻¹</c> with <c>M</c> the sim → Godot rotation, <c>E</c> the matrix whose columns are the body-fixed images of
/// site +X, +Y, +Z (east, up, north) and <c>S</c> the one X reflection of the import. <c>det E = −1</c> and <c>det S = −1</c>, so
/// <c>A</c> is a proper rotation.</para>
/// <para><b>Build.</b> Roster nodes in <see cref="FacilitySelection.PadFirstOrder"/> at the chosen tier, one at a time:
/// extraction (not splittable, a few tens to ~300 ms for the largest) and then the node tree under a per-frame budget.</para>
/// <para><b>Collision (plan 263).</b> Each extracted tree also goes into the engine-free collision world
/// (<see cref="FacilityCollisionWorldBuilder"/>), built in body-fixed numbers from the same site frame, so contact needs no Godot physics.
/// <see cref="CollisionWorld"/> is complete when <see cref="Done"/> is.</para>
/// </remarks>
public sealed class SpaceCentreNodes
{
    /// <summary>Per-frame budget for building facility objects, in milliseconds (extraction of one facility can exceed it once).</summary>
    public const double BudgetMilliseconds = 6.0;

    private readonly FacilitySiteSource _source;
    private readonly FacilityTextures _textures;
    private readonly Action<string> _log;
    private readonly Queue<FacilityNode> _pending;
    private readonly Func<string, int> _levelOf;
    private readonly Dictionary<string, Node3D> _holders = new(StringComparer.Ordinal);
    private FacilityTreeBuild? _tree;
    private FacilityNode? _current;
    private readonly MeshRayCast _rayCast = new();
    private FacilityCollisionWorldBuilder _collisionBuilder;
    private int _collisionIndex;
    // Plan 417: after the first full build the collision world is only rebuilt as a whole (BeginCollisionRebuild), never added to.
    private bool _collisionFrozen;
    private Queue<FacilityNode>? _collisionPending;
    private FacilityCollisionWorld? _collisionNext;
    private FacilityCollisionWorldBuilder? _collisionNextBuilder;
    private int _collisionNextIndex;
    private bool _collisionDirty;
    private double _collisionMs, _treeMs, _workerExtractMs, _syncExtractMs;
    private int _waitFrames, _stepFrames;

    /// <summary>The facility collision world built from the extracted trees (complete once <see cref="Done"/> and not <see cref="CollisionStale"/>).</summary>
    public FacilityCollisionWorld CollisionWorld { get; private set; } = new();

    /// <summary>Plan 417: true after a building was rebuilt at another level or the site was moved: <see cref="CollisionWorld"/> still holds the earlier shapes until <see cref="BeginCollisionRebuild"/> has run through.</summary>
    public bool CollisionStale { get; private set; }

    /// <summary>True while the collision rebuild is working through the roster.</summary>
    public bool CollisionRebuilding => _collisionPending is not null;

    /// <summary>Raised when a collision rebuild has finished and <see cref="CollisionWorld"/> is the new world.</summary>
    public event Action? CollisionRebuilt;

    /// <summary>Distinct facility textures that could not be given to the engine (plan 280: the crunched ones are transcoded, so none should be).</summary>
    public int TexturesUnavailable => _textures.Unavailable;

    /// <summary>The site node (child of the body's spin root).</summary>
    public Node3D SiteRoot { get; }

    /// <summary>True once the launch pad facility is fully built.</summary>
    public bool PadBuilt { get; private set; }

    /// <summary>True once every roster node has been built or skipped.</summary>
    public bool Done { get; private set; }

    /// <summary>The level the launch pad is built at (the whole roster is at one tier in sandbox and science; plan 417: each building has its own level in career, see <see cref="LevelOf"/>).</summary>
    public int Tier => _levelOf(FacilitySelection.LaunchPadNodeName);

    /// <summary>The level a roster node is (or will be) built at.</summary>
    public int LevelOf(string nodeName) => _levelOf(nodeName);

    /// <summary>Built tiered facilities (the ones with a tier array) by name, with the tier prefab reference chosen for each (plan 310).</summary>
    public IReadOnlyDictionary<string, (int FileId, long PathId)> ChosenTierPrefabs => _chosenTierPrefabs;

    /// <summary>How many tiered facilities chose a prefab other than their tier 3 one: zero when everything is built at tier 3.</summary>
    public int TieredFacilitiesBelowTier3 { get; private set; }

    private readonly Dictionary<string, (int FileId, long PathId)> _chosenTierPrefabs = new();

    /// <summary>Roster nodes completed so far.</summary>
    public int FacilitiesBuilt { get; private set; }

    /// <summary>Roster nodes in all.</summary>
    public int FacilityCount { get; }

    /// <summary>Plan 420: how much of the roster is built, 0 to 1 (the loading screen's bar).</summary>
    public double BuiltFraction => FacilityCount <= 0 ? 1.0 : System.Math.Min(1.0, (double)FacilitiesBuilt / FacilityCount);

    /// <summary>The frame the site is posed by.</summary>
    public SpaceCentreSiteFrame Frame { get; private set; }

    public SpaceCentreNodes(Node3D bodyRoot, FacilitySiteSource source, SpaceCentreSiteFrame frame, int tier, Action<string> log)
        : this(bodyRoot, source, frame, _ => tier, log)
    {
    }

    /// <summary>Plan 417: every roster node is built at the level <paramref name="levelOf"/> gives for its name (read again whenever a building is rebuilt).</summary>
    public SpaceCentreNodes(Node3D bodyRoot, FacilitySiteSource source, SpaceCentreSiteFrame frame, Func<string, int> levelOf, Action<string> log)
    {
        _source = source;
        _levelOf = levelOf;
        _log = log;
        Frame = frame;
        _collisionBuilder = new FacilityCollisionWorldBuilder(CollisionWorld, frame);
        _textures = new FacilityTextures(source.DataDirectory, log);
        _pending = new Queue<FacilityNode>(FacilitySelection.PadFirstOrder(source.Catalogue.Nodes));
        FacilityCount = _pending.Count;
        // Plan 420: the prefabs are read ahead on a worker thread (PERIAPSIS_LOADING=off keeps the extraction in the frame, as before).
        BackgroundExtraction = !LoadingMode.Legacy;
        if (BackgroundExtraction)
            StartExtractionWorker(_pending.Select(node => (node, PrefabOf(node))).ToArray());

        SiteRoot = new Node3D { Name = "SpaceCentre" };
        var origin = frame.OriginBodyFixed;
        // Body-local Godot space is M applied to body-fixed numbers (the body root only spins about Godot +Y).
        SiteRoot.Position = new Vector3(origin.X, origin.Z, -origin.Y);
        SiteRoot.Basis = SiteBasis(frame);
        bodyRoot.AddChild(SiteRoot);
    }

    /// <summary>The site node's basis, A = M·E·S·M⁻¹ (see the class remarks).</summary>
    public static Basis SiteBasis(SpaceCentreSiteFrame frame)
    {
        var e = frame.East;
        var u = frame.Up;
        var n = frame.North;
        var columns = new Basis(new Vector3(e.X, e.Y, e.Z), new Vector3(u.X, u.Y, u.Z), new Vector3(n.X, n.Y, n.Z));
        return GodotFrames.SimBasis * columns * Basis.FromScale(new Vector3(-1, 1, 1)) * GodotFrames.SimBasis.Inverse();
    }

    /// <summary>The holder node of a built facility (by roster name; a connector is <c>node_piece</c>), or null.</summary>
    public Node3D? Facility(string name) => _holders.TryGetValue(name, out var holder) ? holder : null;

    /// <summary>The centre of the drawn meshes of a built facility's bounding box, Godot world, or null when it is not built or has no mesh (plan 279: the hub looks at the flag pole).</summary>
    public Vector3? FacilityCentre(string name)
    {
        // Plan 409: a facility's centre is worked out once, in its holder's own space, and is only carried to the world after that. It was the box of every mesh read afresh each frame, and the flag pole's cloth and
        // bones move (plan 398), so the hub camera that orbits the pole's centre followed the wave. Meshes that are skinned (the cloth) are left out of the box; the pole itself does not move.
        if (!_holders.TryGetValue(name, out var holder))
            return null;
        if (!_centres.TryGetValue(name, out var cached) || !ReferenceEquals(cached.Holder, holder))
        {
            Aabb? box = null;
            var toLocal = holder.GlobalTransform.AffineInverse();
            foreach (var mesh in Meshes(name).ToList())
            {
                if (mesh.Skin is not null)
                    continue;
                var local = toLocal * mesh.GlobalTransform * mesh.GetAabb();
                box = box is { } known ? known.Merge(local) : local;
            }
            if (box is null)
            {
                foreach (var mesh in Meshes(name).ToList())
                {
                    var local = toLocal * mesh.GlobalTransform * mesh.GetAabb();
                    box = box is { } known ? known.Merge(local) : local;
                }
            }
            if (box is null)
                return null;
            cached = (holder, box.Value.GetCenter());
            _centres[name] = cached;
        }
        return holder.GlobalTransform * cached.Local;
    }

    private readonly Dictionary<string, (Node3D Holder, Vector3 Local)> _centres = new();

    /// <summary>
    /// The roster name of the facility a drawn node belongs to (the holder it sits under), or null. A connector piece is <c>node_piece</c>, as in
    /// <see cref="Facility"/> (plan 273: the hub maps a ray hit to the facility it clicked).
    /// </summary>
    public string? FacilityOf(Node? node)
    {
        for (var current = node; current is not null; current = current.GetParent())
        {
            foreach (var pair in _holders)
            {
                if (ReferenceEquals(pair.Value, current))
                    return pair.Key;
            }
        }
        return null;
    }

    /// <summary>The names of the facilities built so far (the harness lists them).</summary>
    public IReadOnlyCollection<string> BuiltFacilityNames => _holders.Keys;

    /// <summary>The flag the pole's cloth shows now (plan 350), or null before it was painted.</summary>
    public string? PoleFlagShown { get; private set; }

    /// <summary>How many cloth mesh instances the pole's flag was painted on at the last paint (the harness reads it).</summary>
    public int PoleClothPainted { get; private set; }

    /// <summary>
    /// Plan 350: the flag pole flies the agency flag. Once the pole is built, the meshes of its <c>Flag</c> objects (the cloth) get a material of their own that copies the cloth's
    /// with the agency flag as albedo; it is painted again when the agency flag changes.
    /// </summary>
    private void UpdatePoleFlag()
    {
        if (!_holders.TryGetValue("FlagPole", out var pole) || (_tree is not null && _current?.Name == "FlagPole"))
            return;
        var url = FlagLibrary.Agency;
        if (url == PoleFlagShown)
            return;
        PoleFlagShown = url;
        PoleClothPainted = FlagLibrary.PaintDecals(pole, ClothObjectNames, url, overWhite: true);
        Aabb? box = null;
        foreach (var mesh in FlagLibrary.DecalMeshes(pole, ClothObjectNames))
        {
            var world = mesh.GlobalTransform * mesh.GetAabb();
            box = box is { } known ? known.Merge(world) : world;
        }
        PoleClothCentre = box?.GetCenter();
    }

    /// <summary>The centre of the pole's cloth in the Godot world once it was painted (the harness frames it), or null.</summary>
    public Vector3? PoleClothCentre { get; private set; }

    /// <summary>The facility model's object name for the pole's cloth.</summary>
    private static readonly string[] ClothObjectNames = { "Flag" };

    /// <summary>Builds for up to the frame budget, and keeps the pole's flag current. Call once per frame until <see cref="Done"/> (and after, for the flag).</summary>
    public void Step()
    {
        StepBuild();
        if (Done)
            StepCollisionRebuild();
        UpdatePoleFlag();
    }

    // ---- plan 417: a building is rebuilt at another level ---------------------------------------------------------------------------

    /// <summary>
    /// Plan 417: draws the named roster node again at the level <c>levelOf</c> gives now (a building was upgraded): the old drawn building is freed at once and the new one is built
    /// by <see cref="Step"/> like the first. A node that has no level (a connector) or is not built yet is left alone. The collision world is not touched; it is marked stale
    /// (<see cref="CollisionStale"/>) for <see cref="BeginCollisionRebuild"/>.
    /// </summary>
    public bool Refresh(string nodeName)
    {
        FacilityNode? node = null;
        foreach (var candidate in _source.Catalogue.Nodes)
        {
            if (candidate.Name == nodeName && candidate.Tiers is not null)
            {
                node = candidate;
                break;
            }
        }
        if (node is null)
            return false;
        // A node still waiting for its first build will pick the new level up when it comes to the front.
        if (!_holders.TryGetValue(nodeName, out var old))
            return _pending.Any(p => p.Name == nodeName);
        if (_current?.Name == nodeName)
            return false; // being built right now: the caller asks again once it is done
        _holders.Remove(nodeName);
        MeshesChanged();
        _centres.Remove(nodeName);
        // Plan 517: the old model stays drawn until the new one is complete (a building's tree takes several frames to build, and a pad or crawlerway extraction a few hundred
        // milliseconds), so an upgrade swaps the model in one frame instead of leaving a hole.
        if (_retiring.Remove(nodeName, out var earlier))
        {
            FreeHolder(earlier);
            MeshesChanged();
        }
        _retiring[nodeName] = old;
        if (nodeName == "FlagPole")
            PoleFlagShown = null; // the new pole's cloth has the stand-in material until it is painted again
        _pending.Enqueue(node);
        FacilitiesBuilt = Math.Max(0, FacilitiesBuilt - 1);
        Done = false;
        CollisionStale = true;
        _collisionDirty = _collisionPending is not null;
        return true;
    }

    private readonly Dictionary<string, Node3D> _retiring = new();

    private static void FreeHolder(Node3D holder)
    {
        holder.GetParent()?.RemoveChild(holder);
        holder.QueueFree();
    }

    /// <summary>The new model of a rebuilt building is complete (or gave up): the old one goes and the new one shows, in the same frame.</summary>
    private void SwapIn(string nodeName)
    {
        if (_retiring.Remove(nodeName, out var old))
        {
            FreeHolder(old);
            MeshesChanged();
        }
        if (_holders.TryGetValue(nodeName, out var holder))
            holder.Visible = true;
    }

    /// <summary>Plan 517: true when the named building is on screen: its model, or the old one while a new one is being built.</summary>
    public bool IsDrawn(string nodeName) =>
        _retiring.ContainsKey(nodeName) || (_holders.TryGetValue(nodeName, out var holder) && holder.IsVisibleInTree());

    /// <summary>
    /// Plan 417: moves the site to a new frame: the pad's marker, which anchors the site on the pad, stands at another place for another pad level, so every building moves with it.
    /// The collision world is marked stale.
    /// </summary>
    public void Reanchor(SpaceCentreSiteFrame frame)
    {
        Frame = frame;
        var origin = frame.OriginBodyFixed;
        SiteRoot.Position = new Vector3(origin.X, origin.Z, -origin.Y);
        SiteRoot.Basis = SiteBasis(frame);
        CollisionStale = true;
        _collisionDirty = _collisionPending is not null;
    }

    /// <summary>
    /// Plan 417: starts building a fresh collision world from every roster node at the levels now (<see cref="Step"/> does one node a frame, after the drawn buildings are done); the old world
    /// stays <see cref="CollisionWorld"/> until the new one is complete, then <see cref="CollisionRebuilt"/> is raised. Extraction is the cost (tens to a few hundred milliseconds a node).
    /// </summary>
    public void BeginCollisionRebuild()
    {
        if (_collisionPending is not null)
            return;
        _collisionNext = new FacilityCollisionWorld();
        _collisionNextBuilder = new FacilityCollisionWorldBuilder(_collisionNext, Frame);
        _collisionNextIndex = 0;
        _collisionPending = new Queue<FacilityNode>(FacilitySelection.PadFirstOrder(_source.Catalogue.Nodes));
    }

    private void StepCollisionRebuild()
    {
        if (_collisionPending is null)
            return;
        if (_collisionPending.Count == 0)
        {
            // A building changed again while this world was being built: it is out of date, so it is dropped and the next one is begun.
            if (_collisionDirty)
            {
                _collisionDirty = false;
                _collisionPending = null;
                _collisionNext = null;
                _collisionNextBuilder = null;
                BeginCollisionRebuild();
                return;
            }
            foreach (var (prop, root) in _propRoots)
                AddPropCollision(_collisionNextBuilder!, prop, root);
            CollisionWorld = _collisionNext!;
            _collisionBuilder = _collisionNextBuilder!;
            _collisionNext = null;
            _collisionNextBuilder = null;
            _collisionPending = null;
            CollisionStale = false;
            _log($"[Periapsis.Godot] collision rebuilt for the current building levels: {CollisionWorld.Shapes.Count} shapes, {CollisionWorld.TriangleCount} triangles");
            CollisionRebuilt?.Invoke();
            return;
        }
        var node = _collisionPending.Dequeue();
        try
        {
            (int FileId, long PathId)? prefab = node.Tiers is not null ? FacilitySelection.ChosenTierRef(node, _levelOf(node.Name)) : node.PlacedConnectorRef;
            if (prefab is null)
                return;
            var result = _source.Extract(prefab.Value);
            if (result.RootNode is not null)
                _collisionNextBuilder!.AddRosterNode(node, _collisionNextIndex++, result.RootNode);
        }
        catch (Exception ex)
        {
            _log($"[Periapsis.Godot] collision rebuild: '{node.Name}' skipped ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>
    /// Plan 420: the budget per frame, ms. The play budget is <see cref="BudgetMilliseconds"/>; while the loading screen is up nothing else needs the frame, so the boot raises it (the screen
    /// still redraws a few times a second) and the site is done in a fraction of the time.
    /// </summary>
    public double BudgetMs { get; set; } = BudgetMilliseconds;

    /// <summary>True when the roster's prefabs are extracted ahead on a worker thread (plan 420); <c>PERIAPSIS_LOADING=off</c> keeps the extraction in the frame, as before.</summary>
    public bool BackgroundExtraction { get; }

    private sealed record Extracted(FacilityNode Node, (int FileId, long PathId)? Prefab, FacilityModelResult? Result, Exception? Error, double Ms);

    private System.Collections.Concurrent.BlockingCollection<Extracted>? _extracted;
    private System.Threading.CancellationTokenSource? _stop;
    private System.Threading.Thread? _worker;

    private (int FileId, long PathId)? PrefabOf(FacilityNode node) =>
        node.Tiers is not null ? FacilitySelection.ChosenTierRef(node, _levelOf(node.Name)) : node.PlacedConnectorRef is { } piece ? piece : null;

    /// <summary>
    /// One thread reads the roster's prefabs (the references were worked out on the main thread: the level of each building is game state) from the install's asset file in the order the
    /// first build takes them, two ahead at most. The extractor is not thread-safe, and this thread is the only one that touches it until the first build is done (it has no work left then, and
    /// the collision rebuild and a building rebuilt at another level extract in the frame as before); the main thread takes each result when it is ready and builds nodes from it.
    /// </summary>
    private void StartExtractionWorker((FacilityNode Node, (int FileId, long PathId)? Prefab)[] roster)
    {
        _extracted = new System.Collections.Concurrent.BlockingCollection<Extracted>(2);
        _stop = new System.Threading.CancellationTokenSource();
        var queue = _extracted;
        var token = _stop.Token;
        _worker = new System.Threading.Thread(() =>
        {
            try
            {
                foreach (var (node, prefab) in roster)
                {
                    token.ThrowIfCancellationRequested();
                    var started = System.Diagnostics.Stopwatch.StartNew();
                    FacilityModelResult? result = null;
                    Exception? error = null;
                    if (prefab is { } p)
                    {
                        try
                        {
                            result = _source.Extract(p);
                        }
                        catch (Exception ex)
                        {
                            error = ex;
                        }
                    }
                    queue.Add(new Extracted(node, prefab, result, error, started.Elapsed.TotalMilliseconds), token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                try
                {
                    queue.CompleteAdding();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }) { IsBackground = true, Name = "facility-extract", Priority = System.Threading.ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>Stops the extraction worker and waits for the extraction it may be in the middle of (the flight that owns this site is gone, or a prefab it read ahead is out of date).</summary>
    public void Stop()
    {
        _stop?.Cancel();
        if (_worker is { IsAlive: true } worker && !ReferenceEquals(worker, System.Threading.Thread.CurrentThread))
            worker.Join(5000);
        _worker = null;
    }

    private void StepBuild()
    {
        if (Done)
            return;
        _stepFrames++;
        var deadline = Time.GetTicksUsec() + (ulong)(BudgetMs * 1000.0);
        while (!Done)
        {
            if (_tree is null)
            {
                if (_pending.Count == 0)
                {
                    Done = true;
                    _collisionFrozen = true;
                    _log($"[Periapsis.Godot] space centre built: {FacilitiesBuilt} of {FacilityCount} roster nodes, "
                        + $"{_textures.Unavailable} textures without a Godot loader; main thread: extraction {_syncExtractMs:0} ms, collision {_collisionMs:0} ms, nodes and textures {_treeMs:0} ms"
                        + (BackgroundExtraction ? $"; worker: extraction {_workerExtractMs:0} ms, frames waiting for it {_waitFrames} of {_stepFrames}" : $"; frames {_stepFrames}"));
                    break;
                }
                if (!StartNext())
                    break;
                // In the frame, an extraction (not splittable) used the frame up; from the worker it cost nothing here, so the budget decides.
                if (!BackgroundExtraction || Time.GetTicksUsec() >= deadline)
                    break;
                continue;
            }

            var treeStarted = Time.GetTicksUsec();
            _tree.Step(deadline);
            var treeMs = (Time.GetTicksUsec() - treeStarted) / 1000.0;
            _treeMs += treeMs;
            LoadTimeline.AddWork("space centre nodes", treeMs);
            if (_tree.Done)
            {
                FacilitiesBuilt++;
                if (_current?.Name == FacilitySelection.LaunchPadNodeName)
                {
                    PadBuilt = true;
                    _log("[Periapsis.Godot] pad built");
                }
                if (_current is not null)
                    SwapIn(_current.Name);
                _tree = null;
                MeshesChanged();
                _current = null;
            }
            if (Time.GetTicksUsec() >= deadline)
                break;
        }
    }

    /// <summary>Starts the next roster node. False when its prefab is not extracted yet (worker): nothing was taken, the frame ends and the next one asks again.</summary>
    private bool StartNext()
    {
        Extracted? ready = null;
        if (_extracted is { IsCompleted: false })
        {
            if (!_extracted.TryTake(out var taken))
            {
                _waitFrames++;
                return false;
            }
            // The worker read the references the levels gave when the site was made; a building upgraded since, or a node re-queued out of order, is read again in the frame, once the worker is done.
            if (ReferenceEquals(taken.Node, _pending.Peek()) && taken.Prefab == PrefabOf(taken.Node))
            {
                ready = taken;
                _workerExtractMs += taken.Ms;
            }
            else
            {
                Stop();
            }
        }
        var node = _pending.Dequeue();
        try
        {
            (int FileId, long PathId) prefab;
            Transform3D placement;
            if (node.Tiers is not null)
            {
                prefab = FacilitySelection.ChosenTierRef(node, _levelOf(node.Name));
                _chosenTierPrefabs[node.Name] = prefab;
                if (prefab != FacilitySelection.ChosenTierRef(node, 3))
                    TieredFacilitiesBelowTier3++;
                placement = GodotFrames.ModelNodeTransform(
                    new Vector3(node.LocalPosition.X, node.LocalPosition.Y, node.LocalPosition.Z),
                    new Quaternion(node.LocalRotation.X, node.LocalRotation.Y, node.LocalRotation.Z, node.LocalRotation.W),
                    new Vector3(node.LocalScale.X, node.LocalScale.Y, node.LocalScale.Z));
            }
            else if (node.PlacedConnectorRef is { } piece)
            {
                prefab = piece;
                placement = GodotFrames.ModelNodeTransform(
                    new Vector3(node.SitePosition.X, node.SitePosition.Y, node.SitePosition.Z),
                    new Quaternion(node.SiteRotation.X, node.SiteRotation.Y, node.SiteRotation.Z, node.SiteRotation.W),
                    Vector3.One);
            }
            else
            {
                _log($"[Periapsis.Godot] facility '{node.Name}' has neither tiers nor a connector piece; skipped");
                FacilitiesBuilt++;
                return true;
            }

            if (ready?.Error is { } extractError)
                throw extractError;
            FacilityModelResult result;
            if (ready is not null)
            {
                result = ready.Result!;
            }
            else
            {
                var extractStarted = Time.GetTicksUsec();
                result = _source.Extract(prefab);
                var extractMs = (Time.GetTicksUsec() - extractStarted) / 1000.0;
                _syncExtractMs += extractMs;
                LoadTimeline.AddWork("space centre extraction", extractMs);
            }
            if (result.RootNode is null)
            {
                _log($"[Periapsis.Godot] facility '{node.Name}' prefab did not resolve; skipped");
                SwapIn(node.Name);
                FacilitiesBuilt++;
                return true;
            }

            var name = node.Tiers is null ? $"{node.Name}_{result.RootNode.Name}" : node.Name;
            if (!_collisionFrozen)
            {
                var collisionStarted = Time.GetTicksUsec();
                var collision = _collisionBuilder.AddRosterNode(node, _collisionIndex++, result.RootNode);
                var collisionMs = (Time.GetTicksUsec() - collisionStarted) / 1000.0;
                _collisionMs += collisionMs;
                LoadTimeline.AddWork("space centre collision", collisionMs);
                if (collision.Authored > 0)
                    _log($"[Periapsis.Godot] collision for '{name}': {collision.Authored} authored "
                        + $"({collision.Meshes} mesh, {collision.Boxes} box, {collision.Capsules} capsule), {collision.GroundShapes} ground, {collision.Triangles} triangles");
            }
            var holder = new Node3D { Name = name, Transform = placement, Visible = !_retiring.ContainsKey(name) };
            SiteRoot.AddChild(holder);
            _holders[name] = holder;
            MeshesChanged();
            _current = node;
            _tree = new FacilityTreeBuild(holder, result, _textures, generateLods: true);
        }
        catch (Exception ex)
        {
            _log($"[Periapsis.Godot] facility '{node.Name}' failed to build ({ex.GetType().Name}: {ex.Message}); skipped");
            _tree = null;
            _current = null;
            SwapIn(node.Name);
            FacilitiesBuilt++;
        }
        return true;
    }

    /// <summary>Plan 591: the site-local height a prop's origin is put at (null keeps the authored one); set by the head, which knows the ground.</summary>
    public Func<FacilitySiteSource.SiteProp, double, IReadOnlyList<(double X, double Z)>, float?>? PropLocalY { get; set; }

    /// <summary>The lowest vertex height of a prop's tree and the footprint points (the lowest vertices' extent corners and middle), in the prop's axes with its own scale applied, origin at 0.</summary>
    private static (double LowY, List<(double X, double Z)> Footprint) BaseOf(Periapsis.Data.Model.ObjectNode root, (float X, float Y, float Z) rootScale, (float X, float Y, float Z, float W) rootRotation)
    {
        // Plan 630: the DRAWN geometry only, with every object's own rotation, as FacilityTreeBuild builds it: collision-only meshes (a slab's collider reaches 1.6 m under its drawn base),
        // inactive objects and the occlusion copies are not drawn, and left-out geometry put the origin 1.6 m too low (the slab floated by that much).
        var verts = new List<(double X, double Y, double Z)>();
        var chain = new List<Periapsis.Data.Model.ObjectNode>();
        void Walk(Periapsis.Data.Model.ObjectNode n, bool isRoot)
        {
            if (!isRoot && (!n.IsActive || n.Name.Contains("_occlusion", StringComparison.OrdinalIgnoreCase)))
                return;
            if (!isRoot)
                chain.Add(n);
            foreach (var m in n.Meshes)
            {
                if (m.IsCollision || m.VertexCount == 0 || m.Submeshes.Count == 0)
                    continue;
                for (var i = 0; i + 2 < m.Positions.Length; i += 3)
                {
                    var v = new System.Numerics.Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]);
                    // Innermost object first: scale, rotate, move, then the parent's.
                    for (var k = chain.Count - 1; k >= 0; k--)
                    {
                        var o = chain[k];
                        v = new System.Numerics.Vector3(v.X * o.Scale[0], v.Y * o.Scale[1], v.Z * o.Scale[2]);
                        v = System.Numerics.Vector3.Transform(v, new System.Numerics.Quaternion(o.Rotation[0], o.Rotation[1], o.Rotation[2], o.Rotation[3]));
                        v += new System.Numerics.Vector3(o.Position[0], o.Position[1], o.Position[2]);
                    }
                    // The root object's own transform is the prop's placement: scale, then its rotation (the monolith is authored lying down, rotated 90 degrees about x to stand).
                    v = new System.Numerics.Vector3(v.X * rootScale.X, v.Y * rootScale.Y, v.Z * rootScale.Z);
                    v = System.Numerics.Vector3.Transform(v, new System.Numerics.Quaternion(rootRotation.X, rootRotation.Y, rootRotation.Z, rootRotation.W));
                    verts.Add((v.X, v.Y, v.Z));
                }
            }
            foreach (var c in n.Children)
                Walk(c, false);
            if (!isRoot)
                chain.RemoveAt(chain.Count - 1);
        }
        Walk(root, true);
        if (verts.Count == 0)
            return (0, new List<(double, double)> { (0, 0) });
        var low = verts.Min(v => v.Y);
        var bottom = verts.Where(v => v.Y < low + 0.05).ToList();
        double x0 = bottom.Min(v => v.X), x1 = bottom.Max(v => v.X), z0 = bottom.Min(v => v.Z), z1 = bottom.Max(v => v.Z);
        return (low, new List<(double, double)> { (x0, z0), (x0, z1), (x1, z0), (x1, z1), ((x0 + x1) / 2, (z0 + z1) / 2), ((x0 + x1) / 2, z0), ((x0 + x1) / 2, z1), (x0, (z0 + z1) / 2), (x1, (z0 + z1) / 2) });
    }

    private Queue<FacilitySiteSource.SiteProp>? _propQueue;
    private FacilityTreeBuild? _propTree;

    /// <summary>The props built under the site node so far (plan 591), by name.</summary>
    public IReadOnlyCollection<string> PropNames => _propNames;

    private readonly List<string> _propNames = new();
    private readonly List<(FacilitySiteSource.SiteProp Prop, Periapsis.Data.Model.ObjectNode Root)> _propRoots = new();

    private void AddPropCollision(FacilityCollisionWorldBuilder builder, FacilitySiteSource.SiteProp prop, Periapsis.Data.Model.ObjectNode root)
    {
        var counts = builder.AddFacility(null, -1, root, prop.LocalPosition, prop.LocalRotation, prop.LocalScale);
        _log($"[Periapsis.Godot] collision for site prop '{prop.Name}': {counts.Authored} authored, {counts.Triangles} triangles");
    }

    /// <summary>Each built prop as placed (its site-local position after <see cref="PropLocalY"/>).</summary>
    public Dictionary<string, FacilitySiteSource.SiteProp> PlacedProps { get; } = new();

    /// <summary>True once the site's props (the monolith) are built or skipped. Call <see cref="StepProps"/> each frame once <see cref="Done"/>.</summary>
    public bool PropsDone => _propQueue is { Count: 0 } && _propTree is null;

    /// <summary>
    /// Plan 591: builds the plain props that hang under the space centre's scene object but are no roster node (the monolith 2 km north, docs/17 §5.3), one per call, under the site node
    /// at their own transform in the site's axes. They stay put when the site is re-anchored (the site node carries them).
    /// </summary>
    public void StepProps()
    {
        if (PropsDone)
            return;
        _propQueue ??= new Queue<FacilitySiteSource.SiteProp>(_source.Props);
        var deadline = Time.GetTicksUsec() + (ulong)(BudgetMs * 1000.0);
        if (_propTree is not null)
        {
            _propTree.Step(deadline);
            if (_propTree.Done)
            {
                _propTree = null;
                MeshesChanged();
            }
            return;
        }
        if (_propQueue.Count == 0)
            return;
        var prop = _propQueue.Dequeue();
        try
        {
            var result = _source.Extract(prop.Ref);
            if (result.RootNode is null)
            {
                _log($"[Periapsis.Godot] site prop '{prop.Name}' did not resolve; skipped");
                return;
            }
            // The prop's authored height is in the plateau's numbers (the site's ground plane is y = 24.8); 2 km away the ground is the terrain's, so the head says where the origin goes
            // from the mesh's own base: its lowest vertex and the points of its footprint, in site axes relative to the origin (scaled).
            var (lowY, footprint) = BaseOf(result.RootNode, prop.LocalScale, (prop.LocalRotation.X, prop.LocalRotation.Y, prop.LocalRotation.Z, prop.LocalRotation.W));
            if (PropLocalY?.Invoke(prop, lowY, footprint) is { } y)
                prop = prop with { LocalPosition = (prop.LocalPosition.X, y, prop.LocalPosition.Z) };
            var holder = new Node3D
            {
                Name = prop.Name,
                Transform = GodotFrames.ModelNodeTransform(
                    new Vector3(prop.LocalPosition.X, prop.LocalPosition.Y, prop.LocalPosition.Z),
                    new Quaternion(prop.LocalRotation.X, prop.LocalRotation.Y, prop.LocalRotation.Z, prop.LocalRotation.W),
                    new Vector3(prop.LocalScale.X, prop.LocalScale.Y, prop.LocalScale.Z)),
            };
            SiteRoot.AddChild(holder);
            _holders[prop.Name] = holder;
            MeshesChanged();
            _propNames.Add(prop.Name);
            PlacedProps[prop.Name] = prop;
            // Solid like the roster's objects (plan 591): its colliders go into the facility world at the same placement; a rebuilt world gets them again.
            _propRoots.Add((prop, result.RootNode));
            AddPropCollision(_collisionBuilder, prop, result.RootNode);
            _log($"[Periapsis.Godot] site prop '{prop.Name}' at ({prop.LocalPosition.X:F1}, {prop.LocalPosition.Y:F1}, {prop.LocalPosition.Z:F1}) scale {prop.LocalScale.X:F1}");
            _propTree = new FacilityTreeBuild(holder, result, _textures, generateLods: true);
        }
        catch (Exception ex)
        {
            _log($"[Periapsis.Godot] site prop '{prop.Name}' failed to build ({ex.GetType().Name}: {ex.Message}); skipped");
        }
    }

    /// <summary>The animators of the built facilities (plan 398: the flag poles' cloth and rope), under the named facility or the whole site when <paramref name="facility"/> is null.</summary>
    public List<FacilityAnimator> Animators(string? facility = null) =>
        facility is null ? FacilityAnimator.Under(SiteRoot) : _holders.TryGetValue(facility, out var holder) ? FacilityAnimator.Under(holder) : new List<FacilityAnimator>();

    /// <summary>Every drawn mesh under the named facility (or under the whole site when <paramref name="facility"/> is null).</summary>
    // Plan 2285: the walk ran for every ray cast of a launch clamp (the ground probe of VesselNodes), about 100 KiB of iterators and collection
    // enumerators a call. The list is kept while the site's tree is the same: stored only when no building is running (a building's meshes arrive
    // over frames), and dropped whenever a holder is added or removed or a tree changes (MeshesChanged, _meshVersion).
    public IEnumerable<MeshInstance3D> Meshes(string? facility = null)
    {
        if (_tree is not null || _propTree is not null)
            return WalkMeshes(facility);
        if (_meshCacheVersion != _meshVersion)
        {
            _meshCache.Clear();
            _meshCacheVersion = _meshVersion;
        }
        var key = facility ?? string.Empty;
        if (!_meshCache.TryGetValue(key, out var list))
        {
            list = WalkMeshes(facility).ToList();
            _meshCache[key] = list;
        }
        return list;
    }

    private IEnumerable<MeshInstance3D> WalkMeshes(string? facility)
    {
        var roots = facility is null ? new[] { (Node)SiteRoot } : _holders.TryGetValue(facility, out var h) ? new Node[] { h } : Array.Empty<Node>();
        return roots.SelectMany(Collect);
    }

    /// <summary>Plan 2285: the site's holders, or their trees, changed; the cached mesh lists are no longer the drawn ones.</summary>
    private void MeshesChanged() => _meshVersion++;

    private int _meshVersion;
    private int _meshCacheVersion = -1;
    private readonly Dictionary<string, List<MeshInstance3D>> _meshCache = new(StringComparer.Ordinal);

    private static IEnumerable<MeshInstance3D> Collect(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mesh)
                yield return mesh;
            foreach (var deeper in Collect(child))
                yield return deeper;
        }
    }

    /// <summary>Ray cast (world space) against the drawn facility meshes; the hit point and the mesh.</summary>
    public bool TryRayCast(Vector3 originWorld, Vector3 directionWorld, out Vector3 hitWorld, out MeshInstance3D? mesh, string? facility = null) =>
        _rayCast.TryCast(Meshes(facility), originWorld, directionWorld, out hitWorld, out mesh);
}
