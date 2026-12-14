// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;

// Plan 1630: the particle module's stand-in (UnityEngine.ParticleSystem and ParticleSystemRenderer in UnityEngine.ParticleSystemModule). Every name and
// signature is one the corpus references (the load census, modsigs: SmokeScreen's 51 references); behaviour and shapes follow the engine vendor's public
// script reference. Recorded data only: an emitted particle is kept with what it was given, read back and replaced by the mod, and nothing moves or is
// drawn [H: no particle simulation in the layer; the head draws its own exhaust].

namespace UnityEngine
{
    /// <summary>Where a system's particles live. Numbers [P] (the public reference's order).</summary>
    public enum ParticleSystemSimulationSpace
    {
        Local = 0,
        World = 1,
        Custom = 2,
    }

    /// <summary>Plan 2332: which values a curve uses. Numbers [P] (the public reference's order).</summary>
    public enum ParticleSystemCurveMode
    {
        Constant = 0,
        Curve = 1,
        TwoCurves = 2,
        TwoConstants = 3,
    }

    /// <summary>
    /// A particle system: its settings modules and the particles emitted into it, kept in order. Plan 1631: adding one adds its renderer (the public
    /// reference: a system comes with its renderer) [P].
    /// </summary>
    [RequireComponent(typeof(ParticleSystemRenderer))]
    public partial class ParticleSystem : Component, Periapsis.ModHost.Native.Engine.IEngineTickable
    {
        /// <summary>
        /// Plan 1633: one frame of the system's own simulation (the script reference: the system ages its particles, removes those whose lifetime is over and
        /// moves each by its velocity; a force over lifetime adds to the velocity) [P]. Measured before: SmokeScreen's particles all sat at the emitter and none
        /// ever died (128 at full power grew to 204 at zero throttle), because SmokeScreen leaves motion and ageing to the system. A force range adds its mean [H].
        /// </summary>
        void Periapsis.ModHost.Native.Engine.IEngineTickable.EngineTick(float deltaTime)
        {
            if (_particles.Count == 0 || deltaTime <= 0f)
                return;
            var force = forceOverLifetimeEnabled
                ? new Vector3((forceX.constantMin + forceX.constantMax) * 0.5f, (forceY.constantMin + forceY.constantMax) * 0.5f, (forceZ.constantMin + forceZ.constantMax) * 0.5f)
                : Vector3.zero;
            var kept = 0;
            for (var i = 0; i < _particles.Count; i++)
            {
                var p = _particles[i];
                p.remainingLifetime -= deltaTime;
                if (p.remainingLifetime <= 0f)
                    continue;
                p.velocity += force * deltaTime;
                p.position += p.velocity * deltaTime;
                _particles[kept++] = p;
            }
            _particles.RemoveRange(kept, _particles.Count - kept);
        }

        private readonly List<Particle> _particles = new List<Particle>();

        internal int maxParticles = 1000; // [P] the reference's default
        internal ParticleSystemSimulationSpace simulationSpace = ParticleSystemSimulationSpace.Local;
        internal bool emissionEnabled = true;
        internal bool colorOverLifetimeEnabled;
        internal bool forceOverLifetimeEnabled;
        internal MinMaxCurve forceX, forceY, forceZ;

        public int particleCount => _particles.Count;

        private static readonly List<ParticleSystem> Live = new List<ParticleSystem>();

        public ParticleSystem()
        {
            lock (Live)
                Live.Add(this);
        }

        /// <summary>
        /// Plan 1633 (not a loader literal): every system that holds particles now and is not destroyed (the host reads them out for the head to draw);
        /// destroyed systems are dropped from the list here.
        /// </summary>
        /// <summary>Plan 1633 (not a loader literal, a measurement): calls of Emit, GetParticles and SetParticles across all systems.</summary>
        public static readonly long[] PeriapsisCalls = new long[3];

        public static void PeriapsisHolding(List<ParticleSystem> into)
        {
            into.Clear();
            lock (Live)
            {
                Live.RemoveAll(s => s == null);
                foreach (var s in Live)
                    if (s._particles.Count > 0 && s.gameObject != null)
                        into.Add(s);
            }
        }

        /// <summary>Plan 1633 (not a loader literal): the particles as recorded, without a copy (read only).</summary>
        public IReadOnlyList<Particle> PeriapsisParticles => _particles;

        public MainModule main => new MainModule(this);

        public EmissionModule emission => new EmissionModule(this);

        public ColorOverLifetimeModule colorOverLifetime => new ColorOverLifetimeModule(this);

        public ForceOverLifetimeModule forceOverLifetime => new ForceOverLifetimeModule(this);

        /// <summary>Adds <paramref name="count"/> particles with the given values, up to the system's maximum.</summary>
        public void Emit(EmitParams emitParams, int count)
        {
            PeriapsisCalls[0]++;
            for (var i = 0; i < count && _particles.Count < maxParticles; i++)
                _particles.Add(new Particle
                {
                    position = emitParams.position,
                    velocity = emitParams.velocity,
                    startSize = emitParams.startSize,
                    startLifetime = emitParams.startLifetime,
                    remainingLifetime = emitParams.startLifetime,
                    rotation = emitParams.rotation,
                    angularVelocity = emitParams.angularVelocity,
                    startColor = emitParams.startColor,
                });
        }

        /// <summary>Copies the particles into <paramref name="particles"/>; returns how many were copied.</summary>
        public int GetParticles(Particle[] particles)
        {
            PeriapsisCalls[1]++;
            if (particles == null)
                return 0;
            var n =Math.Min(particles.Length, _particles.Count);
            _particles.CopyTo(0, particles, 0, n);
            return n;
        }

