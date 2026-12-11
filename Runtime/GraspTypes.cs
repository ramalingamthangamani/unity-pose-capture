using System;
using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// Which hand a grasp belongs to.
    ///
    /// The package's own enum, never a framework's: every grab framework ships one, each spelled
    /// differently, each in an assembly this package must not reference. The numbers are fixed
    /// because they are stored in the library asset — renumbering them would swap every recorded
    /// left-hand grasp onto the right hand, silently.
    /// </summary>
    public enum GraspHand
    {
        Left = 0,
        Right = 1,
    }

    /// <summary>One finger, thumb first. The order is the order shapes are stored in.</summary>
    public enum GraspFinger
    {
        Thumb = 0,
        Index = 1,
        Middle = 2,
        Ring = 3,
        Pinky = 4,
    }

    /// <summary>
    /// A set of fingers. Used for the fingers a grasp leaves FREE — still following the wearer's
    /// own input while the rest hold the recorded shape. An index finger left free keeps pulling
    /// a trigger the wearer can see.
    /// </summary>
    [Flags]
    public enum GraspFingers
    {
        None = 0,
        Thumb = 1 << 0,
        Index = 1 << 1,
        Middle = 1 << 2,
        Ring = 1 << 3,
        Pinky = 1 << 4,
        All = Thumb | Index | Middle | Ring | Pinky,
    }

    /// <summary>
    /// The frame a grasp's placement is measured in.
    ///
    /// <b>⚠ THE FRAME IS PART OF THE RECORDING.</b> A placement is an offset from something, and
    /// the same numbers replayed against a different something put the tool somewhere else with
    /// nothing logged. So every entry says which, and the replay side honours it.
    /// </summary>
    public enum GraspFrame
    {
        /// <summary>
        /// The hand's wrist. The default, and the only frame a finger shape can share: fingers
        /// are posed from the wrist, so a tool placed from the wrist sits in them exactly as it
        /// did when it was recorded — whichever interactor happened to make the grab.
        /// </summary>
        Wrist = 0,

        /// <summary>
        /// The grab framework's own grab point. Kept for placements imported from a library that
        /// was recorded that way. It carries no finger shape: a grab point is wherever the
        /// framework anchored that grab, and the fingers are not posed from it.
        /// </summary>
        GrabPoint = 1,
    }

    /// <summary>The local axis of a TOOL (or of a legacy grab point) a mirror flips.</summary>
    public enum GraspMirrorAxis
    {
        X = 0,
        Y = 1,
        Z = 2,
    }

    /// <summary>
    /// The three anatomical directions of one hand, in that hand's own local space.
    ///
    /// <b>This is what makes mirroring portable.</b> Every hand skeleton picks its own axes, and
    /// a left hand is a MIRROR of a right one, not a rotated copy — so "the same grasp on the
    /// other hand" cannot be written as a sign flip without knowing which axis means what. With
    /// the two hands' axes in hand, the mirror is one linear map; see
    /// <see cref="GraspMath.MirrorPlacement"/>.
    /// </summary>
    [Serializable]
    public struct GraspHandAxes
    {
        [Tooltip("From the wrist toward the fingers.")]
        public Vector3 Distal;

        [Tooltip("Out of the back of the hand.")]
        public Vector3 Dorsal;

        [Tooltip("From the little finger toward the thumb.")]
        public Vector3 ThumbSide;

        public GraspHandAxes(Vector3 distal, Vector3 dorsal, Vector3 thumbSide)
        {
            Distal = distal;
            Dorsal = dorsal;
            ThumbSide = thumbSide;
        }

        /// <summary>Three unit vectors at right angles. Anything else is not a frame.</summary>
        public bool IsValid
        {
            get
            {
                const float tolerance = 1e-3f;
                return Mathf.Abs(Distal.sqrMagnitude - 1f) < tolerance &&
                       Mathf.Abs(Dorsal.sqrMagnitude - 1f) < tolerance &&
                       Mathf.Abs(ThumbSide.sqrMagnitude - 1f) < tolerance &&
                       Mathf.Abs(Vector3.Dot(Distal, Dorsal)) < tolerance &&
                       Mathf.Abs(Vector3.Dot(Distal, ThumbSide)) < tolerance &&
                       Mathf.Abs(Vector3.Dot(Dorsal, ThumbSide)) < tolerance;
            }
        }

        /// <summary>+1 or -1: which way round the three axes run.</summary>
        public float Chirality => Vector3.Dot(Vector3.Cross(Distal, Dorsal), ThumbSide);
    }

    /// <summary>
    /// How the fingers are curled: every finger joint's LOCAL rotation, thumb first, each finger
    /// from the knuckle outward.
    ///
    /// <b>⚠ LOCAL ROTATIONS BELONG TO ONE SKELETON.</b> A joint's rotation is measured in its
    /// parent's axes, and two hand models disagree about those. <see cref="SkeletonId"/> names
    /// the skeleton the shape was taken from, and a shape is only ever replayed onto that one —
    /// on another skeleton the placement still applies and the fingers are left alone, out loud.
    /// </summary>
    [Serializable]
    public class GraspHandShape
    {
        [Tooltip("The hand skeleton this shape was recorded on. A shape is replayed only onto " +
                 "the same skeleton.")]
        public string SkeletonId = string.Empty;

        [Tooltip("How many joints each finger carries, thumb first.")]
        public int[] JointCounts = new int[0];

        [Tooltip("Every joint's local rotation, finger after finger.")]
        public Quaternion[] Joints = new Quaternion[0];

        /// <summary>True when there is nothing to replay.</summary>
        public bool IsEmpty => Joints == null || Joints.Length == 0;

        /// <summary>
        /// True when the counts and the joints agree with each other — five fingers, and exactly
        /// as many rotations as the counts add up to. A shape that fails this was damaged in the
        /// asset, and replaying it would index off the end of a finger.
        /// </summary>
        public bool IsConsistent
        {
            get
            {
                if (IsEmpty) return true;
                if (JointCounts == null || JointCounts.Length != FingerCount) return false;

                int total = 0;
                foreach (int count in JointCounts)
                {
                    if (count < 0) return false;
                    total += count;
                }

                return total == Joints.Length;
            }
        }

        public const int FingerCount = 5;

        /// <summary>Where a finger's first joint sits in <see cref="Joints"/>.</summary>
        public int FirstJointOf(GraspFinger finger)
        {
            int start = 0;
            for (int i = 0; i < (int)finger && i < JointCounts.Length; i++) start += JointCounts[i];
            return start;
        }

        /// <summary>Size the arrays for a skeleton. Every joint starts as no rotation.</summary>
        public void Resize(string skeletonId, int[] jointCounts)
        {
            SkeletonId = skeletonId ?? string.Empty;
            JointCounts = (int[])jointCounts.Clone();

            int total = 0;
            foreach (int count in JointCounts) total += count;

            Joints = new Quaternion[total];
            for (int i = 0; i < total; i++) Joints[i] = Quaternion.identity;
        }

        public void Clear()
        {
            SkeletonId = string.Empty;
            JointCounts = new int[0];
            Joints = new Quaternion[0];
        }

        public GraspHandShape Clone()
        {
            return new GraspHandShape
            {
                SkeletonId = SkeletonId,
                JointCounts = JointCounts != null ? (int[])JointCounts.Clone() : new int[0],
                Joints = Joints != null ? (Quaternion[])Joints.Clone() : new Quaternion[0],
            };
        }
    }

    /// <summary>
    /// What the library answers when asked how a tool sits in a hand: the placement, the frame
    /// it is measured in, the finger shape, and whether any of it was mirrored from the other
    /// hand rather than recorded for this one.
    /// </summary>
    public readonly struct GraspResolved
    {
        public readonly Pose Local;
        public readonly GraspFrame Frame;
        public readonly GraspHandShape Shape;
        public readonly GraspFingers FreeFingers;
        public readonly bool Mirrored;

        public GraspResolved(Pose local, GraspFrame frame, GraspHandShape shape,
                             GraspFingers freeFingers, bool mirrored)
        {
            Local = local;
            Frame = frame;
            Shape = shape;
            FreeFingers = freeFingers;
            Mirrored = mirrored;
        }

        /// <summary>Whether there is a finger shape to replay at all.</summary>
        public bool HasShape => Shape != null && !Shape.IsEmpty && Shape.IsConsistent;
    }
}
