using NUnit.Framework;
using UnityEngine;
using static GraspKit.Tests.GraspTestSupport;

namespace GraspKit.Tests
{
    /// <summary>
    /// The arithmetic, proved on numbers. A mirrored grasp that is wrong puts a tool through a
    /// palm and logs nothing, so every rule here is pinned against BOTH hand conventions a
    /// skeleton can use.
    /// </summary>
    public class GraspMathTests
    {
        private static readonly Pose Sample = new Pose(
            new Vector3(0.03f, -0.05f, 0.08f), Quaternion.Euler(25f, -40f, 110f));

        // ── Frames ──────────────────────────────────────────────────────────────

        [Test]
        public void A_pose_taken_into_a_frame_comes_back_out_unchanged()
        {
            var frame = new Pose(new Vector3(1f, 2f, -3f), Quaternion.Euler(10f, 200f, -35f));
            var world = new Pose(new Vector3(1.2f, 1.7f, -2.6f), Quaternion.Euler(80f, 5f, 40f));

            AreEqual(world, GraspMath.ToWorld(frame, GraspMath.ToLocal(frame, world)));
        }

        [Test]
        public void A_local_pose_rides_with_its_frame()
        {
            var local = new Pose(new Vector3(0f, 0f, 0.1f), Quaternion.identity);
            var frame = new Pose(new Vector3(5f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));

            AreEqual(new Vector3(5.1f, 0f, 0f), GraspMath.ToWorld(frame, local).position);
        }

        // ── Identity ────────────────────────────────────────────────────────────

        [TestCase("Pin (12)", "Pin")]
        [TestCase("Pin", "Pin")]
        [TestCase("  Scalpel (3)  ", "Scalpel")]
        [TestCase("CuttingGun-Driller", "CuttingGun-Driller")]
        public void Clones_share_the_id_of_the_tool_they_copy(string name, string id)
        {
            Assert.AreEqual(id, GraspMath.DeriveId(name));
        }

        [Test]
        public void Only_a_numbered_suffix_is_a_clone_suffix()
        {
            // A rule that dropped any bracket would give a deliberately different instrument
            // the generic grasp.
            Assert.AreEqual("Pin (Left)", GraspMath.DeriveId("Pin (Left)"));
            Assert.AreEqual("Retractor (small)", GraspMath.DeriveId("Retractor (small)"));
        }

        [Test]
        public void A_nameless_object_has_no_id()
        {
            Assert.AreEqual(string.Empty, GraspMath.DeriveId(null));
            Assert.AreEqual(string.Empty, GraspMath.DeriveId("   "));
        }

        // ── Hand axes ───────────────────────────────────────────────────────────

        [Test]
        public void Two_hands_are_a_mirror_pair_under_either_convention()
        {
            Assert.IsTrue(GraspMath.IsMirrorPair(ReflectedLeft, ReflectedRight));
            Assert.IsTrue(GraspMath.IsMirrorPair(InvertedLeft, InvertedRight));
        }

        [Test]
        public void The_same_hand_twice_is_not_a_mirror_pair()
        {
            Assert.IsFalse(GraspMath.IsMirrorPair(ReflectedRight, ReflectedRight));
        }

        [Test]
        public void Axes_that_are_not_a_frame_are_never_a_mirror_pair()
        {
            Assert.IsFalse(GraspMath.IsMirrorPair(default, ReflectedRight),
                "An unfilled library has all-zero axes.");

            var skewed = new GraspHandAxes(Vector3.forward, Vector3.forward, Vector3.right);
            Assert.IsFalse(GraspMath.IsMirrorPair(skewed, ReflectedRight));
        }

        // ── Placement ───────────────────────────────────────────────────────────

        [Test]
        public void A_tool_toward_the_thumb_stays_toward_the_thumb()
        {
            var local = new Pose(ReflectedRight.ThumbSide * 0.04f, Quaternion.identity);

            Pose mirrored = GraspMath.MirrorPlacement(
                local, ReflectedRight, ReflectedLeft, GraspMirrorAxis.X);

            AreEqual(ReflectedLeft.ThumbSide * 0.04f, mirrored.position);
        }

