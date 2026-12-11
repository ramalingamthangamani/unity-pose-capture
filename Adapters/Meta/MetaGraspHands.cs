using System;
using Oculus.Interaction;
using Oculus.Interaction.Input;
using UnityEngine;

namespace GraspKit.Adapters.Meta
{
    /// <summary>
    /// One of the wearer's two hands as Meta's Interaction SDK draws it: where its wrist is, how
    /// its fingers are curled, and — while a tool with a recorded grasp is held — the recorded
    /// curl laid over the live one.
    ///
    /// <b>⚠ NOTHING IS ADDED TO THE RIG.</b> The hand is found at runtime and this object is
    /// plain C#, so a rig needs no component, no prefab edit and no re-copy of a stand-in rig
    /// for the kit to work on it.
    ///
    /// <b>⚠ THE FINGERS ARE WRITTEN IN THE HAND VISUAL'S OWN UPDATE EVENT.</b> The SDK poses
    /// every joint and then raises <c>WhenHandVisualUpdated</c>; writing there lands after
    /// every one of its writes and before anything is drawn, with no execution order to get
    /// wrong. The visual is all that is touched — the hand DATA the interactors read is left
    /// exactly as tracked, so poke, ray and grab are unaffected.
    ///
    /// <b>⚠ THE LIVE CURL IS READ FROM THE HAND DATA, NOT BACK OFF THE TRANSFORMS.</b> This
    /// writes those transforms. On a frame the SDK skips its own write they still hold the last
    /// blend, and reading that back as "live" would blend a blend.
    /// </summary>
    public sealed class MetaGraspHand
    {
        private readonly GraspFingerBlend _blend = new GraspFingerBlend();

        private HandVisual _visual;
        private object _owner;
        private GraspHandShape _shape;
        private GraspFingers _free;
        private float _blendSeconds;
        private float _lastStepTime;
        private bool _warnedSkeleton;

        internal MetaGraspHand(GraspHand side) => Side = side;

        public GraspHand Side { get; }

        /// <summary>Raised after the hand has been posed and the fingers written, every time
        /// the SDK updates it. A held tool re-places itself here so it cannot trail the hand
        /// by a frame.</summary>
        public event Action Updated;

        /// <summary>The visual in use, or null when no live hand is up for this side.</summary>
        public HandVisual Visual => IsUsable(_visual) ? _visual : null;

        // ── Finding the hand ────────────────────────────────────────────────────

        internal bool Resolve()
        {
            if (IsUsable(_visual)) return true;

            Bind(FindLiveVisual(Side));
            return _visual != null;
        }

        private void Bind(HandVisual visual)
        {
            if (_visual != null) _visual.WhenHandVisualUpdated -= HandleVisualUpdated;

            _visual = visual;

            if (_visual != null) _visual.WhenHandVisualUpdated += HandleVisualUpdated;
        }

        internal void Unbind() => Bind(null);

        private static bool IsUsable(HandVisual visual)
            => visual != null && visual.isActiveAndEnabled && visual.Hand != null;

        /// <summary>
        /// The hand visual the wearer is actually looking at.
        ///
        /// ⚠ A Meta rig carries hand visuals that are not hands: each distance-grab interactor
        /// holds a whole ghost hand as its reticle. They are told apart STRUCTURALLY — a ghost
        /// lives under an interactor, a real hand does not — never by name.
        /// </summary>
        private static HandVisual FindLiveVisual(GraspHand side)
        {
            Handedness wanted = side == GraspHand.Left ? Handedness.Left : Handedness.Right;
            HandVisual fallback = null;

            foreach (HandVisual candidate in UnityEngine.Object.FindObjectsByType<HandVisual>(
                         FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!IsUsable(candidate) || candidate.Hand.Handedness != wanted) continue;
                if (candidate.Joints == null || candidate.Joints.Count == 0) continue;

                if (candidate.GetComponentInParent<IInteractor>(true) != null)
                {
                    if (fallback == null) fallback = candidate;
                    continue;
                }

                return candidate;
            }

            return fallback;
        }

        // ── Reading ─────────────────────────────────────────────────────────────

        /// <summary>The wrist as TRACKED. What a held tool follows.</summary>
        public bool TryGetWrist(out Pose wrist)
        {
            wrist = default;
            if (!Resolve()) return false;

            IHand hand = _visual.Hand;
            return hand.IsTrackedDataValid && hand.GetRootPose(out wrist);
        }

        /// <summary>
        /// The wrist as DRAWN. What a recording is measured from: the wearer lines the hand up
        /// by eye, and anything that holds the drawn hand off the tracked one is part of what
        /// they saw.
        /// </summary>
        public bool TryGetDrawnWrist(out Pose wrist)
        {
            wrist = default;
            if (!Resolve()) return false;

            Transform root = _visual.Root;
            if (root == null || !_visual.Hand.IsTrackedDataValid) return false;

            wrist = new Pose(root.position, root.rotation);
            return true;
        }

        /// <summary>The live curl of every finger, into <paramref name="shape"/>.</summary>
        public bool TryCaptureShape(GraspHandShape shape)
        {
            if (!Resolve()) return false;
            if (!_visual.Hand.GetJointPosesLocal(out ReadOnlyHandJointPoses joints)) return false;

            shape.Resize(MetaGraspSkeleton.Id, MetaGraspSkeleton.JointCounts);

            int write = 0;
            foreach (HandJointId[] finger in FingersMetadata.FINGER_TO_JOINTS)
                foreach (HandJointId id in finger)
                    shape.Joints[write++] = joints[(int)id].rotation;

            return true;
        }

