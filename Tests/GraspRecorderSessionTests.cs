using NUnit.Framework;
using Phase = GraspKit.GraspRecorderSession.Phase;
using Signal = GraspKit.GraspRecorderSession.Signal;

namespace GraspKit.Tests
{
    /// <summary>
    /// The recording procedure, walked through with booleans. It is performed by someone in a
    /// headset with a tool in one hand, so every rule is one they would otherwise have to
    /// discover by getting it wrong.
    /// </summary>
    public class GraspRecorderSessionTests
    {
        private const float Frame = 1f / 72f;

        private GraspRecorderSession _session;

        private bool _chord, _left, _right, _buttonLeft, _buttonRight;
        private int _tools;

        [SetUp]
        public void SetUp()
        {
            _session = new GraspRecorderSession { ToggleHoldSeconds = 1f, ClearHoldSeconds = 1.5f };
            _chord = _left = _right = _buttonLeft = _buttonRight = false;
            _tools = 0;
        }

        private GraspRecorderSession.Output Step(float dt = Frame)
        {
            return _session.Step(new GraspRecorderSession.Input(
                _chord, _tools, _left, _right, _buttonLeft, _buttonRight, dt));
        }

        /// <summary>Run for a stretch of time and report the one signal raised in it, if any.</summary>
        private Signal Run(float seconds, out GraspRecorderSession.Output last)
        {
            Signal seen = Signal.None;
            last = default;

            for (float t = 0f; t < seconds; t += Frame)
            {
                last = Step();
                if (last.Signal == Signal.None) continue;

                Assert.AreEqual(Signal.None, seen, "Two signals in one stretch.");
                seen = last.Signal;
            }

            return seen;
        }

        private Signal Run(float seconds) => Run(seconds, out _);

        private void HoldInLeft()
        {
            _tools = 1;
            _left = true;
            _right = false;
        }

        private void HoldInRight()
        {
            _tools = 1;
            _left = false;
            _right = true;
        }

        private void HoldInBoth()
        {
            _tools = 1;
            _left = _right = true;
        }

        private void LetGo()
        {
            _tools = 0;
            _left = _right = false;
        }

        private void TurnOn()
        {
            _session.SetOn(true);
            Step();
        }

        /// <summary>A take recorded and confirmed, with the tool in the left hand.</summary>
        private void RecordOnce()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Step();
            _buttonLeft = false;
            Assert.AreEqual(Signal.Record, Step().Signal);

            _session.ConfirmRecorded();
        }

        // ── Switching on and off ────────────────────────────────────────────────

        [Test]
        public void It_starts_switched_off()
        {
            Assert.AreEqual(Phase.Off, Step().Phase);
            Assert.IsFalse(_session.IsOn);
        }

        [Test]
        public void Holding_the_chord_switches_it_on()
        {
            _chord = true;

            Assert.AreEqual(Signal.TurnedOn, Run(1.1f));
            Assert.IsTrue(_session.IsOn);
        }

        [Test]
        public void A_brush_of_the_chord_does_nothing()
        {
            _chord = true;
            Assert.AreEqual(Signal.None, Run(0.6f));

            _chord = false;
            Step();

            _chord = true;
            Assert.AreEqual(Signal.None, Run(0.6f), "Two short holds do not add up to a long one.");
            Assert.IsFalse(_session.IsOn);
        }

        [Test]
        public void One_hold_is_one_toggle_however_long_it_lasts()
        {
            _chord = true;

            Assert.AreEqual(Signal.TurnedOn, Run(5f));
            Assert.IsTrue(_session.IsOn);
        }

        [Test]
        public void Holding_it_again_switches_it_off()
        {
            _chord = true;
            Run(1.1f);
            _chord = false;
            Step();

            _chord = true;

            Assert.AreEqual(Signal.TurnedOff, Run(1.1f));
            Assert.AreEqual(Phase.Off, Step().Phase);
        }

        [Test]
        public void A_held_chord_reports_how_far_along_it_is()
        {
            Assert.AreEqual(0f, Step().ToggleProgress);

            _chord = true;
            Run(0.5f, out GraspRecorderSession.Output half);

            Assert.AreEqual(0.5f, half.ToggleProgress, 0.05f);
        }

        [Test]
        public void Once_it_has_toggled_the_chord_reports_nothing_further()
        {
            // Or the prompt would go on asking the wearer to keep holding.
            _chord = true;
            Run(1.2f, out GraspRecorderSession.Output after);

            Assert.AreEqual(0f, after.ToggleProgress);
        }

        [Test]
        public void A_stalled_frame_does_not_count_as_a_held_chord()
        {
            _chord = true;

            Assert.AreEqual(Signal.None, Step(10f).Signal);
            Assert.IsFalse(_session.IsOn);
        }

