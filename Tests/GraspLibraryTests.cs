using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static GraspKit.Tests.GraspTestSupport;

namespace GraspKit.Tests
{
    /// <summary>
    /// What the library keeps, what it answers, and what it refuses. It is asked once per grab
    /// and believed, so a wrong answer here is a tool held wrong for the whole grab.
    /// </summary>
    public class GraspLibraryTests
    {
        private static readonly Pose Placement = new Pose(
            new Vector3(0.02f, -0.04f, 0.06f), Quaternion.Euler(10f, 20f, 30f));

        private GraspLibrary _library;

        [SetUp]
        public void SetUp()
        {
            _library = Library();

            // The autosave hook cannot tell a test's in-memory library from a person's unsaved
            // one, and says so as a warning on every change.
            LogAssert.ignoreFailingMessages = false;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_library);

        private bool Record(string id, GraspHand hand, GraspHandShape shape = null,
                            GraspFrame frame = GraspFrame.Wrist)
            => _library.Record(id, hand, frame, Placement, shape);

        // ── Recording ───────────────────────────────────────────────────────────

        [Test]
        public void A_recorded_grasp_is_found_under_its_tool_and_hand()
        {
            Assert.IsTrue(Record("Scalpel", GraspHand.Right, Shape("s", 10f)));

            GraspEntry entry = _library.Find("Scalpel", GraspHand.Right);

            Assert.NotNull(entry);
            AreEqual(Placement, entry.Local);
            Assert.AreEqual(19, entry.Shape.Joints.Length);
            Assert.IsNull(_library.Find("Scalpel", GraspHand.Left));
            Assert.IsNull(_library.Find("scalpel", GraspHand.Right), "Ids are case-sensitive.");
        }

        [Test]
        public void Recording_again_replaces_and_does_not_add()
        {
            Record("Scalpel", GraspHand.Right);
            _library.Record("Scalpel", GraspHand.Right, GraspFrame.Wrist,
                            new Pose(Vector3.one, Quaternion.identity), null);

            Assert.AreEqual(1, _library.Entries.Count);
            AreEqual(Vector3.one, _library.Find("Scalpel", GraspHand.Right).Position);
        }

        [Test]
        public void A_new_take_keeps_the_fingers_that_were_left_free()
        {
            // Which fingers stay free is a decision about the tool, not about one take of it.
            Record("Driller", GraspHand.Right, Shape("s", 10f));
            _library.SetFreeFingers("Driller", GraspHand.Right, GraspFingers.Index);

            Record("Driller", GraspHand.Right, Shape("s", 40f));

            Assert.AreEqual(GraspFingers.Index,
                            _library.Find("Driller", GraspHand.Right).FreeFingers);
        }

        [Test]
        public void The_recording_is_a_copy_of_the_shape_it_was_given()
        {
            GraspHandShape shape = Shape("s", 10f);
            Record("Scalpel", GraspHand.Right, shape);

            shape.Joints[0] = Quaternion.Euler(0f, 0f, 170f);

            Assert.Greater(Quaternion.Angle(
                shape.Joints[0], _library.Find("Scalpel", GraspHand.Right).Shape.Joints[0]), 1f,
                "The recorder reuses one scratch shape for every take.");
        }

        [Test]
        public void A_grasp_with_no_tool_id_is_refused()
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("no tool id"));

