using NUnit.Framework;
using UnityEngine;
using static GraspKit.Tests.GraspTestSupport;

namespace GraspKit.Tests
{
    /// <summary>
    /// The settle and the finger blend, stepped by hand. Both are eases over TIME, and a frame
    /// is not a fixed amount of it.
    /// </summary>
    public class GraspSolverTests
    {
        private static readonly Pose Wrist = new Pose(
            new Vector3(0.2f, 1.1f, 0.4f), Quaternion.Euler(0f, 45f, 10f));

        private static readonly Pose Target = new Pose(
            new Vector3(0f, -0.03f, 0.09f), Quaternion.Euler(80f, 0f, 0f));

        private static readonly Pose Caught = new Pose(
            new Vector3(0.35f, 1.0f, 0.5f), Quaternion.Euler(0f, 0f, 60f));

        [Test]
        public void The_tool_starts_exactly_where_the_hand_caught_it()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.2f);

            AreEqual(Caught, solver.Evaluate(Wrist), "A grab must not begin with a jump.");
        }

        [Test]
        public void With_no_settle_time_it_is_in_place_at_once()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0f);

            AreEqual(GraspMath.ToWorld(Wrist, Target), solver.Step(Wrist, 0.011f));
        }

        [Test]
        public void It_arrives_once_the_settle_time_has_passed()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.2f);

            Pose pose = default;
            for (int i = 0; i < 20; i++) pose = solver.Step(Wrist, 0.0111f);

            Assert.AreEqual(1f, solver.Progress, 1e-4f);
            AreEqual(GraspMath.ToWorld(Wrist, Target), pose);
        }

        [Test]
        public void Part_way_through_it_is_part_way_there()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.2f);

            Pose pose = solver.Step(Wrist, 0.1f);
            Pose end = GraspMath.ToWorld(Wrist, Target);

            float travelled = (pose.position - Caught.position).magnitude;
            float whole = (end.position - Caught.position).magnitude;

            Assert.AreEqual(0.5f, travelled / whole, 0.02f);
        }

        [Test]
        public void A_stalled_frame_does_not_finish_the_settle()
        {
            // A hitch hands in seconds of delta. Swallowed whole, the tool would teleport into
            // the hand exactly when the application stuttered.
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.5f);

            solver.Step(Wrist, 3f);

            Assert.AreEqual(GraspSolver.MaxStepSeconds / 0.5f, solver.Progress, 1e-4f);
        }

        [Test]
        public void Asking_where_the_tool_is_does_not_move_time_on()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.2f);
            solver.Step(Wrist, 0.05f);

            float before = solver.Progress;
            solver.Evaluate(Wrist);
            solver.Evaluate(Wrist);

            Assert.AreEqual(before, solver.Progress);
        }

        [Test]
        public void A_settled_tool_goes_where_the_wrist_goes()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0f);
            solver.Step(Wrist, 0.011f);

            var moved = new Pose(Wrist.position + Vector3.right, Quaternion.Euler(30f, 200f, 0f));

            AreEqual(GraspMath.ToWorld(moved, Target), solver.Step(moved, 0.011f));
        }

        [Test]
        public void A_negative_delta_does_not_run_time_backwards()
        {
            var solver = new GraspSolver();
            solver.Begin(Wrist, Caught, Target, 0.2f);
            solver.Step(Wrist, 0.05f);

            float before = solver.Progress;
            solver.Step(Wrist, -1f);

            Assert.AreEqual(before, solver.Progress);
        }

        // ── Fingers ─────────────────────────────────────────────────────────────

        [Test]
        public void Fingers_close_over_the_blend_time_and_open_again()
        {
            var blend = new GraspFingerBlend { Target = 1f };

            blend.Step(0.05f, 0.1f);
            Assert.AreEqual(0.5f, blend.Weight, 1e-4f);

            blend.Step(0.1f, 0.1f);
            Assert.AreEqual(1f, blend.Weight, 1e-4f);

            blend.Target = 0f;
            Assert.IsTrue(blend.IsActive, "Still opening: there is still something to write.");

            blend.Step(0.1f, 0.1f);
            Assert.AreEqual(0f, blend.Weight, 1e-4f);
            Assert.IsFalse(blend.IsActive);
        }

        [Test]
        public void With_no_blend_time_the_fingers_snap()
        {
            var blend = new GraspFingerBlend { Target = 1f };

            Assert.AreEqual(1f, blend.Step(0f, 0f));
        }

        [Test]
        public void A_second_call_in_the_same_frame_closes_nothing_further()
        {
            var blend = new GraspFingerBlend { Target = 1f };
            blend.Step(0.02f, 0.1f);

            float before = blend.Weight;
            blend.Step(0f, 0.1f);

            Assert.AreEqual(before, blend.Weight);
        }

        [Test]
        public void A_stalled_frame_does_not_snap_the_fingers_shut()
        {
            var blend = new GraspFingerBlend { Target = 1f };

            blend.Step(5f, 0.4f);

            Assert.AreEqual(GraspSolver.MaxStepSeconds / 0.4f, blend.Weight, 1e-4f);
        }
    }
}
