using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// Settles a tool into its recorded place in the hand: from wherever the hand caught it to
    /// where it belongs, over a moment, and then held there.
    ///
    /// A plain object with no scene in it, so the ease is proved in a test rather than watched
    /// in a headset.
    ///
    /// ⚠ TIME IS STEPPED, NEVER SUBTRACTED. A stalled frame hands in a huge delta, and an ease
    /// that swallowed it whole would finish in one frame — the tool teleporting into the hand
    /// exactly when the application hitched. Each step is clamped.
    /// </summary>
    public sealed class GraspSolver
    {
        /// <summary>The longest stretch of time one step may cover, in seconds.</summary>
        public const float MaxStepSeconds = 0.1f;

        private Pose _startLocal = Pose.identity;
        private Pose _targetLocal = Pose.identity;
        private float _easeSeconds;
        private float _elapsed;

        /// <summary>True between <see cref="Begin"/> and <see cref="End"/>.</summary>
        public bool IsActive { get; private set; }

        /// <summary>0 when the tool was just caught, 1 once it sits in its recorded place.</summary>
        public float Progress => _easeSeconds <= 0f ? 1f : Mathf.Clamp01(_elapsed / _easeSeconds);

        /// <summary>
        /// Start holding. <paramref name="frame"/> is what the placement is measured from,
        /// <paramref name="tool"/> is where the tool is now, <paramref name="targetLocal"/> is
        /// where it belongs in the frame.
        /// </summary>
        public void Begin(Pose frame, Pose tool, Pose targetLocal, float easeSeconds)
        {
            _startLocal = GraspMath.ToLocal(frame, tool);
            _targetLocal = targetLocal;
            _easeSeconds = Mathf.Max(0f, easeSeconds);
            _elapsed = 0f;
            IsActive = true;
        }

        /// <summary>Advance by one frame and answer where the tool should be in the world.</summary>
        public Pose Step(Pose frame, float deltaSeconds)
        {
            if (!IsActive) return GraspMath.ToWorld(frame, _targetLocal);

            _elapsed += Mathf.Clamp(deltaSeconds, 0f, MaxStepSeconds);
            return Evaluate(frame);
        }

        /// <summary>
        /// Where the tool should be against a frame, WITHOUT advancing time — for a second
        /// placement in the same frame, after the hand has been given a fresher pose.
        /// </summary>
        public Pose Evaluate(Pose frame)
        {
            float t = Progress;
            float eased = t * t * (3f - 2f * t);

            var local = new Pose(
                Vector3.Lerp(_startLocal.position, _targetLocal.position, eased),
                Quaternion.Slerp(_startLocal.rotation, _targetLocal.rotation, eased));

            return GraspMath.ToWorld(frame, local);
        }

        public void End() => IsActive = false;
    }

    /// <summary>
    /// How far the fingers have closed onto a recorded shape: 0 is the wearer's own hand, 1 is
    /// the recording. Steps toward whichever it was last asked for, so a grab closes the fingers
    /// and a release opens them again rather than snapping.
    /// </summary>
    public sealed class GraspFingerBlend
    {
        /// <summary>Where the weight is heading: 1 while a tool is held, 0 after.</summary>
        public float Target { get; set; }

        public float Weight { get; private set; }

        /// <summary>True while there is anything to write — closing, held, or still opening.</summary>
        public bool IsActive => Weight > 0f || Target > 0f;

        public float Step(float deltaSeconds, float blendSeconds)
        {
            float dt = Mathf.Clamp(deltaSeconds, 0f, GraspSolver.MaxStepSeconds);

            Weight = blendSeconds <= 0f
                ? Target
                : Mathf.MoveTowards(Weight, Target, dt / blendSeconds);

            return Weight;
        }

        public void Reset()
        {
            Target = 0f;
            Weight = 0f;
        }
    }
}