        [Test]
        public void A_tool_toward_the_fingers_stays_toward_the_fingers_when_axes_are_inverted()
        {
            var local = new Pose(InvertedRight.Distal * 0.07f, Quaternion.identity);

            Pose mirrored = GraspMath.MirrorPlacement(
                local, InvertedRight, InvertedLeft, GraspMirrorAxis.X);

            AreEqual(InvertedLeft.Distal * 0.07f, mirrored.position);
        }

        [Test]
        public void Mirroring_twice_is_no_mirror_at_all(
            [Values(GraspMirrorAxis.X, GraspMirrorAxis.Y, GraspMirrorAxis.Z)] GraspMirrorAxis axis,
            [Values(true, false)] bool inverted)
        {
            GraspHandAxes right = inverted ? InvertedRight : ReflectedRight;
            GraspHandAxes left = inverted ? InvertedLeft : ReflectedLeft;

            Pose there = GraspMath.MirrorPlacement(Sample, right, left, axis);
            Pose back = GraspMath.MirrorPlacement(there, left, right, axis);

            AreEqual(Sample, back);
        }

        [Test]
        public void A_mirrored_placement_is_a_true_rotation(
            [Values(GraspMirrorAxis.X, GraspMirrorAxis.Y, GraspMirrorAxis.Z)] GraspMirrorAxis axis)
        {
            Pose mirrored = GraspMath.MirrorPlacement(Sample, InvertedRight, InvertedLeft, axis);
            Quaternion q = mirrored.rotation;

            Assert.AreEqual(1f, Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w), 1e-4f);
        }

        [Test]
        public void The_mirrored_tool_keeps_its_unflipped_axes_where_the_mirror_puts_them(
            [Values(true, false)] bool inverted)
        {
            GraspHandAxes right = inverted ? InvertedRight : ReflectedRight;
            GraspHandAxes left = inverted ? InvertedLeft : ReflectedLeft;

            Pose mirrored = GraspMath.MirrorPlacement(Sample, right, left, GraspMirrorAxis.X);

            // Flipping the tool about X leaves its forward and up exactly where the reflection
            // of the hand carries them, and turns its right-hand side over.
            AreEqual(GraspMath.MirrorVector(Sample.rotation * Vector3.forward, right, left),
                     mirrored.rotation * Vector3.forward);
            AreEqual(GraspMath.MirrorVector(Sample.rotation * Vector3.up, right, left),
                     mirrored.rotation * Vector3.up);
            AreEqual(-GraspMath.MirrorVector(Sample.rotation * Vector3.right, right, left),
                     mirrored.rotation * Vector3.right);
        }

        [Test]
        public void Hands_reflected_about_X_mirror_a_placement_about_X()
        {
            // The general rule has to agree with the plain reflection it generalises.
            Pose general = GraspMath.MirrorPlacement(
                Sample, ReflectedRight, ReflectedLeft, GraspMirrorAxis.X);

            AreEqual(GraspMath.MirrorAcrossAxis(Sample, GraspMirrorAxis.X), general);
        }

        [Test]
        public void The_tool_axis_turns_the_mirrored_tool_and_does_not_move_it()
        {
            Pose aboutX = GraspMath.MirrorPlacement(
                Sample, ReflectedRight, ReflectedLeft, GraspMirrorAxis.X);
            Pose aboutY = GraspMath.MirrorPlacement(
                Sample, ReflectedRight, ReflectedLeft, GraspMirrorAxis.Y);

            AreEqual(aboutX.position, aboutY.position);
            Assert.Greater(Quaternion.Angle(aboutX.rotation, aboutY.rotation), 90f);
        }

        [Test]
        public void Reflecting_about_an_axis_twice_is_no_reflection(
            [Values(GraspMirrorAxis.X, GraspMirrorAxis.Y, GraspMirrorAxis.Z)] GraspMirrorAxis axis)
        {
            AreEqual(Sample, GraspMath.MirrorAcrossAxis(
                GraspMath.MirrorAcrossAxis(Sample, axis), axis));
        }

