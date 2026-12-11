using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace GraspKit.Adapters.Meta
{
    /// <summary>
    /// What the recorder needs from a Meta rig: the drawn hands, the Touch controllers' buttons
    /// and motors, and a way to stop one hand grabbing.
    ///
    /// <b>THE CONTROLS.</b> Both thumbsticks clicked in together switch recording on and off.
    /// B (right controller) or Y (left) records; held, it clears. Those two are chosen because
    /// a hand can press them while its grip is closed round a tool, and because a recording
    /// session must not fire whatever a project has put on A, X, trigger or grip.
    ///
    /// <b>⚠ SUSPENDING A HAND SWITCHES ITS GRAB INTERACTORS OFF, AND PUTS BACK ONLY WHAT IT
    /// SWITCHED OFF.</b> The hand being recorded closes its fingers with its grip — the same
    /// control that grabs — so for the length of a take it must not be able to. Interactors
    /// that were already off are never turned on by this.
    ///
    /// <b>Drop-on:</b> add it beside the <see cref="GraspRecorder"/>. It finds the rig itself.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Grasp Kit / Meta Grasp Rig")]
    public class MetaGraspRig : MonoBehaviour, IGraspRig
    {
        [Tooltip("Motor frequency for the recorder's buzzes, 0–1.")]
        [SerializeField, Range(0f, 1f)] private float _buzzFrequency = 0.5f;

        private readonly List<MonoBehaviour>[] _switchedOff =
        {
            new List<MonoBehaviour>(), new List<MonoBehaviour>(),
        };

        private readonly bool[] _suspended = new bool[2];
        private readonly bool[] _heardStick = new bool[2];
        private readonly bool[] _heardButton = new bool[2];
        private readonly float[] _buzzUntil = new float[2];
        private readonly bool[] _buzzing = new bool[2];

        // ── Hands ───────────────────────────────────────────────────────────────

        public string SkeletonId => MetaGraspSkeleton.Id;

        public bool TryGetHandAxes(out GraspHandAxes left, out GraspHandAxes right)
        {
            MetaGraspSkeleton.Axes(out left, out right);
            return GraspMath.IsMirrorPair(left, right);
        }

        public bool TryReadHand(GraspHand hand, out Pose wristWorld, GraspHandShape shape,
                                out string whyNot)
        {
            MetaGraspHand live = MetaGraspHands.For(hand);

            if (!live.TryGetDrawnWrist(out wristWorld))
            {
                whyNot = live.Visual == null
                    ? "No hand is being drawn for that side. This rig must draw hands."
                    : "It is not tracked. Bring it into view of the headset.";
                return false;
            }

            if (!live.TryCaptureShape(shape))
            {
                whyNot = "Its fingers could not be read this frame. Try again.";
                return false;
            }

            whyNot = null;
            return true;
        }

        // ── Buttons ─────────────────────────────────────────────────────────────

        public bool IsToggleChordHeld
        {
            get
            {
                bool left = StickClicked(GraspHand.Left);
                bool right = StickClicked(GraspHand.Right);
                return left && right;
            }
        }

        public bool IsRecordButtonHeld(GraspHand hand)
        {
            bool held = OVRInput.Get(OVRInput.Button.Two, ControllerOf(hand));
            Heard(held, _heardButton, hand, $"{RecordButtonName(hand)} button");
            return held;
        }

        private bool StickClicked(GraspHand hand)
        {
            bool held = OVRInput.Get(OVRInput.Button.PrimaryThumbstick, ControllerOf(hand));
            Heard(held, _heardStick, hand, "thumbstick click");
            return held;
        }

        /// <summary>
        /// The first time each control is heard, say so. Four lines a session at most, and
        /// they are what tells "the chord needs both" from "one of them never arrives".
        /// </summary>
        private void Heard(bool held, bool[] heard, GraspHand hand, string what)
        {
            if (!held || heard[(int)hand]) return;

            heard[(int)hand] = true;
            Debug.Log($"[GraspKit] Heard the {hand} controller's {what} for the first time " +
                      "this session.", this);
        }

        public string DescribeStatus()
        {
            return "controllers connected — " +
                   $"left {YesNo(OVRInput.IsControllerConnected(OVRInput.Controller.LTouch))}, " +
                   $"right {YesNo(OVRInput.IsControllerConnected(OVRInput.Controller.RTouch))} " +
                   $"(active: {OVRInput.GetActiveController()}, " +
                   $"connected: {OVRInput.GetConnectedControllers()}); hands drawn — " +
                   $"left {YesNo(MetaGraspHands.For(GraspHand.Left).Visual != null)}, " +
                   $"right {YesNo(MetaGraspHands.For(GraspHand.Right).Visual != null)}";
        }

        private static string YesNo(bool value) => value ? "yes" : "NO";

        public string RecordButtonName(GraspHand hand) => hand == GraspHand.Left ? "Y" : "B";

        public string ToggleChordName => "Click both thumbsticks";

        private static OVRInput.Controller ControllerOf(GraspHand hand)
            => hand == GraspHand.Left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;

        // ── Motors ──────────────────────────────────────────────────────────────

        public void Buzz(GraspHand hand, float strength, float seconds)
        {
            int i = (int)hand;
            _buzzing[i] = true;
            _buzzUntil[i] = Time.unscaledTime + Mathf.Max(0f, seconds);

            OVRInput.SetControllerVibration(_buzzFrequency, Mathf.Clamp01(strength),
                                            ControllerOf(hand));
        }

        private void Update()
        {
            // A motor told to run keeps running until it is told to stop.
            for (int i = 0; i < 2; i++)
            {
                if (!_buzzing[i] || Time.unscaledTime < _buzzUntil[i]) continue;

                _buzzing[i] = false;
                OVRInput.SetControllerVibration(0f, 0f, ControllerOf((GraspHand)i));
            }
        }

        // ── Grabbing ────────────────────────────────────────────────────────────

        public void SetGrabSuspended(GraspHand hand, bool suspended)
        {
            int i = (int)hand;

            if (!suspended)
            {
                if (_suspended[i]) Restore(i);
                return;
            }

            if (!_suspended[i])
            {
                // Collected BEFORE the flag is set: a collection that fails must be tried
                // again next frame, not remembered as done with half a list.
                Collect(hand, _switchedOff[i]);
                _suspended[i] = true;
            }

            // Said again on every call: a rig's own gates may switch an interactor back on.
            foreach (MonoBehaviour interactor in _switchedOff[i])
                if (interactor != null && interactor.enabled) interactor.enabled = false;
        }

        private void Restore(int i)
        {
            _suspended[i] = false;

            foreach (MonoBehaviour interactor in _switchedOff[i])
                if (interactor != null) interactor.enabled = true;

            _switchedOff[i].Clear();
        }

        /// <summary>
        /// Every grab interactor on one side that is switched ON right now. Found by what it
        /// is — an interactor whose type is a grab — and which side it hangs under, never by
        /// the name of an object in somebody's rig.
        /// </summary>
        private static void Collect(GraspHand hand, List<MonoBehaviour> into)
        {
            into.Clear();

            foreach (MonoBehaviour candidate in FindObjectsByType<MonoBehaviour>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!(candidate is IInteractor) || !candidate.enabled) continue;
                if (!candidate.GetType().Name.Contains("Grab")) continue;
                if (!MetaGraspTransformer.TryHandOf(candidate, out GraspHand side)) continue;
                if (side != hand) continue;

                into.Add(candidate);
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < 2; i++)
            {
                if (_suspended[i]) Restore(i);

                if (!_buzzing[i]) continue;
                _buzzing[i] = false;
                OVRInput.SetControllerVibration(0f, 0f, ControllerOf((GraspHand)i));
            }
        }
    }
}
