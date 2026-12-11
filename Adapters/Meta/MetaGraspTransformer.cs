using System.Collections.Generic;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using UnityEngine;
using IMetaController = Oculus.Interaction.Input.IController;
using IMetaHand = Oculus.Interaction.Input.IHand;
using MetaHandedness = Oculus.Interaction.Input.Handedness;

namespace GraspKit.Adapters.Meta
{
    /// <summary>
    /// Holds an instrument in its recorded grasp on Meta's Interaction SDK: the tool placed
    /// against the wrist where it was recorded, the fingers closed on it as they were.
    ///
    /// <b>⚠ THE TOOL IS PLACED FROM THE WRIST, NOT FROM THE GRAB POINT.</b> A rig has several
    /// interactors per hand — a controller grab, a hand grab, a distance grab — and each anchors
    /// a grab on a point of its own. A grasp measured from one of those replays wrong under
    /// every other, by the distance between them, with nothing logged. The wrist is the one
    /// frame they all share, and it is the frame the fingers are posed from, so tool and
    /// fingers keep the relationship they were recorded in whichever interactor made the grab.
    ///
    /// <b>NO RECORDED GRASP MEANS NO CHANGE AT ALL.</b> The grab is handed, untouched, to the
    /// SDK's own free transformer — not an imitation of it, the class itself — so this can be
    /// put on every instrument in a project at once and alter nothing until a grasp exists.
    ///
    /// <b>⚠ BOTH TRANSFORMER SLOTS OF THE GRABBABLE MUST BE FILLED.</b> <c>Grabbable.Start</c>
    /// creates its defaults only while BOTH are empty, so filling the one-grab slot alone leaves
    /// a two-handed grab with no transformer: the tool freezes in mid-air, still held. The
    /// wiring builder fills both; do the same by hand.
    ///
    /// ⚠ <b>A HAND IS NEVER GUESSED.</b> If the interactor behind a grab cannot say which hand
    /// it is, the tool keeps its free grab. A right-hand grasp replayed on the left hand drives
    /// the tool through the palm, and nothing would log, because the grab itself succeeded.
    ///
    /// <b>Drop-on:</b> add it beside the instrument's <c>Grabbable</c> and assign it to One
    /// Grab Transformer. It brings a <see cref="GraspTool"/> with it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GraspTool))]
    [AddComponentMenu("Grasp Kit / Meta Grasp Transformer")]
    public class MetaGraspTransformer : MonoBehaviour, ITransformer
    {
        [Header("Feel")]
        [Tooltip("Seconds for the tool to settle from where the hand caught it into its " +
                 "recorded place. 0 snaps it in one frame.")]
        [SerializeField, Min(0f)] private float _settleSeconds = 0.1f;

        [Tooltip("Seconds for the fingers to close onto the recorded shape, and to open again " +
                 "when the tool is let go.")]
        [SerializeField, Min(0f)] private float _fingerSeconds = 0.12f;

        [Header("Diagnostics")]
        [Tooltip("Log which hand took the tool and what was applied, once per grab.")]
        [SerializeField] private bool _log = false;

        private enum Mode { Idle, Free, Wrist, GrabPoint }

        private struct Hold
        {
            public int Identifier;
            public GraspHand Hand;
            public bool HandKnown;
        }

        private readonly GraspSolver _solver = new GraspSolver();
        private readonly List<Hold> _holds = new List<Hold>();

        private GraspTool _tool;
        private IGrabbable _grabbable;
        private PointableElement _events;
        private GrabFreeTransformer _free;

        private Mode _mode = Mode.Idle;
        private MetaGraspHand _hand;
        private bool _subscribedToHand;
        private int _lastStepFrame = -1;

        private bool _warnedUnknownHand;
        private bool _warnedNoWrist;
        private bool _warnedTarget;

        // ── ITransformer ────────────────────────────────────────────────────────

        /// <inheritdoc />
        public void Initialize(IGrabbable grabbable)
        {
            _grabbable = grabbable;
            _tool = GetComponent<GraspTool>();

            _free = GetComponent<GrabFreeTransformer>();
            if (_free == null) _free = gameObject.AddComponent<GrabFreeTransformer>();
            _free.Initialize(grabbable);

            Listen(grabbable as PointableElement);
            WarnOnTargetMismatch();
        }

