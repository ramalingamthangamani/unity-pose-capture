using System;
using System.Collections.Generic;
using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// One recorded grasp: where a tool sits in a hand, and how that hand's fingers close on it.
    ///
    /// <b>The key is (<see cref="Id"/>, <see cref="Hand"/>), never a GameObject.</b> Twenty-two
    /// cloned pins are one instrument; keyed by object they would be twenty-two recordings and
    /// twenty-two chances to drift apart.
    ///
    /// The placement is RELATIVE — the tool's pose in the frame's own space — because a world
    /// pose is a snapshot of one moment and worthless the next frame. It also sidesteps a tool
    /// whose pivot is nowhere near its mesh: both sides of the measurement use the same
    /// transform, so the offset is baked into the recording.
    /// </summary>
    [Serializable]
    public class GraspEntry
    {
        [Tooltip("The tool this grasp belongs to — shared by every copy of the instrument.")]
        public string Id;

        [Tooltip("The hand it was recorded for.")]
        public GraspHand Hand;

        [Tooltip("What the placement is measured from. Wrist for everything recorded here.")]
        public GraspFrame Frame;

        [Tooltip("The tool's position in the frame's space, in metres.")]
        public Vector3 Position;

        [Tooltip("The tool's rotation in the frame's space.")]
        public Quaternion Rotation = Quaternion.identity;

        [Tooltip("How the fingers close on the tool. Empty means placement only.")]
        public GraspHandShape Shape = new GraspHandShape();

        [Tooltip("Fingers that keep following the wearer's own input while the tool is held — " +
                 "tick Index on a tool with a trigger and the finger still pulls it.")]
        public GraspFingers FreeFingers = GraspFingers.None;

        [Tooltip("The tool's plane of symmetry, used to mirror this grasp onto the other " +
                 "hand: the plane's NORMAL in the tool's space. Measured from the tool's mesh " +
                 "when the grasp is recorded. Zero means it was never measured, and the " +
                 "library's Tool Mirror Axis through the PIVOT is used instead.")]
        public Vector3 MirrorNormal;

        [Tooltip("A point on that plane, in the tool's space: the centre of the tool's mesh.")]
        public Vector3 MirrorCentre;

        [Tooltip("When it was recorded (UTC). Display only.")]
        public string RecordedUtc;

        /// <summary>Whether the tool's plane of symmetry has been measured.</summary>
        public bool HasMirrorPlane => MirrorNormal.sqrMagnitude > 1e-6f;

        public Pose Local
        {
            get => new Pose(Position, Rotation);
            set
            {
                Position = value.position;
                Rotation = value.rotation;
            }
        }
    }

    /// <summary>
    /// Every recorded grasp in a project, in one asset.
    ///
    /// <b>AN ASSET, NOT SCENE DATA — and that is load-bearing.</b> Grasps are recorded in Play
    /// mode, and Unity discards every scene edit made in Play mode the moment it stops. An asset
    /// edit survives.
    ///
    /// <b>ONE RECORDING SERVES BOTH HANDS.</b> Asked for a hand with nothing recorded, the
    /// library answers with the other hand's grasp mirrored — placement and fingers both — and
    /// says that it did. A real recording always wins over a mirrored one.
    /// </summary>
    [CreateAssetMenu(fileName = "GraspLibrary", menuName = "Grasp Kit/Grasp Library", order = 0)]
    public class GraspLibrary : ScriptableObject
    {
        [SerializeField] private List<GraspEntry> _entries = new List<GraspEntry>();

        [Header("Mirroring")]
        [Tooltip("The axis of a TOOL that runs through its own plane of symmetry. X suits an " +
                 "instrument modelled with its left and right halves either side of local X.")]
        [SerializeField] private GraspMirrorAxis _toolMirrorAxis = GraspMirrorAxis.X;

        [Tooltip("The mirror for placements measured from a grab point rather than the wrist " +
                 "(imported grasps). Left alone unless a library was imported.")]
        [SerializeField] private GraspMirrorAxis _grabPointMirrorAxis = GraspMirrorAxis.X;

        [Header("Hand convention (written by the recorder)")]
        [Tooltip("The left hand's axes on the rig these grasps were recorded with. Filled in by " +
                 "the first recording; mirroring needs both hands' axes.")]
        [SerializeField] private GraspHandAxes _leftAxes;

        [SerializeField] private GraspHandAxes _rightAxes;

        /// <summary>
        /// Raised after any change to any library. Static, so an editor-side saver can listen
        /// for every library without holding a reference to one — the runtime must not name the
        /// editor, and this is the seam that lets it not.
        /// </summary>
        public static event Action<GraspLibrary> Changed;

        public IReadOnlyList<GraspEntry> Entries => _entries;
        public GraspMirrorAxis ToolMirrorAxis => _toolMirrorAxis;
        public GraspMirrorAxis GrabPointMirrorAxis
        {
            get => _grabPointMirrorAxis;
            set => _grabPointMirrorAxis = value;
        }

        public GraspHandAxes LeftAxes => _leftAxes;
        public GraspHandAxes RightAxes => _rightAxes;

        /// <summary>True once both hands' axes are known and are mirror images.</summary>
        public bool CanMirrorWristGrasps => GraspMath.IsMirrorPair(_leftAxes, _rightAxes);

        // ── Lookup ──────────────────────────────────────────────────────────────

        /// <summary>The entry recorded for exactly this tool and hand, or null.</summary>
        public GraspEntry Find(string id, GraspHand hand)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;

            foreach (GraspEntry entry in _entries)
            {
                if (entry != null && entry.Hand == hand &&
                    string.Equals(entry.Id, id, StringComparison.Ordinal))
                    return entry;
            }

            return null;
        }

        /// <summary>
        /// How a tool sits in a hand. False means nothing is recorded for the tool that this
        /// hand can use, and the caller holds it exactly as it would have with no library.
        /// </summary>
        public bool TryResolve(string id, GraspHand hand, bool allowMirror, out GraspResolved resolved)
        {
            GraspEntry own = Find(id, hand);
            if (own != null)
            {
                resolved = new GraspResolved(own.Local, own.Frame, own.Shape, own.FreeFingers, false);
                return true;
            }

            resolved = default;
            if (!allowMirror) return false;

            GraspEntry other = Find(id, GraspMath.Opposite(hand));
            if (other == null) return false;

            if (other.Frame == GraspFrame.GrabPoint)
            {
                resolved = new GraspResolved(
                    GraspMath.MirrorAcrossAxis(other.Local, _grabPointMirrorAxis),
                    other.Frame, null, other.FreeFingers, true);
                return true;
            }

            // Without both hands' axes there is no honest mirror, and a guessed one puts the
            // tool through the palm. The tool keeps its free grab on this hand instead.
            if (!CanMirrorWristGrasps) return false;

            GraspHandAxes from = AxesOf(other.Hand);
            GraspHandAxes to = AxesOf(hand);

            GraspHandShape shape = other.Shape != null && !other.Shape.IsEmpty &&
                                   other.Shape.IsConsistent
                ? GraspMath.MirrorShape(other.Shape, from, to)
                : null;

            Pose mirrored = other.HasMirrorPlane
                ? GraspMath.MirrorPlacement(other.Local, from, to,
                                            other.MirrorNormal, other.MirrorCentre)
                : GraspMath.MirrorPlacement(other.Local, from, to, _toolMirrorAxis);

            resolved = new GraspResolved(mirrored, other.Frame, shape, other.FreeFingers, true);
            return true;
        }

        public GraspHandAxes AxesOf(GraspHand hand)
            => hand == GraspHand.Left ? _leftAxes : _rightAxes;

        // ── Writing ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Store a grasp, replacing whatever was recorded for that tool and hand. The fingers a
        /// previous recording left free are kept: that is a decision about the tool, not about
        /// one take of it.
        /// </summary>
        public bool Record(string id, GraspHand hand, GraspFrame frame, Pose local,
                           GraspHandShape shape)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                Debug.LogError("[GraspKit] A grasp with no tool id cannot be recorded — every " +
                               "tool would share it. Name the object, or set an id on its " +
                               "Grasp Tool.", this);
                return false;
            }

            if (local.rotation.x == 0f && local.rotation.y == 0f &&
                local.rotation.z == 0f && local.rotation.w == 0f)
            {
                Debug.LogError($"[GraspKit] The grasp for '{id}' carries an all-zero rotation, " +
                               "which is not a rotation. Nothing recorded.", this);
                return false;
            }

            GraspEntry entry = Find(id, hand);
            if (entry == null)
            {
                entry = new GraspEntry { Id = id.Trim(), Hand = hand };
                _entries.Add(entry);
            }

            entry.Frame = frame;
            entry.Local = new Pose(local.position, Quaternion.Normalize(local.rotation));
            entry.Shape = shape != null && shape.IsConsistent ? shape.Clone() : new GraspHandShape();
            entry.RecordedUtc = DateTime.UtcNow.ToString("u");

            Changed?.Invoke(this);
            return true;
        }

        /// <summary>
        /// Note the rig's hand axes. Called by the recorder with every take; a change of
        /// convention under an existing library is reported, because every mirrored grasp in it
        /// has just changed meaning.
        /// </summary>
        public void SetHandAxes(GraspHandAxes left, GraspHandAxes right)
        {
            if (!GraspMath.IsMirrorPair(left, right))
            {
                Debug.LogWarning("[GraspKit] The rig's two hands do not report mirror-image " +
                                 "axes, so grasps in this library cannot be mirrored to the " +
                                 "other hand. Record each hand.", this);
                return;
            }

            bool had = CanMirrorWristGrasps;
            bool same = had && Approximately(_leftAxes, left) && Approximately(_rightAxes, right);
            if (same) return;

            if (had)
                Debug.LogWarning("[GraspKit] This rig's hand axes differ from the ones this " +
                                 "library was recorded with. Mirrored grasps now follow the " +
                                 "new rig; grasps recorded on the old one may sit wrong.", this);

            _leftAxes = left;
            _rightAxes = right;
            Changed?.Invoke(this);
        }

        /// <summary>
        /// Say where a tool's plane of symmetry is, for every wrist grasp recorded for it.
        /// It is a fact about the TOOL, so both hands' entries get the same one.
        /// </summary>
        public bool SetMirrorPlane(string id, Vector3 normal, Vector3 centre)
        {
            if (normal.sqrMagnitude < 1e-6f) return false;

            bool any = false;
            foreach (GraspEntry entry in _entries)
            {
                if (entry == null || entry.Frame != GraspFrame.Wrist) continue;
                if (!string.Equals(entry.Id, id, StringComparison.Ordinal)) continue;

                entry.MirrorNormal = normal.normalized;
                entry.MirrorCentre = centre;
                any = true;
            }

            if (any) Changed?.Invoke(this);
            return any;
        }

        /// <summary>Forget the grasp for one tool and hand. True if there was one.</summary>
        public bool Remove(string id, GraspHand hand)
        {
            GraspEntry entry = Find(id, hand);
            if (entry == null) return false;

            _entries.Remove(entry);
            Changed?.Invoke(this);
            return true;
        }

        /// <summary>Set which fingers stay free for a recorded grasp.</summary>
        public bool SetFreeFingers(string id, GraspHand hand, GraspFingers free)
        {
            GraspEntry entry = Find(id, hand);
            if (entry == null) return false;

            entry.FreeFingers = free;
            Changed?.Invoke(this);
            return true;
        }

        // ── Moving a library between a headset and the editor ───────────────────

        [Serializable]
        private class Snapshot
        {
            public List<GraspEntry> Entries = new List<GraspEntry>();
            public GraspHandAxes LeftAxes;
            public GraspHandAxes RightAxes;
        }

        /// <summary>
        /// Everything in the library as text. A BUILD cannot write to an asset — there is no
        /// asset database on the headset — so grasps recorded there are written out like this
        /// and brought home with <see cref="MergeJson"/>.
        /// </summary>
        public string ToJson()
        {
            return JsonUtility.ToJson(new Snapshot
            {
                Entries = _entries,
                LeftAxes = _leftAxes,
                RightAxes = _rightAxes,
            }, true);
        }

        /// <summary>
        /// Take in grasps written by <see cref="ToJson"/>. Each one replaces the entry for its
        /// own tool and hand and touches nothing else. Returns how many were taken in, or -1 if
        /// the text could not be read.
        /// </summary>
        public int MergeJson(string json)
        {
            Snapshot snapshot;
            try
            {
                snapshot = JsonUtility.FromJson<Snapshot>(json);
            }
            catch (ArgumentException)
            {
                return -1;
            }

            if (snapshot == null || snapshot.Entries == null) return -1;

            int merged = 0;
            foreach (GraspEntry incoming in snapshot.Entries)
            {
                if (incoming == null || string.IsNullOrWhiteSpace(incoming.Id)) continue;

                GraspEntry existing = Find(incoming.Id, incoming.Hand);
                if (existing != null) _entries.Remove(existing);

                _entries.Add(incoming);
                merged++;
            }

            if (GraspMath.IsMirrorPair(snapshot.LeftAxes, snapshot.RightAxes))
            {
                _leftAxes = snapshot.LeftAxes;
                _rightAxes = snapshot.RightAxes;
            }

            if (merged > 0) Changed?.Invoke(this);
            return merged;
        }

        private static bool Approximately(GraspHandAxes a, GraspHandAxes b)
        {
            const float tolerance = 1e-3f;
            return (a.Distal - b.Distal).sqrMagnitude < tolerance &&
                   (a.Dorsal - b.Dorsal).sqrMagnitude < tolerance &&
                   (a.ThumbSide - b.ThumbSide).sqrMagnitude < tolerance;
        }
    }
}