        /// <summary>Replaces the particles with the first <paramref name="size"/> of <paramref name="particles"/> (a particle with no lifetime left is dropped).</summary>
        public void SetParticles(Particle[] particles, int size)
        {
            PeriapsisCalls[2]++;
            _particles.Clear();
            if (particles == null)
                return;
            for (var i = 0; i < Math.Min(size, particles.Length); i++)
                if (particles[i].remainingLifetime > 0f)
                    _particles.Add(particles[i]);
        }

        public void Clear(bool withChildren) => _particles.Clear();

        /// <summary>One particle's values.</summary>
        public struct Particle
        {
            public Vector3 position { get; set; }
            public Vector3 velocity { get; set; }
            public float startSize { get; set; }
            public float startLifetime { get; set; }
            public float remainingLifetime { get; set; }
            public float rotation { get; set; }
            public float angularVelocity { get; set; }
            public Color32 startColor { get; set; }
        }

        /// <summary>The values one emitted particle starts with.</summary>
        public struct EmitParams
        {
            public Vector3 position { get; set; }
            public Vector3 velocity { get; set; }
            public float startSize { get; set; }
            public float startLifetime { get; set; }
            public float rotation { get; set; }
            public float angularVelocity { get; set; }
            public Color32 startColor { get; set; }
        }

        /// <summary>A value or a range (the stand-in keeps both ends).</summary>
        public partial struct MinMaxCurve
        {
            public MinMaxCurve(float min, float max)
            {
                constantMin = min;
                constantMax = max;
                mode = ParticleSystemCurveMode.TwoConstants;
                curve = null;
                curveMultiplier = 1f;
            }

            public float constantMin { get; set; }
            public float constantMax { get; set; }

            /// <summary>Plan 2332: which of the values the curve uses (the smoke mod's size reader branches on it). Two constants when made from a range.</summary>
            public ParticleSystemCurveMode mode { get; set; }

            /// <summary>Plan 2332: the curve, when the mode is a curve (none here).</summary>
            public AnimationCurve curve { get; set; }

            /// <summary>Plan 2332: the scale applied to <see cref="curve"/> [P: the reference's default 1].</summary>
            public float curveMultiplier { get; set; }
        }

        /// <summary>A colour or a gradient (the stand-in keeps the gradient).</summary>
        public partial struct MinMaxGradient
        {
            public MinMaxGradient(Gradient gradient) => this.gradient = gradient;

            public Gradient gradient { get; set; }
        }

        /// <summary>The system's main settings; writes go to the system (a module is a view of it, as in the reference).</summary>
        public struct MainModule
        {
            private readonly ParticleSystem _s;

            internal MainModule(ParticleSystem s) => _s = s;

            public int maxParticles
            {
                get => _s.maxParticles;
                set => _s.maxParticles = Math.Max(0, value);
            }

            public ParticleSystemSimulationSpace simulationSpace => _s.simulationSpace;
        }

        public struct EmissionModule
        {
            private readonly ParticleSystem _s;

            internal EmissionModule(ParticleSystem s) => _s = s;

            public bool enabled
            {
                get => _s.emissionEnabled;
                set => _s.emissionEnabled = value;
            }
        }

        public struct ColorOverLifetimeModule
        {
            private readonly ParticleSystem _s;

            internal ColorOverLifetimeModule(ParticleSystem s) => _s = s;

            public bool enabled
            {
                get => _s.colorOverLifetimeEnabled;
                set => _s.colorOverLifetimeEnabled = value;
            }

            public MinMaxGradient color
            {
                get => _s.colorOverLifetime_value;
                set => _s.colorOverLifetime_value = value;
            }
        }

        internal MinMaxGradient colorOverLifetime_value;

        public struct ForceOverLifetimeModule
        {
            private readonly ParticleSystem _s;

            internal ForceOverLifetimeModule(ParticleSystem s) => _s = s;

            public bool enabled
            {
                get => _s.forceOverLifetimeEnabled;
                set => _s.forceOverLifetimeEnabled = value;
            }

            public MinMaxCurve x
            {
                get => _s.forceX;
                set => _s.forceX = value;
            }

            public MinMaxCurve y
            {
                get => _s.forceY;
                set => _s.forceY = value;
            }

            public MinMaxCurve z
            {
                get => _s.forceZ;
                set => _s.forceZ = value;
            }
        }

        /// <summary>
        /// Plan 2332: the size-over-lifetime settings (the smoke mod's size-curve reader reads them off a model's own system). A view of the system, as the
        /// other modules; nothing sets them here (the host reads no prefab's particle settings), so off, one axis and size zero [H: the reference's defaults].
        /// </summary>
        public SizeOverLifetimeModule sizeOverLifetime => new SizeOverLifetimeModule(this);

        internal bool sizeOverLifetimeEnabled;
        internal bool sizeOverLifetimeSeparateAxes;
        internal MinMaxCurve sizeOverLifetimeSize;

        public struct SizeOverLifetimeModule
        {
            private readonly ParticleSystem _s;

            internal SizeOverLifetimeModule(ParticleSystem s) => _s = s;

            public bool enabled
            {
                get => _s.sizeOverLifetimeEnabled;
                set => _s.sizeOverLifetimeEnabled = value;
            }

            public bool separateAxes
            {
                get => _s.sizeOverLifetimeSeparateAxes;
                set => _s.sizeOverLifetimeSeparateAxes = value;
            }

            public MinMaxCurve size
            {
                get => _s.sizeOverLifetimeSize;
                set => _s.sizeOverLifetimeSize = value;
            }
        }
    }

    /// <summary>Draws a particle system (nothing is drawn); its size limit is kept.</summary>
    public class ParticleSystemRenderer : Renderer
    {
        public float maxParticleSize { get; set; } = 0.5f; // [P] the reference's default
    }
}
