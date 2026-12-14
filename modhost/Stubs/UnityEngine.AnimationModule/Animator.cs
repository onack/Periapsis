// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace UnityEngine
{
    // Plan 2311 (ADR-020): the animator family a compiled mod binds to (TacLifeSupport.dll and BackgroundResources.dll; member shapes from modsigs).
    // Nothing is animated here: the animator keeps what is set on it, so a mod that reads a state or a clip sees what it wrote. [H]: an animator plays no
    // geometry, as the legacy animation player (Animation.cs) does not.

    /// <summary>A runtime animator controller (its states and clips are not built).</summary>
    public class RuntimeAnimatorController : Object
    {
    }

    /// <summary>An animator controller that swaps clips per name, over another controller.</summary>
    public class AnimatorOverrideController : RuntimeAnimatorController
    {
        private readonly System.Collections.Generic.Dictionary<string, AnimationClip> _clips = new System.Collections.Generic.Dictionary<string, AnimationClip>();

        public AnimatorOverrideController()
        {
        }

        /// <summary>The clip a state name is overridden with, or null.</summary>
        public AnimationClip this[string name]
        {
            get => _clips.TryGetValue(name ?? "", out var clip) ? clip : null;
            set => _clips[name ?? ""] = value;
        }

        /// <summary>The controller this one overrides.</summary>
        public RuntimeAnimatorController runtimeAnimatorController { get; set; }
    }

    /// <summary>What an animator is in at a moment: the state's path hash and how far through it the play head is.</summary>
    public struct AnimatorStateInfo
    {
        public int fullPathHash { get; set; }

        public float normalizedTime { get; set; }
    }

    /// <summary>An animator: it keeps its controller, its layers and the state it was last asked to play.</summary>
    public class Animator : Object
    {
        private AnimatorStateInfo _state;

        /// <summary>The number of layers (one: no layers are built).</summary>
        public int layerCount => 1;

        /// <summary>The playback speed (kept; nothing is animated).</summary>
        public float speed { get; set; } = 1f;

        /// <summary>The controller the animator plays.</summary>
        public RuntimeAnimatorController runtimeAnimatorController { get; set; }

        /// <summary>Whether the animator logs its warnings (none are logged here).</summary>
        public bool logWarnings { get; set; }

        /// <summary>Plays a state by its hash on a layer from a time; the state is recorded, not animated.</summary>
        public void Play(int stateNameHash, int layer, float normalizedTime) =>
            _state = new AnimatorStateInfo { fullPathHash = stateNameHash, normalizedTime = normalizedTime };

        /// <summary>Advances the animator by a time; nothing moves here.</summary>
        public void Update(float deltaTime)
        {
        }

        /// <summary>The state a layer is in, as last played.</summary>
        public AnimatorStateInfo GetCurrentAnimatorStateInfo(int layerIndex) => _state;
    }
}