        [Test]
        public void Switched_off_nothing_is_suspended_and_nothing_records()
        {
            HoldInLeft();
            Step();
            _buttonLeft = true;
            Step();
            _buttonLeft = false;

            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.Off, output.Phase);
            Assert.AreEqual(Signal.None, output.Signal);
            Assert.IsFalse(output.SuspendLeft || output.SuspendRight);
        }

        // ── Choosing the tool and the hand ──────────────────────────────────────

        [Test]
        public void With_no_tool_in_a_hand_it_waits()
        {
            TurnOn();

            Assert.AreEqual(Phase.WaitingForTool, Step().Phase);
        }

        [Test]
        public void Two_tools_are_one_too_many()
        {
            TurnOn();
            _tools = 2;

            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.TooManyTools, output.Phase);
            Assert.IsFalse(output.SuspendLeft || output.SuspendRight);
        }

        [Test]
        public void A_tool_in_both_hands_leaves_no_hand_to_record()
        {
            TurnOn();
            HoldInBoth();

            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.TwoHands, output.Phase);
            Assert.IsFalse(output.SuspendLeft || output.SuspendRight);
        }

        [Test]
        public void The_hand_not_holding_the_tool_is_the_one_recorded()
        {
            TurnOn();
            HoldInLeft();

            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.Ready, output.Phase);
            Assert.AreEqual(GraspHand.Left, output.HoldingHand);
            Assert.AreEqual(GraspHand.Right, output.RecordingHand);
        }

        [Test]
        public void Only_the_hand_being_recorded_is_stopped_from_grabbing()
        {
            TurnOn();
            HoldInRight();

            GraspRecorderSession.Output output = Step();

            Assert.IsTrue(output.SuspendLeft);
            Assert.IsFalse(output.SuspendRight,
                "Suspending the hand that holds the tool would make it drop it.");
        }

        // ── Recording ───────────────────────────────────────────────────────────

        [Test]
        public void A_press_records_when_it_is_let_go()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Assert.AreEqual(Signal.None, Run(0.3f),
                "Held longer it would clear, so a press cannot be acted on until it ends.");

            _buttonLeft = false;
            Assert.AreEqual(Signal.Record, Step().Signal);
            Assert.AreEqual(Signal.None, Step().Signal, "Once.");
        }

        [Test]
        public void The_button_is_the_one_on_the_hand_holding_the_tool()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonRight = true;
            Step();
            _buttonRight = false;

            Assert.AreEqual(Signal.None, Step().Signal,
                "The recorded hand's own buttons are busy shaping its fingers.");
        }

        [Test]
        public void A_button_already_down_when_the_tool_is_picked_up_is_not_a_press()
        {
            // The tool is in the right hand and the LEFT button is down — which means nothing,
            // the left hand is the one being recorded. Then the tool changes hands with that
            // button still held.
            TurnOn();
            HoldInRight();
            Step();
            _buttonLeft = true;
            Step();

            HoldInLeft();
            Run(0.3f);
            _buttonLeft = false;

            Assert.AreEqual(Signal.None, Step().Signal,
                "Or the act of picking a tool up would record it.");

            _buttonLeft = true;
            Step();
            _buttonLeft = false;
            Assert.AreEqual(Signal.Record, Step().Signal, "The next press is a real one.");
        }

        [Test]
        public void A_long_hold_clears_and_does_not_also_record()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Assert.AreEqual(Signal.Clear, Run(2f, out GraspRecorderSession.Output held));
            Assert.AreEqual(1f, held.ClearProgress, 1e-4f);

            _buttonLeft = false;
            Assert.AreEqual(Signal.None, Step().Signal);
        }

        [Test]
        public void A_take_that_was_not_confirmed_changes_nothing()
        {
            // The hand may have been out of view: a Record signal is only a request.
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Step();
            _buttonLeft = false;
            Step();

            Assert.AreEqual(Phase.Ready, Step().Phase);
        }

        [Test]
        public void Changing_hands_starts_the_press_again()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Run(0.2f);

            LetGo();
            Step();
            _buttonLeft = false;
            _buttonRight = true;
            HoldInRight();
            Step();
            _buttonRight = false;

            Assert.AreEqual(Signal.None, Step().Signal);
        }

        // ── RECORD and CHECK ────────────────────────────────────────────────────

        [Test]
        public void In_record_mode_tools_are_held_loosely()
        {
            TurnOn();
            Assert.IsFalse(Step().ReplayGrasps, "Waiting for a tool.");

            HoldInLeft();
            Assert.IsFalse(Step().ReplayGrasps,
                "Or the holding hand is pulled into its own grasp, where the other must go.");
        }

        [Test]
        public void With_recording_off_grasps_are_replayed()
        {
            HoldInLeft();

            Assert.IsTrue(Step().ReplayGrasps);
        }

        [Test]
        public void A_take_goes_straight_into_check_where_grasps_are_replayed()
        {
            RecordOnce();

            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.Check, output.Phase);
            Assert.IsTrue(output.ReplayGrasps);
            Assert.IsFalse(output.SuspendLeft || output.SuspendRight,
                "Both hands may grab, or the grasp cannot be tried.");
        }

        [Test]
        public void Letting_go_and_picking_the_tool_up_again_is_still_check()
        {
            // The obvious way to look at a grasp, and the one the first version got wrong.
            RecordOnce();

            LetGo();
            Assert.AreEqual(Phase.Check, Step().Phase);

            HoldInRight();
            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.Check, output.Phase);
            Assert.IsTrue(output.ReplayGrasps);
        }

        [Test]
        public void Check_lasts_until_it_is_left()
        {
            RecordOnce();

            Assert.AreEqual(Signal.None, Run(5f, out GraspRecorderSession.Output output));
            Assert.AreEqual(Phase.Check, output.Phase);
        }

        [Test]
        public void The_record_button_leaves_check_for_record([Values(true, false)] bool left)
        {
            RecordOnce();
            LetGo();
            Step();

            if (left) _buttonLeft = true; else _buttonRight = true;
            GraspRecorderSession.Output pressed = Step();

            Assert.AreEqual(Signal.Rearmed, pressed.Signal);
            Assert.AreEqual(Phase.WaitingForTool, pressed.Phase);
            Assert.IsFalse(pressed.ReplayGrasps);
        }

        [Test]
        public void The_press_that_leaves_check_does_not_also_put_it_back()
        {
            RecordOnce();
            LetGo();
            Step();

            _buttonLeft = true;
            Assert.AreEqual(Signal.Rearmed, Step().Signal);

            Assert.AreEqual(Signal.None, Run(0.5f, out GraspRecorderSession.Output held),
                "One press is one switch, however long it is held.");
            Assert.AreEqual(Phase.WaitingForTool, held.Phase);
        }

        [Test]
        public void Leaving_check_with_the_tool_in_hand_does_not_record_it()
        {
            RecordOnce();
            Step();

            _buttonLeft = true;
            GraspRecorderSession.Output pressed = Step();

            Assert.AreEqual(Phase.Ready, pressed.Phase);
            Assert.AreEqual(Signal.Rearmed, pressed.Signal);

            _buttonLeft = false;
            Assert.AreEqual(Signal.None, Step().Signal, "That press changed the mode.");

            _buttonLeft = true;
            Step();
            _buttonLeft = false;
            Assert.AreEqual(Signal.Record, Step().Signal, "This one records.");
        }

        [Test]
        public void With_empty_hands_the_record_button_goes_to_check()
        {
            TurnOn();
            Step();

            _buttonRight = true;
            GraspRecorderSession.Output pressed = Step();

            Assert.AreEqual(Signal.EnteredCheck, pressed.Signal);
            Assert.AreEqual(Phase.Check, pressed.Phase);
            Assert.IsTrue(pressed.ReplayGrasps);
        }

        [Test]
        public void With_a_tool_in_hand_the_record_button_records_and_does_not_change_mode()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Assert.AreEqual(Phase.Ready, Step().Phase);
            _buttonLeft = false;

            Assert.AreEqual(Signal.Record, Step().Signal);
        }

        [Test]
        public void A_button_still_down_when_the_tool_is_put_down_does_not_change_mode()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Step();
            LetGo();

            Assert.AreEqual(Signal.None, Run(0.5f, out GraspRecorderSession.Output output));
            Assert.AreEqual(Phase.WaitingForTool, output.Phase);
        }

        [Test]
        public void A_take_that_was_refused_stays_in_record()
        {
            TurnOn();
            HoldInLeft();
            Step();

            _buttonLeft = true;
            Step();
            _buttonLeft = false;
            Assert.AreEqual(Signal.Record, Step().Signal);

            // No ConfirmRecorded: the hand could not be read.
            GraspRecorderSession.Output output = Step();

            Assert.AreEqual(Phase.Ready, output.Phase);
            Assert.IsFalse(output.ReplayGrasps);
        }

        [Test]
        public void Switching_recording_off_leaves_check_too()
        {
            RecordOnce();

            _session.SetOn(false);
            Assert.AreEqual(Phase.Off, Step().Phase);

            _session.SetOn(true);
            Assert.AreEqual(Phase.Ready, Step().Phase, "Recording starts in RECORD.");
        }

        [Test]
        public void The_chord_switches_recording_off_from_check()
        {
            RecordOnce();

            _chord = true;
            Assert.AreEqual(Signal.TurnedOff, Run(1.2f, out GraspRecorderSession.Output output));
            Assert.AreEqual(Phase.Off, output.Phase);
            Assert.IsTrue(output.ReplayGrasps);
        }
    }
}