        // ── Fingers ─────────────────────────────────────────────────────────────

        [Test]
        public void On_an_inverted_skeleton_a_joint_mirrors_to_itself()
        {
            // Which is why such a skeleton appears not to need mirroring at all.
            Quaternion curl = Quaternion.Euler(12f, -30f, 65f);

            AreEqual(curl, GraspMath.MirrorJoint(curl, InvertedRight, InvertedLeft));
        }

        [Test]
        public void On_a_reflected_skeleton_a_joint_is_reflected()
        {
            Quaternion curl = Quaternion.Euler(12f, -30f, 65f);
            var expected = new Quaternion(curl.x, -curl.y, -curl.z, curl.w);

            AreEqual(expected, GraspMath.MirrorJoint(curl, ReflectedRight, ReflectedLeft));
        }

        [Test]
        public void A_finger_that_curls_toward_the_palm_still_does_on_the_other_hand(
            [Values(true, false)] bool inverted)
        {
            GraspHandAxes right = inverted ? InvertedRight : ReflectedRight;
            GraspHandAxes left = inverted ? InvertedLeft : ReflectedLeft;

            // A curl about the thumb-side axis swings the fingertip into or out of the palm.
            Quaternion curl = Quaternion.AngleAxis(50f, right.ThumbSide);
            float towardPalm = -Vector3.Dot(curl * right.Distal, right.Dorsal);
            Assume.That(Mathf.Abs(towardPalm), Is.GreaterThan(0.5f));

            Quaternion mirrored = GraspMath.MirrorJoint(curl, right, left);

            Assert.AreEqual(towardPalm, -Vector3.Dot(mirrored * left.Distal, left.Dorsal), 1e-3f);
        }

        [Test]
        public void Mirroring_a_joint_twice_gives_it_back([Values(true, false)] bool inverted)
        {
            GraspHandAxes right = inverted ? InvertedRight : ReflectedRight;
            GraspHandAxes left = inverted ? InvertedLeft : ReflectedLeft;
            Quaternion curl = Quaternion.Euler(-20f, 15f, 70f);

            AreEqual(curl, GraspMath.MirrorJoint(
                GraspMath.MirrorJoint(curl, right, left), left, right));
        }

        [Test]
        public void Mirroring_a_shape_leaves_the_recording_alone()
        {
            GraspHandShape shape = Shape("test", 20f);
            Quaternion before = shape.Joints[5];

            GraspHandShape mirrored = GraspMath.MirrorShape(shape, ReflectedRight, ReflectedLeft);

            AreEqual(before, shape.Joints[5]);
            Assert.AreNotSame(shape.Joints, mirrored.Joints);
            Assert.AreEqual(shape.Joints.Length, mirrored.Joints.Length);
            Assert.AreEqual(shape.SkeletonId, mirrored.SkeletonId);
        }

        // ── Shapes ──────────────────────────────────────────────────────────────

        [Test]
        public void A_shape_knows_where_each_finger_starts()
        {
            GraspHandShape shape = Shape("test", 0f);

            Assert.AreEqual(0, shape.FirstJointOf(GraspFinger.Thumb));
            Assert.AreEqual(3, shape.FirstJointOf(GraspFinger.Index));
            Assert.AreEqual(15, shape.FirstJointOf(GraspFinger.Pinky));
        }

        [Test]
        public void A_shape_whose_counts_disagree_with_its_joints_is_inconsistent()
        {
            GraspHandShape shape = Shape("test", 0f);
            shape.JointCounts = new[] { 3, 4, 4, 4, 9 };

            Assert.IsFalse(shape.IsConsistent);
        }

        [Test]
        public void An_empty_shape_is_consistent_and_empty()
        {
            var shape = new GraspHandShape();

            Assert.IsTrue(shape.IsEmpty);
            Assert.IsTrue(shape.IsConsistent);
        }
    }
}