        /// <inheritdoc />
        public void BeginTransform()
        {
            Stop();

            if (_grabbable == null || _tool == null) return;

            bool haveHand = TryPrimaryHand(out GraspHand side);
            string what;

            if (!haveHand)
                what = "free grab — the hand could not be told";
            else if (!enabled)
                what = "free grab — the transformer is disabled";
            else if (GraspTool.ReplaySuspended)
                what = "free grab — replay is suspended (RECORD mode)";
            else if (!_tool.TryResolve(side, out GraspResolved grasp))
                what = _tool.Library == null
                    ? "free grab — no library"
                    : "free grab — nothing recorded for either hand" +
                      (_tool.MirrorFromOtherHand ? string.Empty : " (mirroring is off)");
            else if (!TryBeginGrasp(side, grasp))
                what = grasp.Frame == GraspFrame.GrabPoint
                    ? "free grab — the grab has no grab point to place from"
                    : "free grab — no drawn wrist to place from";
            else
                what = (grasp.Mirrored
                           ? $"MIRRORED from the {GraspMath.Opposite(side)} hand's recording"
                           : "recorded grasp") +
                       (grasp.HasShape ? ", with fingers" : ", placement only");

            if (_mode == Mode.Idle)
            {
                _free.BeginTransform();
                _mode = Mode.Free;
            }

            if (_log) Debug.Log($"[GraspKit:{_tool.Id}] {Name(side, haveHand)} hand — {what}.", this);
            if (haveHand) GraspTool.ReportApplied(_tool, side, what);
        }

        private static string Name(GraspHand side, bool known)
            => known ? side.ToString().ToUpperInvariant() : "unknown";

        /// <inheritdoc />
        public void UpdateTransform()
        {
            // Recording began, or a review ended, with the tool already in this hand: let go
            // of the recorded grasp and hold it freely from exactly where it is now. Never the
            // other way round — a tool held freely is not snapped into a grasp mid-grab.
            if (GraspTool.ReplaySuspended && (_mode == Mode.Wrist || _mode == Mode.GrabPoint))
            {
                Stop();

                if (TryGrabPoint(out _))
                {
                    _free.BeginTransform();
                    _mode = Mode.Free;
                }
            }

            switch (_mode)
            {
                case Mode.Free:
                    _free.UpdateTransform();
                    break;

                case Mode.Wrist:
                    if (_hand.TryGetWrist(out Pose wrist)) Place(Advance(wrist));
                    break;

                case Mode.GrabPoint:
                    if (TryGrabPoint(out Pose point)) Place(Advance(point));
                    break;
            }
        }

        /// <summary>
        /// One frame of settling, however many times the grab asks in that frame. The SDK
        /// raises a move per interactor pass, and an ease stepped on every one of them would
        /// finish early by exactly the number of passes.
        /// </summary>
        private Pose Advance(Pose frame)
        {
            if (Time.frameCount == _lastStepFrame) return _solver.Evaluate(frame);

            _lastStepFrame = Time.frameCount;
            return _solver.Step(frame, Time.deltaTime);
        }

        /// <inheritdoc />
        public void EndTransform() => Stop();

        // ── Holding ─────────────────────────────────────────────────────────────

        private bool TryBeginGrasp(GraspHand side, GraspResolved grasp)
        {
            Transform target = _tool.Target;
            var toolPose = new Pose(target.position, target.rotation);

            if (grasp.Frame == GraspFrame.GrabPoint)
            {
                if (!TryGrabPoint(out Pose point)) return false;

                _solver.Begin(point, toolPose, grasp.Local, _settleSeconds);
                _mode = Mode.GrabPoint;
                return true;
            }

            MetaGraspHand hand = MetaGraspHands.For(side);
            if (!hand.TryGetWrist(out Pose wrist))
            {
                if (!_warnedNoWrist)
                {
                    _warnedNoWrist = true;
                    Debug.LogWarning(
                        $"[GraspKit:{_tool.Id}] A grasp is recorded for the {side} hand, but " +
                        "no live hand visual answered for that side, so there is no wrist to " +
                        "place the tool from. It keeps its free grab. The kit needs the rig to " +
                        "DRAW hands — a rig that shows controllers has no wrist. Reported once.",
                        this);
                }

                return false;
            }

            _hand = hand;
            _solver.Begin(wrist, toolPose, grasp.Local, _settleSeconds);
            _mode = Mode.Wrist;

            if (grasp.HasShape)
                _hand.Hold(this, grasp.Shape, grasp.FreeFingers, _fingerSeconds);

            _hand.Updated += HandleHandUpdated;
            _subscribedToHand = true;
            return true;
        }