        // ── Holding a shape ─────────────────────────────────────────────────────

        /// <summary>
        /// Close the fingers onto a recorded shape and keep them there until
        /// <see cref="Release"/>. The last caller owns the hand: a tool passed from one grasp
        /// to another does not have its fingers opened by the first one letting go.
        /// </summary>
        public void Hold(object owner, GraspHandShape shape, GraspFingers free, float blendSeconds)
        {
            if (shape == null || shape.IsEmpty || !shape.IsConsistent) return;

            if (shape.SkeletonId != MetaGraspSkeleton.Id ||
                shape.Joints.Length != MetaGraspSkeleton.JointTotal)
            {
                if (!_warnedSkeleton)
                {
                    _warnedSkeleton = true;
                    Debug.LogWarning(
                        $"[GraspKit] A finger shape recorded on skeleton '{shape.SkeletonId}' " +
                        $"cannot be replayed on this rig's '{MetaGraspSkeleton.Id}': joint " +
                        "rotations belong to the skeleton they were measured on. The tool is " +
                        "still placed; the fingers follow the wearer. Record the grasp again " +
                        "on this rig. Reported once per hand.");
                }

                return;
            }

            _owner = owner;
            _shape = shape;
            _free = free;
            _blendSeconds = blendSeconds;
            _blend.Target = 1f;
        }

        /// <summary>Let the fingers go back to the wearer. Ignored from anyone but the owner.</summary>
        public void Release(object owner)
        {
            if (!ReferenceEquals(_owner, owner)) return;

            _owner = null;
            _blend.Target = 0f;
        }

        private void HandleVisualUpdated()
        {
            WriteFingers();
            Updated?.Invoke();
        }

        private void WriteFingers()
        {
            if (!_blend.IsActive || _shape == null || !IsUsable(_visual)) return;

            // The event can fire more than once in a frame; the clock is what is stepped, so a
            // second call in the same frame advances nothing.
            float now = Time.unscaledTime;
            float weight = _blend.Step(now - _lastStepTime, _blendSeconds);
            _lastStepTime = now;

            if (weight <= 0f)
            {
                _shape = null;
                return;
            }

            IHand hand = _visual.Hand;
            if (!hand.IsTrackedDataValid || !hand.GetJointPosesLocal(out ReadOnlyHandJointPoses live))
                return;

            int read = 0;
            HandJointId[][] fingers = FingersMetadata.FINGER_TO_JOINTS;

            for (int f = 0; f < fingers.Length; f++)
            {
                bool free = (_free & (GraspFingers)(1 << f)) != 0;

                foreach (HandJointId id in fingers[f])
                {
                    Quaternion target = _shape.Joints[read++];
                    if (free) continue;

                    Transform joint = _visual.Joints[(int)id];
                    if (joint == null) continue;

                    joint.localRotation = Quaternion.Slerp(live[(int)id].rotation, target, weight);
                }
            }
        }
    }

    /// <summary>
    /// The hand skeleton this SDK is compiled with, described the way the kit stores shapes.
    /// Read off the SDK's own tables at runtime, so a change of skeleton upstream changes the id
    /// and old shapes are refused rather than misapplied.
    /// </summary>
    public static class MetaGraspSkeleton
    {
        private static int[] _counts;
        private static string _id;

        public static int[] JointCounts
        {
            get
            {
                if (_counts != null) return _counts;

                HandJointId[][] fingers = FingersMetadata.FINGER_TO_JOINTS;
                _counts = new int[fingers.Length];
                for (int i = 0; i < fingers.Length; i++) _counts[i] = fingers[i].Length;

                return _counts;
            }
        }

        public static int JointTotal
        {
            get
            {
                int total = 0;
                foreach (int count in JointCounts) total += count;
                return total;
            }
        }

        public static string Id
        {
            get
            {
                if (_id != null) return _id;

                _id = $"Meta.ISDK/{Constants.NUM_HAND_JOINTS}/{string.Join("-", JointCounts)}";
                return _id;
            }
        }

        /// <summary>The two hands' axes, from the SDK's own mirroring tables.</summary>
        public static void Axes(out GraspHandAxes left, out GraspHandAxes right)
        {
            HandMirroring.HandSpace l = HandMirroring.LeftHandSpace;
            HandMirroring.HandSpace r = HandMirroring.RightHandSpace;

            left = new GraspHandAxes(l.distal, l.dorsal, l.thumbSide);
            right = new GraspHandAxes(r.distal, r.dorsal, r.thumbSide);
        }
    }

    /// <summary>The wearer's two hands. Found when first asked for, and found again if the rig
    /// they were on goes away.</summary>
    public static class MetaGraspHands
    {
        private static MetaGraspHand _left;
        private static MetaGraspHand _right;

        // Statics outlive a Play session when domain reload is switched off, and these hold
        // event subscriptions into scene objects.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _left?.Unbind();
            _right?.Unbind();
            _left = null;
            _right = null;
        }

        /// <summary>The hand for a side. Never null; ask it whether it can be read.</summary>
        public static MetaGraspHand For(GraspHand side)
        {
            if (side == GraspHand.Left) return _left ??= new MetaGraspHand(GraspHand.Left);
            return _right ??= new MetaGraspHand(GraspHand.Right);
        }
    }
}
