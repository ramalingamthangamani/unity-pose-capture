using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// The rules of a recording session, with no scene, no rig and no library in them — what the
    /// recorder should be doing given what the hands and buttons are doing.
    ///
    /// <b>THERE ARE TWO MODES WHILE RECORDING IS ON, AND THE RECORD BUTTON SWITCHES BETWEEN THEM.</b>
    /// <list type="bullet">
    /// <item><b>RECORD</b> — every tool is held loosely, wherever it was taken, so the hand
    /// holding it is not in the other hand's way. Hold the tool in ONE hand (that chooses it),
    /// put the OTHER hand on it, and press the record button on the hand HOLDING the tool.</item>
    /// <item><b>CHECK</b> — recorded grasps are replayed, exactly as they will be in use. A take
    /// goes straight into it, so the grasp just recorded can be tried: let go, pick the tool up
    /// with either hand, look. Press the record button again to go back to RECORD.</item>
    /// </list>
    ///
    /// ⚠ THE TWO CANNOT BE ONE. A tool snapped into the holding hand's recorded grasp sits in
    /// exactly the place the other hand has to reach, so recording needs replay OFF; and a grasp
    /// cannot be judged without seeing it, so checking needs replay ON. An earlier version tried
    /// to infer which was wanted from how the tool changed hands, and a wearer who simply let go
    /// and picked the tool up again — the obvious way to check — got the wrong one.
    ///
    /// ⚠ A PRESS RECORDS ON RELEASE. The same button held longer clears, so the press cannot be
    /// acted on until it is known which of the two it was.
    ///
    /// ⚠ A BUTTON ALREADY DOWN IS NOT A PRESS. After any change of mode, hand or tool a button
    /// must be seen UP once before it counts, or the press that switched modes would also record.
    /// </summary>
    public sealed class GraspRecorderSession
    {
        public enum Phase
        {
            /// <summary>Recording is switched off. The kit only replays.</summary>
            Off,
            /// <summary>RECORD mode, and no tool is in a hand.</summary>
            WaitingForTool,
            /// <summary>RECORD mode, and more than one tool is held — which one is meant?</summary>
            TooManyTools,
            /// <summary>RECORD mode, and both hands hold the one tool — neither is free.</summary>
            TwoHands,
            /// <summary>RECORD mode, one tool in one hand: the other hand is being lined up.</summary>
            Ready,
            /// <summary>CHECK mode: grasps are replayed so they can be looked at.</summary>
            Check,
        }

        public enum Signal
        {
            None,
            TurnedOn,
            TurnedOff,
            Record,
            Clear,
            /// <summary>CHECK was left for RECORD.</summary>
            Rearmed,
            /// <summary>RECORD was left for CHECK without a take.</summary>
            EnteredCheck,
        }

        public readonly struct Input
        {
            public readonly bool ChordHeld;
            public readonly int HeldTools;
            public readonly bool ToolInLeft;
            public readonly bool ToolInRight;
            public readonly bool ButtonLeft;
            public readonly bool ButtonRight;
            public readonly float DeltaSeconds;

            public Input(bool chordHeld, int heldTools, bool toolInLeft, bool toolInRight,
                         bool buttonLeft, bool buttonRight, float deltaSeconds)
            {
                ChordHeld = chordHeld;
                HeldTools = heldTools;
                ToolInLeft = toolInLeft;
                ToolInRight = toolInRight;
                ButtonLeft = buttonLeft;
                ButtonRight = buttonRight;
                DeltaSeconds = deltaSeconds;
            }
        }

        public readonly struct Output
        {
            public readonly Phase Phase;
            public readonly Signal Signal;
            /// <summary>The hand holding the tool. Meaningful in Ready.</summary>
            public readonly GraspHand HoldingHand;
            /// <summary>The hand being recorded. Meaningful in Ready.</summary>
            public readonly GraspHand RecordingHand;
            public readonly bool SuspendLeft;
            public readonly bool SuspendRight;
            /// <summary>0–1: how far a held button is toward clearing.</summary>
            public readonly float ClearProgress;
            /// <summary>0–1: how far the chord has been held toward switching recording on or
            /// off. Above zero only while it is held and has not yet toggled.</summary>
            public readonly float ToggleProgress;

            public Output(Phase phase, Signal signal, GraspHand holdingHand,
                          GraspHand recordingHand, bool suspendLeft, bool suspendRight,
                          float clearProgress, float toggleProgress)
            {
                Phase = phase;
                Signal = signal;
                HoldingHand = holdingHand;
                RecordingHand = recordingHand;
                SuspendLeft = suspendLeft;
                SuspendRight = suspendRight;
                ClearProgress = clearProgress;
                ToggleProgress = toggleProgress;
            }

            /// <summary>
            /// Whether recorded grasps should be replayed right now: with recording off, and in
            /// CHECK. In RECORD every tool is held loosely.
            /// </summary>
            public bool ReplayGrasps => Phase == Phase.Off || Phase == Phase.Check;
        }

        /// <summary>Seconds the chord must be held to switch recording on or off.</summary>
        public float ToggleHoldSeconds = 1f;

        /// <summary>Seconds the record button must be held to clear instead of record.</summary>
        public float ClearHoldSeconds = 1.5f;

        /// <summary>The longest stretch of time one step may cover. See <see cref="GraspSolver"/>.</summary>
        public const float MaxStepSeconds = 0.1f;

        private bool _on;
        private float _toggleProgress;
        private float _chordTime;
        private bool _chordSpent;

        private bool _check;

        /// <summary>The mode switch: either record button, in CHECK or with empty hands.</summary>
        private bool _modeArmed;

        private bool _haveHolder;
        private GraspHand _holder;

        private bool _buttonArmed;
        private bool _buttonWasDown;
        private float _buttonTime;
        private bool _clearFired;

        public bool IsOn => _on;

        /// <summary>True in CHECK mode.</summary>
        public bool IsChecking => _on && _check;

        /// <summary>Switch recording on or off directly, as the chord would.</summary>
        public void SetOn(bool on)
        {
            _on = on;
            _check = false;
            ResetTake();
        }

        /// <summary>
        /// Said by the recorder once a take has actually been written, and what moves the
        /// session into CHECK. Until it is said a Record signal is only a request: the hand may
        /// have been out of view, and a session that moved on with nothing recorded would be
        /// lying.
        /// </summary>
        public void ConfirmRecorded()
        {
            if (!_on) return;

            _check = true;
            ResetTake();
        }

        public Output Step(in Input input)
        {
            float dt = Mathf.Clamp(input.DeltaSeconds, 0f, MaxStepSeconds);
            Signal signal = StepChord(input.ChordHeld, dt);

            _toggleProgress = !input.ChordHeld || _chordSpent
                ? 0f
                : ToggleHoldSeconds <= 0f ? 1f : Mathf.Clamp01(_chordTime / ToggleHoldSeconds);

            if (!_on) return Idle(Phase.Off, signal);

            bool anyButton = input.ButtonLeft || input.ButtonRight;

            if (_check)
            {
                if (!PressedModeSwitch(anyButton)) return Idle(Phase.Check, signal);

                _check = false;
                ResetTake();
                if (signal == Signal.None) signal = Signal.Rearmed;
            }

            if (input.HeldTools == 0)
            {
                ResetTake();

                if (PressedModeSwitch(anyButton))
                {
                    _check = true;
                    if (signal == Signal.None) signal = Signal.EnteredCheck;
                    return Idle(Phase.Check, signal);
                }

                return Idle(Phase.WaitingForTool, signal);
            }

            // A tool is in a hand: its buttons record, and do not switch modes.
            _modeArmed = false;

            if (input.HeldTools > 1)
            {
                ResetTake();
                return Idle(Phase.TooManyTools, signal);
            }

            if (input.ToolInLeft && input.ToolInRight)
            {
                ResetTake();
                return Idle(Phase.TwoHands, signal);
            }

            GraspHand holder = input.ToolInLeft ? GraspHand.Left : GraspHand.Right;

            if (!_haveHolder || _holder != holder)
            {
                _haveHolder = true;
                _holder = holder;
                DisarmButton();
            }

            bool down = holder == GraspHand.Left ? input.ButtonLeft : input.ButtonRight;
            float clearProgress = 0f;

            if (!_buttonArmed)
            {
                // Waits for the button to be seen UP once. See the class summary.
                if (!down) _buttonArmed = true;
            }
            else if (down)
            {
                _buttonTime += dt;
                clearProgress = ClearHoldSeconds <= 0f
                    ? 1f
                    : Mathf.Clamp01(_buttonTime / ClearHoldSeconds);

                if (!_clearFired && _buttonTime >= ClearHoldSeconds)
                {
                    _clearFired = true;
                    if (signal == Signal.None) signal = Signal.Clear;
                }
            }
            else if (_buttonWasDown)
            {
                if (!_clearFired && signal == Signal.None) signal = Signal.Record;

                _buttonTime = 0f;
                _clearFired = false;
            }

            _buttonWasDown = _buttonArmed && down;

            GraspHand recording = GraspMath.Opposite(holder);
            return new Output(Phase.Ready, signal, holder, recording,
                              recording == GraspHand.Left, recording == GraspHand.Right,
                              clearProgress, _toggleProgress);
        }

        // ── Pieces ──────────────────────────────────────────────────────────────

        private Signal StepChord(bool held, float dt)
        {
            if (!held)
            {
                _chordTime = 0f;
                _chordSpent = false;
                return Signal.None;
            }

            // One hold is one toggle: without this the mode would flip back a second later
            // while the wearer was still letting go.
            if (_chordSpent) return Signal.None;

            _chordTime += dt;
            if (_chordTime < ToggleHoldSeconds) return Signal.None;

            _chordSpent = true;
            _on = !_on;
            _check = false;
            ResetTake();
            return _on ? Signal.TurnedOn : Signal.TurnedOff;
        }

        /// <summary>
        /// A press of either record button as a MODE switch. True once per press, and only for
        /// a press that began after the buttons were last seen up.
        /// </summary>
        private bool PressedModeSwitch(bool anyButton)
        {
            if (!anyButton)
            {
                _modeArmed = true;
                return false;
            }

            if (!_modeArmed) return false;

            _modeArmed = false;
            return true;
        }

        private void ResetTake()
        {
            _haveHolder = false;
            DisarmButton();
        }

        private void DisarmButton()
        {
            _buttonArmed = false;
            _buttonWasDown = false;
            _buttonTime = 0f;
            _clearFired = false;
        }

        private Output Idle(Phase phase, Signal signal)
            => new Output(phase, signal, GraspHand.Left, GraspHand.Right, false, false, 0f,
                          _toggleProgress);
    }
}