        /// <summary>
        /// Place the tool again once the hand has its newest pose. The grab's own update can run
        /// before the hand's in a frame, and a tool placed from the older wrist would trail the
        /// fingers holding it by that frame.
        /// </summary>
        private void HandleHandUpdated()
        {
            if (_mode != Mode.Wrist || _hand == null) return;
            if (_hand.TryGetWrist(out Pose wrist)) Place(_solver.Evaluate(wrist));
        }

        private void Place(Pose world)
        {
            // Position and rotation only. An instrument has one true size.
            _tool.Target.SetPositionAndRotation(world.position, world.rotation);
        }

        private void Stop()
        {
            if (_mode == Mode.Free && _free != null) _free.EndTransform();

            if (_subscribedToHand && _hand != null) _hand.Updated -= HandleHandUpdated;
            _subscribedToHand = false;

            if (_hand != null) _hand.Release(this);
            _hand = null;

            _solver.End();
            _mode = Mode.Idle;
        }

        private bool TryGrabPoint(out Pose point)
        {
            point = default;
            if (_grabbable == null || _grabbable.GrabPoints == null ||
                _grabbable.GrabPoints.Count == 0) return false;

            point = _grabbable.GrabPoints[0];
            return true;
        }

        // ── Who is holding it ───────────────────────────────────────────────────

        private void Listen(PointableElement element)
        {
            if (_events == element) return;

            if (_events != null) _events.WhenPointerEventRaised -= HandlePointerEvent;
            _events = element;
            if (_events != null && isActiveAndEnabled)
                _events.WhenPointerEventRaised += HandlePointerEvent;
        }

        private void OnEnable()
        {
            if (_events != null)
            {
                _events.WhenPointerEventRaised -= HandlePointerEvent;
                _events.WhenPointerEventRaised += HandlePointerEvent;
            }
        }

        private void OnDisable()
        {
            if (_events != null) _events.WhenPointerEventRaised -= HandlePointerEvent;

            // What was known about the hands on this tool is only true while listening.
            _holds.Clear();
            PublishHolders();

            if (_mode != Mode.Wrist && _mode != Mode.GrabPoint) return;

            // Switched off in the middle of a grab: hand the tool straight to the free grab,
            // from where it is, rather than leave it frozen in a hand that still holds it.
            Stop();

            if (_free != null && TryGrabPoint(out _))
            {
                _free.BeginTransform();
                _mode = Mode.Free;
            }
        }

        private void LateUpdate()
        {
            // A cancelled grab can drop its selecting point without raising an event, so the
            // Grabbable's own count is the one signal that cannot be missed.
            if (_holds.Count == 0 || _events == null) return;
            if (_events.SelectingPointsCount > 0) return;

            _holds.Clear();
            PublishHolders();
        }

        private void HandlePointerEvent(PointerEvent evt)
        {
            switch (evt.Type)
            {
                case PointerEventType.Select:
                    Remove(evt.Identifier);
                    Add(evt);
                    PublishHolders();
                    break;

                case PointerEventType.Unselect:
                case PointerEventType.Cancel:
                    if (Remove(evt.Identifier)) PublishHolders();
                    break;
            }
        }

        private void Add(PointerEvent evt)
        {
            bool known = TryHandOf(ResolveInteractor(evt), out GraspHand side);
            var hold = new Hold { Identifier = evt.Identifier, Hand = side, HandKnown = known };

            // Mirrors the Grabbable's own insertion rule, so hold 0 is grab point 0.
            if (_events != null && _events.AddNewPointsToFront) _holds.Insert(0, hold);
            else _holds.Add(hold);

            if (known || _warnedUnknownHand) return;

            _warnedUnknownHand = true;
            Debug.LogError($"[GraspKit:{name}] Could not tell WHICH HAND grabbed this: the " +
                           "interactor behind the grab exposes no hand and no controller on " +
                           "itself or its parents. The tool keeps its free grab, and the " +
                           "recorder cannot see it being held. Reported once.", this);
        }

        private bool Remove(int identifier)
        {
            for (int i = 0; i < _holds.Count; i++)
            {
                if (_holds[i].Identifier != identifier) continue;

                _holds.RemoveAt(i);
                return true;
            }

            return false;
        }

