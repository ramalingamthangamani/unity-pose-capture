using System;
using System.Collections.Generic;
using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// Marks an object as a tool with a grasp: which library holds it, and under what id.
    ///
    /// <b>This is the whole of what an instrument carries that is not framework-specific.</b> A
    /// framework adapter beside it does the holding; this says what is being held, and keeps the
    /// one fact the recorder needs — which hands have hold of it right now.
    ///
    /// <b>Drop-on:</b> add it (or add the adapter, which brings it along). With the id left
    /// blank the object's name is used, clone suffix removed, so copies of an instrument share a
    /// grasp without anyone typing anything.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Grasp Kit / Grasp Tool")]
    public class GraspTool : MonoBehaviour
    {
        [Tooltip("The library this tool's grasp is stored in.")]
        [SerializeField] private GraspLibrary _library;

        [Tooltip("Tool id. Leave blank to use this object's name with any ' (12)' clone suffix " +
                 "removed, so every copy of an instrument shares one grasp.")]
        [SerializeField] private string _id;

        [Tooltip("Let a hand with nothing recorded use the other hand's grasp, mirrored. Untick " +
                 "for an instrument that is genuinely one-handed.")]
        [SerializeField] private bool _mirrorFromOtherHand = true;

        [Tooltip("The transform the grasp places. Leave empty for this object's own. Set it " +
                 "only when the grab moves a different transform — the two must be the same one.")]
        [SerializeField] private Transform _target;

        private static readonly List<GraspTool> HeldTools = new List<GraspTool>();

        private bool _heldLeft;
        private bool _heldRight;
        private bool _warnedNoLibrary;

        /// <summary>Every tool a hand has hold of right now.</summary>
        public static IReadOnlyList<GraspTool> Held => HeldTools;

        /// <summary>
        /// While true, no recorded grasp is replayed: every tool is held exactly as the grab
        /// framework holds it. The recorder sets it while a take is being lined up.
        ///
        /// <b>Why.</b> The hand HOLDING the tool during a take would otherwise snap the tool
        /// into its own recorded grasp — which sits in exactly the place the other hand is
        /// trying to reach. Recording the second hand of a tool was close to impossible.
        /// </summary>
        public static bool ReplaySuspended { get; set; }

        /// <summary>
        /// Raised by a framework adapter each time a hand takes a tool, saying what it did about
        /// it in words: the tool, the hand, and "recorded grasp", "mirrored from the LEFT
        /// hand", "free grab — nothing recorded", and so on.
        ///
        /// <b>Why.</b> A grasp that did not apply looks exactly like a tool held loosely, and a
        /// mirrored grasp that sat wrong looked exactly like one that never ran. The recorder
        /// puts this on its CHECK card, so the wearer reads what happened instead of guessing.
        /// </summary>
        public static event Action<GraspTool, GraspHand, string> Applied;

        /// <summary>Said by the adapter once it has decided how a grab is held.</summary>
        public static void ReportApplied(GraspTool tool, GraspHand hand, string what)
            => Applied?.Invoke(tool, hand, what);

        public GraspLibrary Library
        {
            get => _library;
            set => _library = value;
        }

        public string Id => string.IsNullOrWhiteSpace(_id) ? GraspMath.DeriveId(name) : _id.Trim();

        public bool MirrorFromOtherHand => _mirrorFromOtherHand;

        public Transform Target => _target != null ? _target : transform;

        public bool IsHeld => _heldLeft || _heldRight;

        /// <summary>How many hands have hold of it: 0, 1 or 2.</summary>
        public int HandCount => (_heldLeft ? 1 : 0) + (_heldRight ? 1 : 0);

        public bool IsHeldBy(GraspHand hand) => hand == GraspHand.Left ? _heldLeft : _heldRight;

        // Statics outlive a Play session when domain reload is switched off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            HeldTools.Clear();
            ReplaySuspended = false;
            Applied = null;
        }

        private void OnDisable() => SetHolders(false, false);

        /// <summary>
        /// Said by the framework adapter whenever the hands on this tool change. The adapter is
        /// the only thing that knows; everything else reads.
        /// </summary>
        public void SetHolders(bool left, bool right)
        {
            _heldLeft = left;
            _heldRight = right;

            bool listed = HeldTools.Contains(this);
            if (IsHeld && !listed) HeldTools.Add(this);
            else if (!IsHeld && listed) HeldTools.Remove(this);
        }

        /// <summary>
        /// How this tool sits in a hand, or false for "hold it as you would have anyway".
        /// </summary>
        public bool TryResolve(GraspHand hand, out GraspResolved resolved)
        {
            resolved = default;

            if (_library == null)
            {
                if (!_warnedNoLibrary)
                {
                    _warnedNoLibrary = true;
                    Debug.LogWarning($"[GraspKit:{name}] No Grasp Library assigned, so this tool " +
                                     "has no grasp to replay and none can be recorded for it. " +
                                     "Reported once.", this);
                }

                return false;
            }

            return _library.TryResolve(Id, hand, _mirrorFromOtherHand, out resolved);
        }

        /// <summary>
        /// Record this tool as it sits against a wrist right now. The measurement is taken here
        /// so that both sides of it use <see cref="Target"/> — the transform the grab moves.
        /// </summary>
        public bool Record(Pose wristWorld, GraspHand hand, GraspHandShape shape)
        {
            if (_library == null)
            {
                Debug.LogError($"[GraspKit:{name}] No Grasp Library assigned — there is nowhere " +
                               "to record to, so this take is dropped.", this);
                return false;
            }

            Transform t = Target;
            Pose local = GraspMath.ToLocal(wristWorld, new Pose(t.position, t.rotation));
            if (!_library.Record(Id, hand, GraspFrame.Wrist, local, shape)) return false;

            // Measured with every take, so a tool whose model was swapped is measured again.
            if (TryMeasureMirrorPlane(out MirrorPlaneMeasurement plane))
            {
                _library.SetMirrorPlane(Id, plane.Normal, plane.Centre);

                if (!plane.IsSymmetric)
                    Debug.LogWarning($"[GraspKit:{Id}] {plane.Describe()} — this tool has no " +
                                     "plane it is a mirror image across, so the OTHER hand's " +
                                     "mirrored grasp will sit wrong. Record that hand too; a " +
                                     "recording always beats a mirror.", this);
                else if (plane.IsAmbiguous)
                    Debug.LogWarning($"[GraspKit:{Id}] {plane.Describe()}", this);
                else
                    Debug.Log($"[GraspKit:{Id}] {plane.Describe()}.", this);
            }

            return true;
        }

        /// <summary>
        /// What was found when a tool's plane of symmetry was measured: the plane, how far from
        /// a true mirror the mesh is across it, and the same for the two planes not chosen.
        /// </summary>
        public readonly struct MirrorPlaneMeasurement
        {
            /// <summary>Asymmetry at or under this is a symmetric tool. Sampling alone costs a
            /// perfect mirror a fraction of a percent; a jaw on one side costs several.</summary>
            public const float SymmetricBelow = 0.02f;

            public readonly Vector3 Normal;
            public readonly Vector3 Centre;
            /// <summary>Mean reflection error across the chosen plane, as a fraction of the
            /// tool's size. <see cref="float.NaN"/> when the mesh could not be read and the
            /// plane is the thinnest side's.</summary>
            public readonly float Asymmetry;
            /// <summary>The chosen plane's normal as the mesh's own axis: X, Y or Z.</summary>
            public readonly string Axis;
            /// <summary>Every candidate's asymmetry, in words, for the report.</summary>
            public readonly string Scores;
            /// <summary>True when two planes scored a dead heat even finely: the tool is a
            /// mirror image across both, so either is right — or it is a rod with nothing to
            /// tell its sides apart, and the other hand may get it turned 180° about its
            /// length. If it does, type the other axis into the library, or record that hand.</summary>
            public readonly bool IsAmbiguous;

            public MirrorPlaneMeasurement(Vector3 normal, Vector3 centre, float asymmetry,
                                          string axis, string scores, bool ambiguous = false)
            {
                Normal = normal;
                Centre = centre;
                Asymmetry = asymmetry;
                Axis = axis;
                Scores = scores;
                IsAmbiguous = ambiguous;
            }

            public bool WasScored => !float.IsNaN(Asymmetry);
            public bool IsSymmetric => WasScored && Asymmetry <= SymmetricBelow;

            public string Describe()
            {
                if (!WasScored)
                    return $"mirror plane across mesh {Axis} (thinnest side; the mesh is not " +
                           "readable, so symmetry was not measured)";

                return $"mirror plane across mesh {Axis}, asymmetry {Asymmetry * 100f:F1} % " +
                       $"({Scores})" +
                       (IsAmbiguous ? " ⚠ TWO PLANES TIE — if the other hand holds it turned " +
                                      "180° about its length, type the other normal in the " +
                                      "library or record that hand" : string.Empty);
            }
        }

        /// <summary>Kept for callers that want only the plane. See the overload.</summary>
        public bool TryMeasureMirrorPlane(out Vector3 normal, out Vector3 centre)
        {
            bool found = TryMeasureMirrorPlane(out MirrorPlaneMeasurement plane);
            normal = plane.Normal;
            centre = plane.Centre;
            return found;
        }

        /// <summary>
        /// The tool's plane of symmetry, read off its geometry: the plane the tool is most
        /// nearly a MIRROR IMAGE of itself across — measured, by reflecting its vertices and
        /// seeing how far they land from the tool (<see cref="GraspMath.Asymmetry"/>), starting
        /// from the three axes of its largest mesh and then TILTED toward the best plane
        /// (<see cref="GraspMath.RefineMirrorPlane"/>).
        ///
        /// <b>⚠ THE THINNEST SIDE IS NOT THE ANSWER, AND NEITHER IS A MESH AXIS.</b> The
        /// thinnest side is right for a blade and wrong for anything pliers-shaped, which is
        /// symmetric only BETWEEN its arms. And an articulated jig's plane lay 25° off its
        /// largest part's local X: a mirror about a plane tilted by θ comes back rotated by 2θ,
        /// so the other hand held it 50° wrong, with nothing logged, because that is a valid
        /// pose. Where two axes score alike (a box, a pen) the thinnest side breaks the tie,
        /// so a blade still answers as it did.
        ///
        /// ⚠ Every enabled mesh with at least a twentieth of the largest's bounding VOLUME is
        /// measured, in the TOOL's space, so an articulated tool is judged whole; labels and
        /// cards — as wide as the instrument, with no volume — are left out so they cannot
        /// drag the plane toward them.
        ///
        /// ⚠ A mesh with Read/Write off is read back from its GPU vertex buffer. Only when that
        /// fails too is the largest mesh's thinnest side used, and the measurement says so.
        ///
        /// ⚠ It is a measurement. A tool symmetric about nothing gets its least-bad plane and
        /// a warning; record its second hand, which always beats a mirror.
        /// </summary>
        public bool TryMeasureMirrorPlane(out MirrorPlaneMeasurement plane)
        {
            plane = default;

            Transform target = Target;
            var parts = new List<Renderer>();
            var volumes = new List<float>();
            Renderer largest = null;
            float largestSize = 0f;
            float largestVolume = 0f;

            foreach (Renderer candidate in target.GetComponentsInChildren<Renderer>(false))
            {
                if (!(candidate is MeshRenderer) && !(candidate is SkinnedMeshRenderer)) continue;
                if (!candidate.enabled) continue;

                // Measured in the tool's own space, so a mesh authored at 100× under a scaled
                // parent is compared at the size it is drawn.
                Vector3 extent = candidate.localBounds.size;
                Vector3 scale = candidate.transform.lossyScale;
                float drawn = Vector3.Scale(extent, scale).magnitude;
                Vector3 box = Vector3.Scale(extent, scale);
                float volume = Mathf.Abs(box.x * box.y * box.z);

                parts.Add(candidate);
                volumes.Add(volume);

                if (drawn <= largestSize) continue;
                largestSize = drawn;
                largest = candidate;
                largestVolume = volume;
            }

            if (largest == null) return false;

            Bounds bounds = largest.localBounds;
            Vector3 lossy = largest.transform.lossyScale;
            Vector3 drawnSize = Vector3.Scale(bounds.size, lossy);
            drawnSize = new Vector3(Mathf.Abs(drawnSize.x), Mathf.Abs(drawnSize.y),
                                    Mathf.Abs(drawnSize.z));

            // The thinnest side: the tie-break, and the whole answer when nothing can be scored.
            int thinnest = 0;
            if (drawnSize.y < drawnSize.x && drawnSize.y <= drawnSize.z) thinnest = 1;
            else if (drawnSize.z < drawnSize.x && drawnSize.z < drawnSize.y) thinnest = 2;

            // The largest mesh's three axes, in the tool's space: the candidates.
            var axes = new Vector3[3];
            for (int i = 0; i < 3; i++)
                axes[i] = target.InverseTransformDirection(
                    largest.transform.TransformDirection(Axis(i))).normalized;

            Vector3 centre = target.InverseTransformPoint(largest.transform.TransformPoint(bounds.center));
            Vector3 normal = axes[thinnest];
            if (normal.sqrMagnitude <= 0.5f) return false;

            // Every substantial part's vertices, in the tool's space.
            Vector3[] vertices = GatherVertices(target, parts, volumes, largestVolume, largest,
                                                out bool largestRead);

            if (!largestRead)
            {
                plane = new MirrorPlaneMeasurement(normal, centre, float.NaN,
                                                   AxisName(thinnest), "not scored");
                return true;
            }

            float size = CloudSize(vertices);

            // Every axis is a starting point and is TILTED toward the best plane near it; the
            // coarse score of an axis says little about the plane 20° off it, and refining
            // only the best-scoring axis stranded a measurement in the wrong valley.
            var scores = new float[3];
            var normals = new Vector3[3];
            var planePoints = new Vector3[3];
            for (int i = 0; i < 3; i++)
            {
                normals[i] = axes[i];
                scores[i] = GraspMath.RefineMirrorPlane(vertices, ref normals[i], size,
                                                        out planePoints[i]);
            }

            // The least asymmetric plane wins.
            int chosen = 0;
            for (int i = 1; i < 3; i++)
                if (scores[i] < scores[chosen]) chosen = i;

            // A CLOSE CALL is settled at higher resolution. A rod-shaped tool is nearly a
            // mirror image across every plane through its length and only a jaw or an edge
            // on one side tells those planes apart — and choosing wrong turns the mirrored
            // tool 180° about its length in the other hand. Only a dead heat after that goes
            // to the thinnest side.
            int runnerUp = -1;
            for (int i = 0; i < 3; i++)
                if (i != chosen && (runnerUp < 0 || scores[i] < scores[runnerUp])) runnerUp = i;

            const float closeCall = 0.01f;
            const float deadHeat = 0.0005f;
            bool ambiguous = false;
            string fine = string.Empty;

            if (runnerUp >= 0 && scores[runnerUp] - scores[chosen] <= closeCall)
            {
                const int probes = GraspMath.SymmetryProbes * 4;
                const int reference = GraspMath.SymmetryReference * 4;

                float a = GraspMath.AsymmetryAcross(vertices, normals[chosen], size, probes, reference, out _);
                float b = GraspMath.AsymmetryAcross(vertices, normals[runnerUp], size, probes, reference, out _);

                fine = $"; close call re-scored finely: {AxisName(chosen)} {a * 100f:F2} % vs " +
                       $"{AxisName(runnerUp)} {b * 100f:F2} %";

                if (b < a - deadHeat) (chosen, runnerUp) = (runnerUp, chosen);
                else if (Mathf.Abs(a - b) <= deadHeat)
                {
                    ambiguous = true;
                    if (Mathf.Abs(scores[thinnest] - scores[chosen]) <= closeCall) chosen = thinnest;
                }
            }

            normal = normals[chosen];
            Vector3 planePoint = planePoints[chosen];
            float refined = scores[chosen];
            float tilt = Vector3.Angle(axes[chosen], normal);

            // Any point on the plane will do; the mesh centre projected onto it keeps the
            // stored centre near the geometry, where the library shows it.
            centre -= Vector3.Dot(centre - planePoint, normal) * normal;

            string report = $"best plane near X {scores[0] * 100f:F1} %, Y {scores[1] * 100f:F1} %, " +
                            $"Z {scores[2] * 100f:F1} %{fine}; chosen {AxisName(chosen)}, " +
                            $"tilted {tilt:F0}° off it";

            plane = new MirrorPlaneMeasurement(normal, centre, refined, AxisName(chosen), report,
                                               ambiguous);
            return true;
        }

        /// <summary>
        /// Fraction of the largest part's bounding VOLUME a part must reach to be measured.
        /// Volume, not size: a label or an info card is as wide as the instrument and has no
        /// volume at all, and it is exactly the thing that must not drag the plane.
        /// </summary>
        private const float MinPartFraction = 0.05f;

        private static Vector3[] GatherVertices(Transform target, List<Renderer> parts,
                                                List<float> volumes, float largestVolume,
                                                Renderer largest, out bool largestRead)
        {
            largestRead = false;
            var all = new List<Vector3>();

            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] != largest && volumes[i] < largestVolume * MinPartFraction) continue;

                Vector3[] local = ReadVertices(parts[i]);
                if (local == null) continue;
                if (parts[i] == largest) largestRead = true;

                Matrix4x4 toTool = target.worldToLocalMatrix * parts[i].transform.localToWorldMatrix;
                foreach (Vector3 v in local) all.Add(toTool.MultiplyPoint3x4(v));
            }

            return all.ToArray();
        }

        private static float CloudSize(Vector3[] vertices)
        {
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (Vector3 v in vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }

            return (max - min).magnitude;
        }

        private static Vector3 Axis(int index)
            => index == 0 ? Vector3.right : index == 1 ? Vector3.up : Vector3.forward;

        private static string AxisName(int index) => index == 0 ? "X" : index == 1 ? "Y" : "Z";

        /// <summary>
        /// A copy of a renderer's mesh vertices, or null when they cannot be had. A mesh with
        /// Read/Write off refuses <c>Mesh.vertices</c> — in the editor too — but its GPU
        /// vertex buffer can be read back, which is what makes an imported instrument
        /// measurable without touching its import settings.
        /// </summary>
        private static Vector3[] ReadVertices(Renderer renderer)
        {
            Mesh mesh = null;
            if (renderer is SkinnedMeshRenderer skinned) mesh = skinned.sharedMesh;
            else if (renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;

            if (mesh == null || mesh.vertexCount == 0) return null;
            if (mesh.isReadable) return mesh.vertices;

            return GpuVertices(mesh);
        }

        private static Vector3[] GpuVertices(Mesh mesh)
        {
            try
            {
                const UnityEngine.Rendering.VertexAttribute position =
                    UnityEngine.Rendering.VertexAttribute.Position;

                if (!mesh.HasVertexAttribute(position)) return null;
                if (mesh.GetVertexAttributeFormat(position) !=
                    UnityEngine.Rendering.VertexAttributeFormat.Float32 ||
                    mesh.GetVertexAttributeDimension(position) != 3)
                    return null;

                int stream = mesh.GetVertexAttributeStream(position);
                if ((mesh.vertexBufferTarget & GraphicsBuffer.Target.Raw) == 0)
                    mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw;

                using (GraphicsBuffer buffer = mesh.GetVertexBuffer(stream))
                {
                    if (buffer == null) return null;

                    int stride = mesh.GetVertexBufferStride(stream);
                    int offset = mesh.GetVertexAttributeOffset(position);
                    int count = mesh.vertexCount;

                    var bytes = new byte[stride * count];
                    buffer.GetData(bytes);

                    var result = new Vector3[count];
                    for (int i = 0; i < count; i++)
                    {
                        int at = i * stride + offset;
                        result[i] = new Vector3(BitConverter.ToSingle(bytes, at),
                                                BitConverter.ToSingle(bytes, at + 4),
                                                BitConverter.ToSingle(bytes, at + 8));
                    }

                    return result;
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException ||
                                      e is NotSupportedException)
            {
                return null;
            }
        }
    }
}