            Assert.IsFalse(Record("  ", GraspHand.Right));
            Assert.AreEqual(0, _library.Entries.Count);
        }

        [Test]
        public void An_all_zero_rotation_is_refused()
        {
            LogAssert.Expect(LogType.Error,
                             new System.Text.RegularExpressions.Regex("all-zero rotation"));

            Assert.IsFalse(_library.Record("Scalpel", GraspHand.Right, GraspFrame.Wrist,
                                           new Pose(Vector3.zero, default), null));
        }

        [Test]
        public void A_damaged_shape_is_stored_as_no_shape()
        {
            GraspHandShape shape = Shape("s", 10f);
            shape.JointCounts = new[] { 1, 1, 1, 1, 1 };

            Record("Scalpel", GraspHand.Right, shape);

            Assert.IsTrue(_library.Find("Scalpel", GraspHand.Right).Shape.IsEmpty);
        }

        [Test]
        public void Removing_a_grasp_leaves_the_other_hand_alone()
        {
            Record("Scalpel", GraspHand.Right);
            Record("Scalpel", GraspHand.Left);

            Assert.IsTrue(_library.Remove("Scalpel", GraspHand.Right));
            Assert.IsFalse(_library.Remove("Scalpel", GraspHand.Right));
            Assert.NotNull(_library.Find("Scalpel", GraspHand.Left));
        }

        [Test]
        public void Every_change_is_announced()
        {
            int changes = 0;
            void Count(GraspLibrary l) { if (l == _library) changes++; }

            GraspLibrary.Changed += Count;
            try
            {
                Record("Scalpel", GraspHand.Right);
                _library.SetFreeFingers("Scalpel", GraspHand.Right, GraspFingers.Thumb);
                _library.Remove("Scalpel", GraspHand.Right);
            }
            finally
            {
                GraspLibrary.Changed -= Count;
            }

            Assert.AreEqual(3, changes);
        }

        // ── Resolving ───────────────────────────────────────────────────────────

        [Test]
        public void Nothing_recorded_resolves_to_nothing()
        {
            Assert.IsFalse(_library.TryResolve("Scalpel", GraspHand.Right, true, out _));
        }

        [Test]
        public void A_hand_with_its_own_recording_gets_it_unmirrored()
        {
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            Record("Scalpel", GraspHand.Right, Shape("s", 10f));
            _library.Record("Scalpel", GraspHand.Left, GraspFrame.Wrist,
                            new Pose(Vector3.up, Quaternion.identity), Shape("s", 50f));

            Assert.IsTrue(_library.TryResolve("Scalpel", GraspHand.Left, true,
                                              out GraspResolved resolved));

            Assert.IsFalse(resolved.Mirrored, "A real recording always beats a mirrored one.");
            AreEqual(Vector3.up, resolved.Local.position);
        }

        [Test]
        public void The_other_hand_is_served_by_mirroring()
        {
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            Record("Scalpel", GraspHand.Right, Shape("s", 10f));

            Assert.IsTrue(_library.TryResolve("Scalpel", GraspHand.Left, true,
                                              out GraspResolved resolved));

            Assert.IsTrue(resolved.Mirrored);
            Assert.IsTrue(resolved.HasShape);
            AreEqual(GraspMath.MirrorPlacement(Placement, ReflectedRight, ReflectedLeft,
                                               GraspMirrorAxis.X), resolved.Local);
        }

        [Test]
        public void Mirroring_can_be_declined_per_tool()
        {
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            Record("Scalpel", GraspHand.Right);

            Assert.IsFalse(_library.TryResolve("Scalpel", GraspHand.Left, false, out _));
        }

        [Test]
        public void A_wrist_grasp_is_not_mirrored_until_the_hands_are_known()
        {
            // A guessed mirror puts the tool through the palm. No mirror costs a free grab.
            Record("Scalpel", GraspHand.Right);

            Assert.IsFalse(_library.CanMirrorWristGrasps);
            Assert.IsFalse(_library.TryResolve("Scalpel", GraspHand.Left, true, out _));
        }

        [Test]
        public void Hands_that_are_not_mirror_images_are_refused()
        {
            LogAssert.Expect(LogType.Warning,
                             new System.Text.RegularExpressions.Regex("mirror-image"));

            _library.SetHandAxes(ReflectedRight, ReflectedRight);

            Assert.IsFalse(_library.CanMirrorWristGrasps);
        }

        [Test]
        public void An_imported_grab_point_grasp_mirrors_about_its_own_axis()
        {
            // It needs no hand axes: its two frames are reflections about one local axis.
            Record("Punch", GraspHand.Right, null, GraspFrame.GrabPoint);

            Assert.IsTrue(_library.TryResolve("Punch", GraspHand.Left, true,
                                              out GraspResolved resolved));

            Assert.AreEqual(GraspFrame.GrabPoint, resolved.Frame);
            Assert.IsFalse(resolved.HasShape);
            AreEqual(GraspMath.MirrorAcrossAxis(Placement, GraspMirrorAxis.X), resolved.Local);
        }

        [Test]
        public void The_frame_travels_with_the_answer()
        {
            Record("Punch", GraspHand.Right, null, GraspFrame.GrabPoint);
            Record("Scalpel", GraspHand.Right);

            _library.TryResolve("Punch", GraspHand.Right, true, out GraspResolved punch);
            _library.TryResolve("Scalpel", GraspHand.Right, true, out GraspResolved scalpel);

            Assert.AreEqual(GraspFrame.GrabPoint, punch.Frame);
            Assert.AreEqual(GraspFrame.Wrist, scalpel.Frame);
        }

        // ── Moving between a headset and the editor ─────────────────────────────

        [Test]
        public void A_library_survives_being_written_out_and_read_back()
        {
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            Record("Scalpel", GraspHand.Right, Shape("s", 10f));
            _library.SetFreeFingers("Scalpel", GraspHand.Right, GraspFingers.Index);

            GraspLibrary other = Library();
            try
            {
                Assert.AreEqual(1, other.MergeJson(_library.ToJson()));

                GraspEntry entry = other.Find("Scalpel", GraspHand.Right);
                Assert.NotNull(entry);
                AreEqual(Placement, entry.Local);
                Assert.AreEqual(19, entry.Shape.Joints.Length);
                Assert.AreEqual("s", entry.Shape.SkeletonId);
                Assert.AreEqual(GraspFingers.Index, entry.FreeFingers);
                Assert.IsTrue(other.CanMirrorWristGrasps);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void Merging_replaces_only_the_grasps_it_brings()
        {
            Record("Scalpel", GraspHand.Right);
            Record("Mallet", GraspHand.Right);

            GraspLibrary incoming = Library();
            try
            {
                incoming.Record("Scalpel", GraspHand.Right, GraspFrame.Wrist,
                                new Pose(Vector3.one, Quaternion.identity), null);

                Assert.AreEqual(1, _library.MergeJson(incoming.ToJson()));
            }
            finally
            {
                Object.DestroyImmediate(incoming);
            }

            Assert.AreEqual(2, _library.Entries.Count);
            AreEqual(Vector3.one, _library.Find("Scalpel", GraspHand.Right).Position);
            AreEqual(Placement.position, _library.Find("Mallet", GraspHand.Right).Position);
        }

        [Test]
        public void Text_that_is_not_a_grasp_file_is_refused()
        {
            Record("Scalpel", GraspHand.Right);

            Assert.AreEqual(-1, _library.MergeJson("this is not json"));
            Assert.AreEqual(1, _library.Entries.Count);
        }
    }
}