        private void PublishHolders()
        {
            if (_tool == null) _tool = GetComponent<GraspTool>();
            if (_tool == null) return;

            bool left = false, right = false;
            foreach (Hold hold in _holds)
            {
                if (!hold.HandKnown) continue;
                if (hold.Hand == GraspHand.Left) left = true; else right = true;
            }

            _tool.SetHolders(left, right);
        }

        private bool TryPrimaryHand(out GraspHand side)
        {
            side = default;
            if (_holds.Count == 0 || !_holds[0].HandKnown) return false;

            side = _holds[0].Hand;
            return true;
        }

        /// <summary>
        /// The interactor that raised an event. The IDENTIFIER is asked first: an interactor
        /// registers itself against it, so the answer is the true originator even in a project
        /// that has authored the event's data to be something else.
        /// </summary>
        private static Component ResolveInteractor(PointerEvent evt)
        {
            if (Application.isPlaying &&
                UniqueIdentifier.TryGetInstanceFromIdentifier(
                    Context.Global.GetInstance(), evt.Identifier, out Component byIdentifier) &&
                byIdentifier != null)
            {
                return byIdentifier;
            }

            return evt.Data as Component;
        }

        /// <summary>
        /// Which side an interactor is on, from the hands and controllers on it and above it,
        /// nearest first.
        ///
        /// <b>⚠ A REFERENCE THAT NEVER WOKE CANNOT BE ASKED, AND THROWS IF IT IS.</b> The SDK's
        /// <c>HandRef</c> and <c>ControllerRef</c> resolve what they point at in <c>Awake</c>,
        /// and one on a branch that has been inactive since the scene loaded has never run
        /// it: its <c>Handedness</c> dereferences null. This rig keeps whole branches of
        /// interactors inactive on purpose, so that is the ordinary case, not a broken rig —
        /// and the first version of this asked the nearest one and threw out of the
        /// recorder's update. An unwoken reference is passed over for the next one up, which
        /// is on the same side: the side is a property of the branch, not of the reference.
        /// </summary>
        internal static bool TryHandOf(Component interactor, out GraspHand side)
        {
            side = default;
            if (interactor == null) return false;

            if (interactor is IHandGrabInteractor handGrab && TrySide(handGrab.Hand, out side))
                return true;

            foreach (IMetaHand hand in interactor.GetComponentsInParent<IMetaHand>(true))
                if (TrySide(hand, out side)) return true;

            foreach (IMetaController controller in
                     interactor.GetComponentsInParent<IMetaController>(true))
                if (TrySide(controller, out side)) return true;

            return false;
        }

        private static bool TrySide(IMetaHand hand, out GraspHand side)
        {
            side = default;

            if (hand == null || (hand is Object dead && dead == null)) return false;
            if (hand is Oculus.Interaction.Input.HandRef reference && reference.Hand == null)
                return false;

            try
            {
                return TryMap(hand.Handedness, out side);
            }
            catch (System.NullReferenceException)
            {
                // Any other shim that has not woken. Same answer: ask the next one up.
                return false;
            }
        }

        private static bool TrySide(IMetaController controller, out GraspHand side)
        {
            side = default;

            if (controller == null || (controller is Object dead && dead == null)) return false;

            // The SDK keeps what a controller reference points at private, so an unwoken one
            // cannot be told from a woken one by looking. It can only be asked.
            try
            {
                return TryMap(controller.Handedness, out side);
            }
            catch (System.NullReferenceException)
            {
                return false;
            }
        }

        // Written out, never cast: both enums are Left = 0, Right = 1 today, and a cast would
        // keep compiling the day one of them is reordered.
        private static bool TryMap(MetaHandedness handedness, out GraspHand side)
        {
            switch (handedness)
            {
                case MetaHandedness.Left:
                    side = GraspHand.Left;
                    return true;

                case MetaHandedness.Right:
                    side = GraspHand.Right;
                    return true;

                default:
                    side = default;
                    return false;
            }
        }

        private void WarnOnTargetMismatch()
        {
            if (_warnedTarget || _grabbable == null || _tool == null) return;
            if (_grabbable.Transform == null || _grabbable.Transform == _tool.Target) return;

            _warnedTarget = true;
            Debug.LogError($"[GraspKit:{name}] The Grabbable moves '{_grabbable.Transform.name}' " +
                           $"but the Grasp Tool places '{_tool.Target.name}'. A grasp is the " +
                           "offset between the hand and ONE transform; with two, every grasp " +
                           "lands wrong by the difference. Point the Grasp Tool's Target at the " +
                           "transform the Grabbable moves.", this);
        }
    }
}
