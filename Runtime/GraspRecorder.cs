using System;
using System.IO;
using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// Records grasps from inside the headset, with the controllers and nothing else.
    ///
    /// <b>THE WHOLE PROCEDURE</b> — <see cref="GraspRecorderSession"/> holds the rules:
    /// hold the toggle chord to switch recording on; hold the tool in one hand; put the other
    /// hand on it the way it should hold it, closing its fingers with its own trigger and grip;
    /// press the record button on the hand holding the tool. That goes into CHECK, where
    /// grasps are replayed: let go, pick the tool up, look. The record button goes back to
    /// RECORD, where tools are held loosely again.
    ///
    /// <b>HOLDING THE TOOL IS WHAT CHOOSES IT.</b> Nothing is inferred from where a hand is: the
    /// tool recorded is the one in the wearer's other hand, and its name is on the prompt before
    /// the button is pressed.
    ///
    /// <b>⚠ IT SAYS WHAT IT CAN SEE, ONCE, SHORTLY AFTER START-UP.</b> It used to say nothing
    /// until recording was switched on — so a recorder that was not running, one with no rig,
    /// and one whose buttons never arrived were the same silence. The start-up line names
    /// the rig and what it reports; the prompt shows the chord being held before it toggles.
    ///
    /// <b>RECORDING CAN BE SWITCHED ON WITHOUT A CONTROLLER</b>: tick <c>Recording On</c> on
    /// this component while playing. It is the same switch the chord throws.
    ///
    /// <b>Drop-on:</b> put it on an object in the first scene, beside a rig adapter (any
    /// component implementing <see cref="IGraspRig"/>). It survives scene loads, and it switches
    /// itself off in a release build unless told otherwise.
    ///
    /// ⚠ IN A BUILD THERE IS NO ASSET TO WRITE TO. Takes recorded on the headset go into the
    /// library in memory AND into a text file the editor can import — the path is logged when
    /// recording is switched on.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Grasp Kit / Grasp Recorder")]
    public class GraspRecorder : MonoBehaviour
    {
        [Header("Rig")]
        [Tooltip("The rig adapter: any component implementing IGraspRig. Left empty, one on " +
                 "this object is used, then any in the loaded scenes.")]
        [SerializeField] private MonoBehaviour _rig;

        [Header("Recording")]
        [Tooltip("Whether recording is switched on. The toggle chord throws this switch; " +
                 "ticking it here while playing does exactly the same, and needs no " +
                 "controller. Leave it OFF in the scene unless every session should start " +
                 "in recording.")]
        [SerializeField] private bool _recordingOn = false;

        [Header("Feel")]
        [Tooltip("Seconds the toggle chord is held to switch recording on or off.")]
        [SerializeField, Range(0.3f, 3f)] private float _toggleHoldSeconds = 1f;

        [Tooltip("Seconds the record button is held to CLEAR a grasp instead of recording one.")]
        [SerializeField, Range(0.8f, 4f)] private float _clearHoldSeconds = 1.5f;

        [Header("Where it runs")]
        [Tooltip("Recording works in the editor and in development builds. Tick to allow it in " +
                 "a release build as well.")]
        [SerializeField] private bool _allowInReleaseBuilds = false;

        [Tooltip("Show the floating prompt. The buzz and the console say the same things.")]
        [SerializeField] private bool _showPrompt = true;

        private static readonly Color Calm = Color.white;
        private static readonly Color Good = new Color(0.55f, 1f, 0.6f);
        private static readonly Color Bad = new Color(1f, 0.6f, 0.45f);

        private const float NoticeSeconds = 3.5f;

        /// <summary>Seconds after start-up before the rig is described. Long enough for a
        /// rig brought up by another scene to have arrived and found its controllers.</summary>
        private const float StatusDelaySeconds = 4f;

        private readonly GraspRecorderSession _session = new GraspRecorderSession();
        private readonly GraspHandShape _scratch = new GraspHandShape();

        private IGraspRig _resolvedRig;
        private GraspRecorderHud _hud;

        private bool _suspendedLeft;
        private bool _suspendedRight;

        private string _notice;
        private Color _noticeColour;
        private float _noticeUntil;

        private bool _warnedNoRig;
        private bool _saidStatus;
        private float _awakeTime;
        private bool _chordBuzzed;

        /// <summary>What the last take was, for the CHECK prompt. Null when CHECK was
        /// entered without one.</summary>
        private string _lastTake;

        /// <summary>What the last grab applied, in the adapter's words, for the CHECK prompt:
        /// the one line that tells a grasp that sat wrong from one that never ran.</summary>
        private string _lastApplied;

        public static GraspRecorder Instance { get; private set; }

        /// <summary>
        /// True while recording is switched on. A host that tidies dropped tools away can read
        /// this and leave them where they are put during a recording session.
        /// </summary>
        public static bool IsRecording => Instance != null && Instance._session.IsOn;

        /// <summary>Raised after a grasp has been written: the tool and the hand.</summary>
        public static event Action<GraspTool, GraspHand> Recorded;

        private bool IsAllowed =>
            _allowInReleaseBuilds || Application.isEditor || Debug.isDebugBuild;

        // ── Lifecycle ───────────────────────────────────────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            Recorded = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // Two recorders would both answer one button and record every take twice.
                Destroy(this);
                return;
            }

            Instance = this;

            if (!IsAllowed)
            {
                enabled = false;
                return;
            }

            // DontDestroyOnLoad on a child promotes nothing and warns.
            if (transform.parent == null) DontDestroyOnLoad(gameObject);

            _awakeTime = Time.unscaledTime;
        }

        /// <summary>Switch recording on or off, as the chord and the inspector tick do.</summary>
        public void SetRecording(bool on) => _recordingOn = on;

        private void OnEnable()
        {
            GraspTool.Applied -= HandleApplied;
            GraspTool.Applied += HandleApplied;
        }

        private void OnDisable()
        {
            GraspTool.Applied -= HandleApplied;
            if (Instance == this) GraspTool.ReplaySuspended = false;
            ApplySuspension(false, false);
            if (_hud != null) _hud.Hide();
        }

        /// <summary>
        /// Every grab during a recording session is said out loud: on the CHECK card and in
        /// the console. Outside a session nothing is said — the kit is then not scaffolding.
        /// </summary>
        private void HandleApplied(GraspTool tool, GraspHand hand, string what)
        {
            if (!_session.IsOn || tool == null) return;

            _lastApplied = $"{tool.Id} in {Name(hand)} hand: {what}";
            Debug.Log($"[GraspKit] {_lastApplied}.", tool);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ── The loop ────────────────────────────────────────────────────────────

        private void Update()
        {
            IGraspRig rig = ResolveRig();
            if (rig == null) return;

            SayStatusOnce(rig);

            _session.ToggleHoldSeconds = _toggleHoldSeconds;
            _session.ClearHoldSeconds = _clearHoldSeconds;

            // The inspector tick, or SetRecording: the same switch, thrown from outside.
            bool switchedByHand = _recordingOn != _session.IsOn;
            if (switchedByHand) _session.SetOn(_recordingOn);

            GraspTool tool = GraspTool.Held.Count == 1 ? GraspTool.Held[0] : null;

            var input = new GraspRecorderSession.Input(
                rig.IsToggleChordHeld,
                GraspTool.Held.Count,
                tool != null && tool.IsHeldBy(GraspHand.Left),
                tool != null && tool.IsHeldBy(GraspHand.Right),
                rig.IsRecordButtonHeld(GraspHand.Left),
                rig.IsRecordButtonHeld(GraspHand.Right),
                Time.unscaledDeltaTime);

            GraspRecorderSession.Output output = _session.Step(input);

            // ⚠ THE RECORDER'S OWN STATE IS SETTLED BEFORE THE RIG IS TOUCHED. A rig call
            // that throws ends this method, and anything still unwritten is then a frame
            // stale: this switch used to be written last, so one exception in the rig left
            // it disagreeing with the session and the next frame switched recording back
            // off by itself.
            _recordingOn = _session.IsOn;

            // In RECORD every tool is held loosely, so the hand holding it is not pulled
            // into its own recorded grasp — the very place the other hand has to reach.
            // In CHECK, and with recording off, grasps are replayed.
            GraspTool.ReplaySuspended = !output.ReplayGrasps;

            GraspRecorderSession.Signal heard = output.Signal;
            if (switchedByHand && heard == GraspRecorderSession.Signal.None)
                heard = _session.IsOn ? GraspRecorderSession.Signal.TurnedOn
                                      : GraspRecorderSession.Signal.TurnedOff;

            ApplySuspension(output.SuspendLeft, output.SuspendRight);
            AcknowledgeChord(rig, output);

            switch (heard)
            {
                case GraspRecorderSession.Signal.TurnedOn:
                    AnnounceOn(rig);
                    break;

                case GraspRecorderSession.Signal.TurnedOff:
                    Notice("Grasp recording OFF", Calm);
                    rig.Buzz(GraspHand.Left, 0.4f, 0.08f);
                    rig.Buzz(GraspHand.Right, 0.4f, 0.08f);
                    Debug.Log("[GraspKit] Recording switched OFF.", this);
                    break;

                case GraspRecorderSession.Signal.Record:
                    if (tool != null) Take(rig, tool, output);
                    break;

                case GraspRecorderSession.Signal.Clear:
                    if (tool != null) Clear(rig, tool, output);
                    break;

                case GraspRecorderSession.Signal.EnteredCheck:
                    _lastTake = null;
                    rig.Buzz(GraspHand.Left, 0.3f, 0.05f);
                    rig.Buzz(GraspHand.Right, 0.3f, 0.05f);
                    Debug.Log("[GraspKit] CHECK mode: recorded grasps are replayed.", this);
                    break;

                case GraspRecorderSession.Signal.Rearmed:
                    rig.Buzz(GraspHand.Left, 0.3f, 0.05f);
                    rig.Buzz(GraspHand.Right, 0.3f, 0.05f);
                    Debug.Log("[GraspKit] RECORD mode: tools are held loosely.", this);
                    break;
            }

            Prompt(rig, tool, output);
        }

        private void Take(IGraspRig rig, GraspTool tool, GraspRecorderSession.Output output)
        {
            GraspHand hand = output.RecordingHand;

            if (!rig.TryReadHand(hand, out Pose wrist, _scratch, out string whyNot))
            {
                Refuse(rig, output.HoldingHand,
                       $"Not recorded — your {Name(hand)} hand cannot be read.\n{whyNot}");
                return;
            }

            if (tool.Library == null)
            {
                Refuse(rig, output.HoldingHand,
                       $"Not recorded — '{tool.name}' has no Grasp Library assigned.");
                return;
            }

            if (rig.TryGetHandAxes(out GraspHandAxes left, out GraspHandAxes right))
                tool.Library.SetHandAxes(left, right);

            if (!tool.Record(wrist, hand, _scratch))
            {
                Refuse(rig, output.HoldingHand, "Not recorded — see the console.");
                return;
            }

            _session.ConfirmRecorded();
            _lastTake = $"{tool.Id} — {Name(hand)} hand";
            WriteSidecar(tool.Library);

            rig.Buzz(output.HoldingHand, 0.8f, 0.12f);
            rig.Buzz(hand, 0.8f, 0.12f);

            Debug.Log($"[GraspKit] Recorded '{tool.Id}' for the {Name(hand)} hand " +
                      $"({_scratch.Joints.Length} finger joints, skeleton '{_scratch.SkeletonId}') " +
                      $"into '{tool.Library.name}'. Now in CHECK mode: grasps are replayed.",
                      tool);

            Recorded?.Invoke(tool, hand);
        }

        private void Clear(IGraspRig rig, GraspTool tool, GraspRecorderSession.Output output)
        {
            GraspHand hand = output.RecordingHand;

            if (tool.Library == null || !tool.Library.Remove(tool.Id, hand))
            {
                Notice($"Nothing recorded for '{tool.Id}' ({Name(hand)}) to clear.", Calm);
                return;
            }

            WriteSidecar(tool.Library);
            rig.Buzz(output.HoldingHand, 0.5f, 0.3f);
            Notice($"Cleared '{tool.Id}' — {Name(hand)} hand.", Calm);

            Debug.Log($"[GraspKit] Cleared the {Name(hand)}-hand grasp for '{tool.Id}' from " +
                      $"'{tool.Library.name}'.", tool);
        }

        private void Refuse(IGraspRig rig, GraspHand buzz, string message)
        {
            rig.Buzz(buzz, 0.35f, 0.45f);
            Notice(message, Bad);
            Debug.LogWarning("[GraspKit] " + message.Replace("\n", " "), this);
        }

        // ── Words ───────────────────────────────────────────────────────────────

        private void AnnounceOn(IGraspRig rig)
        {
            rig.Buzz(GraspHand.Left, 0.6f, 0.1f);
            rig.Buzz(GraspHand.Right, 0.6f, 0.1f);

            string where = Application.isEditor
                ? "Takes are saved into the library asset."
                : $"Takes are also written to '{SidecarFolder()}' for the editor to import.";

            Debug.Log($"[GraspKit] Recording switched ON. {where} Hold a tool in one hand; the " +
                      "other hand is the one recorded.", this);
        }

        /// <summary>
        /// One line, once: the rig in use and what it reports. The answer to "is it even
        /// running", which nothing else could give before recording was switched on.
        /// </summary>
        private void SayStatusOnce(IGraspRig rig)
        {
            if (_saidStatus || Time.unscaledTime - _awakeTime < StatusDelaySeconds) return;
            _saidStatus = true;

            string rigName = rig is UnityEngine.Object o ? o.GetType().Name : rig.GetType().Name;

            Debug.Log($"[GraspKit] Recorder running on '{name}', rig {rigName}: " +
                      $"{rig.DescribeStatus()} | To record: {rig.ToggleChordName} and hold " +
                      $"{_toggleHoldSeconds:0.#} s, or tick Recording On on this component.",
                      this);
        }

        /// <summary>
        /// A light buzz the moment the chord is first heard. Without it a chord let go a
        /// little early is a press that did nothing, and the wearer cannot tell it was heard.
        /// </summary>
        private void AcknowledgeChord(IGraspRig rig, GraspRecorderSession.Output output)
        {
            if (output.ToggleProgress <= 0f)
            {
                _chordBuzzed = false;
                return;
            }

            if (_chordBuzzed) return;
            _chordBuzzed = true;

            rig.Buzz(GraspHand.Left, 0.25f, 0.05f);
            rig.Buzz(GraspHand.Right, 0.25f, 0.05f);
        }

        private void Prompt(IGraspRig rig, GraspTool tool, GraspRecorderSession.Output output)
        {
            if (!_showPrompt) return;

            if (_hud == null) _hud = GraspRecorderHud.Create(transform);

            if (output.ToggleProgress > 0f)
            {
                _hud.Show((_session.IsOn ? "Keep holding to FINISH recording\n"
                                         : "Keep holding to START recording\n") +
                          $"{Mathf.RoundToInt(output.ToggleProgress * 100f)} %", Calm);
                return;
            }

            if (_notice != null && Time.unscaledTime < _noticeUntil)
            {
                _hud.Show(_notice, _noticeColour);
                return;
            }

            _notice = null;

            switch (output.Phase)
            {
                case GraspRecorderSession.Phase.Off:
                    _hud.Hide();
                    break;

                case GraspRecorderSession.Phase.WaitingForTool:
                    _hud.Show("RECORD\n" +
                              "Hold a tool in one hand, anywhere on it.\n" +
                              $"{BothButtons(rig)} with empty hands: CHECK grasps\n" +
                              $"({rig.ToggleChordName} to finish)", Calm);
                    break;

                case GraspRecorderSession.Phase.TooManyTools:
                    _hud.Show("Hold only ONE tool.", Bad);
                    break;

                case GraspRecorderSession.Phase.TwoHands:
                    _hud.Show("Let go with one hand.\nThe free hand is the one recorded.", Bad);
                    break;

                case GraspRecorderSession.Phase.Ready:
                    _hud.Show(ReadyText(rig, tool, output), Calm);
                    break;

                case GraspRecorderSession.Phase.Check:
                    _hud.Show((_lastTake != null ? $"RECORDED  {_lastTake}\n" : "CHECK\n") +
                              (_lastApplied != null && tool != null
                                  ? $"{_lastApplied}\n"
                                  : "Pick a tool up with either hand to see its grasp.\n") +
                              $"Press {BothButtons(rig)} to RECORD again.", Good);
                    break;
            }
        }

        private static string ReadyText(IGraspRig rig, GraspTool tool,
                                        GraspRecorderSession.Output output)
        {
            string button = rig.RecordButtonName(output.HoldingHand);

            if (output.ClearProgress > 0.25f)
            {
                return $"{IdOf(tool)}\n" +
                       $"Keep holding {button} to CLEAR the {Name(output.RecordingHand)} hand\n" +
                       $"{Mathf.RoundToInt(output.ClearProgress * 100f)} %";
            }

            bool has = tool != null && tool.Library != null &&
                       tool.Library.Find(tool.Id, output.RecordingHand) != null;

            return $"{IdOf(tool)}   [{(has ? "recorded" : "not recorded")}]\n" +
                   $"Put your {Name(output.RecordingHand)} hand on it.\n" +
                   "Close its fingers with its trigger and grip.\n" +
                   $"Press {button} to record.";
        }

        private void Notice(string message, Color colour)
        {
            _notice = message;
            _noticeColour = colour;
            _noticeUntil = Time.unscaledTime + NoticeSeconds;
        }

        private static string IdOf(GraspTool tool) => tool != null ? tool.Id : "?";

        private static string BothButtons(IGraspRig rig)
            => $"{rig.RecordButtonName(GraspHand.Right)} or {rig.RecordButtonName(GraspHand.Left)}";

        private static string Name(GraspHand hand) => hand == GraspHand.Left ? "LEFT" : "RIGHT";

        // ── Rig ─────────────────────────────────────────────────────────────────

        private void ApplySuspension(bool left, bool right)
        {
            if (_resolvedRig == null || IsDead(_resolvedRig))
            {
                _suspendedLeft = _suspendedRight = false;
                return;
            }

            // Re-said every frame while it holds, not only on the change: a rig is free to
            // switch its own interactors back on underneath, and a hand that can grab in the
            // middle of a take pulls the tool out of the other one.
            if (left || _suspendedLeft) _resolvedRig.SetGrabSuspended(GraspHand.Left, left);
            if (right || _suspendedRight) _resolvedRig.SetGrabSuspended(GraspHand.Right, right);

            _suspendedLeft = left;
            _suspendedRight = right;
        }

        private IGraspRig ResolveRig()
        {
            if (_resolvedRig != null && !IsDead(_resolvedRig)) return _resolvedRig;

            _resolvedRig = _rig as IGraspRig;

            if (_resolvedRig == null)
            {
                foreach (MonoBehaviour candidate in GetComponents<MonoBehaviour>())
                {
                    if (candidate is IGraspRig own) { _resolvedRig = own; break; }
                }
            }

            if (_resolvedRig == null)
            {
                foreach (MonoBehaviour candidate in FindObjectsByType<MonoBehaviour>(
                             FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (candidate is IGraspRig found) { _resolvedRig = found; break; }
                }
            }

            if (_resolvedRig == null && !_warnedNoRig)
            {
                _warnedNoRig = true;
                Debug.LogWarning("[GraspKit] The Grasp Recorder found no rig adapter — no " +
                                 "component implementing IGraspRig — so it cannot read a hand " +
                                 "or a button and will record nothing. Add the adapter for " +
                                 "your rig beside it. Reported once.", this);
            }

            return _resolvedRig;
        }

        // An interface reference to a destroyed component is a live reference to a dead
        // object: the null check passes and the call throws.
        private static bool IsDead(IGraspRig rig) => rig is UnityEngine.Object o && o == null;

        // ── Builds ──────────────────────────────────────────────────────────────

        private static string SidecarFolder() => Application.persistentDataPath;

        /// <summary>The file a build writes a library's takes to.</summary>
        public static string SidecarPath(GraspLibrary library)
            => Path.Combine(SidecarFolder(), $"{library.name}.grasps.json");

        private void WriteSidecar(GraspLibrary library)
        {
            // In the editor the asset itself is saved; a second copy would only go stale.
            if (Application.isEditor || library == null) return;

            try
            {
                File.WriteAllText(SidecarPath(library), library.ToJson());
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[GraspKit] Could not write '{SidecarPath(library)}': " +
                               $"{e.Message}. The take is in memory only and will be lost when " +
                               "the application closes.", this);
            }
        }
    }
}
