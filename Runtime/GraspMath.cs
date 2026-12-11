using System.Text.RegularExpressions;
using UnityEngine;

namespace GraspKit
{
    /// <summary>
    /// The arithmetic of a grasp: into a frame, out of it, and across to the other hand. Pure
    /// functions, so every rule here is proved without a headset.
    /// </summary>
    public static class GraspMath
    {
        // ── Frames ──────────────────────────────────────────────────────────────

        /// <summary>A world pose expressed in a frame's own space.</summary>
        public static Pose ToLocal(Pose frame, Pose world)
        {
            Quaternion inverse = Quaternion.Inverse(frame.rotation);
            return new Pose(inverse * (world.position - frame.position),
                            inverse * world.rotation);
        }

        /// <summary>A frame-local pose back in the world.</summary>
        public static Pose ToWorld(Pose frame, Pose local)
        {
            return new Pose(frame.position + frame.rotation * local.position,
                            frame.rotation * local.rotation);
        }

        public static GraspHand Opposite(GraspHand hand)
            => hand == GraspHand.Left ? GraspHand.Right : GraspHand.Left;

        // ── Identity ────────────────────────────────────────────────────────────

        private static readonly Regex CloneSuffix =
            new Regex(@"\s*\(\d+\)\s*$", RegexOptions.Compiled);

        /// <summary>
        /// The tool id an object's name implies: the name with a trailing all-digit clone suffix
        /// removed and nothing else touched, so <c>Pin (1)</c> … <c>Pin (22)</c> are one
        /// instrument with one grasp.
        ///
        /// ⚠ Only digits are stripped. A rule that dropped any bracket would fold
        /// <c>Pin (Left)</c> into <c>Pin</c> and hand a deliberately different instrument the
        /// generic grasp.
        /// </summary>
        public static string DeriveId(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName)) return string.Empty;
            return CloneSuffix.Replace(objectName.Trim(), string.Empty).Trim();
        }

        // ── Mirroring ───────────────────────────────────────────────────────────

        /// <summary>
        /// Whether two hands' axes describe mirror images of one another. They must, for a
        /// mirror to mean anything: two frames of the same chirality are a rotated copy, and
        /// "mirroring" between them would build an improper rotation that Unity accepts and
        /// draws as garbage.
        /// </summary>
        public static bool IsMirrorPair(GraspHandAxes a, GraspHandAxes b)
            => a.IsValid && b.IsValid && a.Chirality * b.Chirality < 0f;

        /// <summary>
        /// A direction or offset in one hand's space, as the other hand means it: so far toward
        /// the fingers, so far out of the back of the hand, so far toward the thumb.
        /// </summary>
        public static Vector3 MirrorVector(Vector3 v, GraspHandAxes from, GraspHandAxes to)
        {
            return Vector3.Dot(v, from.Distal) * to.Distal +
                   Vector3.Dot(v, from.Dorsal) * to.Dorsal +
                   Vector3.Dot(v, from.ThumbSide) * to.ThumbSide;
        }

        /// <summary>
        /// Where a tool sits in the OTHER hand, given where it sits in this one.
        ///
        /// A reflected tool is a mirror-image object, which a rigid instrument is not — unless it
        /// is symmetric about one of its own planes, and nearly every hand instrument is.
        /// <paramref name="toolAxis"/> names the tool's local axis that runs THROUGH that plane.
        /// The result is a true rotation: the reflection between the hands and the flip of the
        /// tool's own axis cancel into one.
        ///
        /// ⚠ The tool's pivot is assumed to lie on its symmetry plane. One that does not lands
        /// off by twice its distance from it, and that tool needs a recording per hand.
        /// </summary>
        public static Pose MirrorPlacement(Pose local, GraspHandAxes from, GraspHandAxes to,
                                           GraspMirrorAxis toolAxis)
        {
            return MirrorPlacement(local, from, to, AxisVector(toolAxis), Vector3.zero);
        }

        /// <summary>
        /// Where a tool sits in the OTHER hand, mirrored about the tool's own plane of
        /// symmetry — given as a point on that plane and its normal, both in the tool's space.
        ///
        /// <b>⚠ THE PLANE GOES THROUGH THE TOOL'S GEOMETRY, NOT ITS PIVOT.</b> A pivot is
        /// wherever the mesh was exported from, and it is routinely nowhere near the tool. A
        /// mirror about the pivot puts the tool on the far side of the pivot — twice the
        /// pivot's distance from where the hand is — and nothing logs, because the pose is a
        /// perfectly valid pose. <paramref name="planePoint"/> is what closes that: every point
        /// of the tool lands where the mirror image of its opposite number was.
        /// </summary>
        public static Pose MirrorPlacement(Pose local, GraspHandAxes from, GraspHandAxes to,
                                           Vector3 planeNormal, Vector3 planePoint)
        {
            Vector3 n = planeNormal.sqrMagnitude > 1e-8f ? planeNormal.normalized : Vector3.right;

            Vector3 forward = Vector3.forward - 2f * Vector3.Dot(Vector3.forward, n) * n;
            Vector3 up = Vector3.up - 2f * Vector3.Dot(Vector3.up, n) * n;

            Vector3 mirroredForward = MirrorVector(local.rotation * forward, from, to);
            Vector3 mirroredUp = MirrorVector(local.rotation * up, from, to);

            // The plane's own offset from the pivot, doubled: how far the pivot has to move
            // for the geometry, rather than the pivot, to be what is mirrored.
            Vector3 shift = 2f * Vector3.Dot(planePoint, n) * n;

            return new Pose(MirrorVector(local.position + local.rotation * shift, from, to),
                            Quaternion.LookRotation(mirroredForward, mirroredUp));
        }

        public static Vector3 AxisVector(GraspMirrorAxis axis)
        {
            switch (axis)
            {
                case GraspMirrorAxis.X: return Vector3.right;
                case GraspMirrorAxis.Y: return Vector3.up;
                default: return Vector3.forward;
            }
        }

        /// <summary>The tool-space reflection of a point in the tool's plane of symmetry.</summary>
        public static Vector3 ReflectInPlane(Vector3 point, Vector3 planeNormal, Vector3 planePoint)
        {
            Vector3 n = planeNormal.normalized;
            return point - 2f * Vector3.Dot(point - planePoint, n) * n;
        }

        // ── Symmetry ────────────────────────────────────────────────────────────

        /// <summary>How many vertices are reflected when a plane is scored.</summary>
        public const int SymmetryProbes = 256;

        /// <summary>How many vertices each reflection is matched against.</summary>
        public const int SymmetryReference = 2048;

        /// <summary>
        /// How far from symmetric a mesh is about a plane: the mean distance from each
        /// reflected vertex to the nearest vertex of the mesh, as a fraction of
        /// <paramref name="size"/>. 0 is a perfect mirror; a tool with a jaw on one side only
        /// scores several percent.
        ///
        /// <b>⚠ THIS IS WHAT CHOOSES THE MIRROR PLANE, AND THE THINNEST SIDE DOES NOT.</b> A
        /// pair of pliers is thinnest across its flat, but its plane of symmetry is the one
        /// BETWEEN its two arms. Mirroring about the flat put the tool a shift of twice the
        /// plane's offset from the pivot away from the hand — 20 cm on the rongeur this was
        /// found on — and nothing logged, because that is a valid pose.
        ///
        /// Vertices are sampled by stride, so the cost is bounded whatever the mesh.
        /// </summary>
        public static float Asymmetry(Vector3[] vertices, Vector3 planeNormal, Vector3 planePoint,
                                      float size)
            => Asymmetry(vertices, planeNormal, planePoint, size, SymmetryProbes, SymmetryReference);

        /// <summary>
        /// <see cref="Asymmetry(Vector3[],Vector3,Vector3,float)"/> at a chosen resolution. A
        /// close call between two planes — a rod-shaped tool is nearly a mirror image across
        /// EVERY plane through its length, and only the jaw on one side tells them apart — is
        /// settled by scoring both again with more vertices.
        /// </summary>
        public static float Asymmetry(Vector3[] vertices, Vector3 planeNormal, Vector3 planePoint,
                                      float size, int probes, int reference)
        {
            if (vertices == null || vertices.Length == 0 || size <= 0f) return float.MaxValue;

            Vector3 n = planeNormal.normalized;
            int probeStride = Mathf.Max(1, vertices.Length / Mathf.Max(1, probes));
            int refStride = Mathf.Max(1, vertices.Length / Mathf.Max(1, reference));

            float total = 0f;
            int sampled = 0;

            for (int i = 0; i < vertices.Length; i += probeStride)
            {
                Vector3 reflected = ReflectInPlane(vertices[i], n, planePoint);
                float nearest = float.MaxValue;

                for (int j = 0; j < vertices.Length; j += refStride)
                {
                    float d = (vertices[j] - reflected).sqrMagnitude;
                    if (d < nearest) nearest = d;
                }

                total += Mathf.Sqrt(nearest);
                sampled++;
            }

            return sampled == 0 ? float.MaxValue : total / sampled / size;
        }

        /// <summary>
        /// The asymmetry of a mesh about the plane with this normal that best splits it: the
        /// plane is placed midway between the mesh's two extremes along the normal, which is
        /// exact for a symmetric mesh and the obvious guess for one that is not.
        /// </summary>
        public static float AsymmetryAcross(Vector3[] vertices, Vector3 normal, float size,
                                            out Vector3 planePoint)
            => AsymmetryAcross(vertices, normal, size, SymmetryProbes, SymmetryReference,
                               out planePoint);

        public static float AsymmetryAcross(Vector3[] vertices, Vector3 normal, float size,
                                            int probes, int reference, out Vector3 planePoint)
        {
            Vector3 n = normal.normalized;
            float min = float.MaxValue, max = float.MinValue;

            foreach (Vector3 v in vertices)
            {
                float d = Vector3.Dot(v, n);
                if (d < min) min = d;
                if (d > max) max = d;
            }

            planePoint = n * (0.5f * (min + max));
            return Asymmetry(vertices, n, planePoint, size, probes, reference);
        }

        /// <summary>
        /// Tilt a plane's normal, a few degrees at a time and then finer, toward the plane the
        /// mesh is most nearly a mirror image across. Returns the asymmetry there.
        ///
        /// <b>Why.</b> A tool's plane of symmetry is NOT always one of its mesh's axes: an
        /// articulated jig measured here lay 25° off its largest part's local X, and a mirror
        /// about a plane tilted by θ comes back rotated by 2θ — the other hand held the tool
        /// 50° wrong, and nothing logged. The grasps a wearer recorded for BOTH hands were the
        /// evidence: they were mirror images of each other about the tilted plane, not the axis.
        ///
        /// Coordinate descent on two tilt axes; a few dozen scores at most.
        /// </summary>
        public static float RefineMirrorPlane(Vector3[] vertices, ref Vector3 normal, float size,
                                              out Vector3 planePoint)
        {
            normal = normal.normalized;
            float best = AsymmetryAcross(vertices, normal, size, out planePoint);
            float[] stepsDegrees = { 10f, 3f, 1f };

            foreach (float step in stepsDegrees)
            {
                bool improved = true;
                for (int round = 0; improved && round < 6; round++)
                {
                    improved = false;
                    Vector3 a = Perpendicular(normal);
                    Vector3 b = Vector3.Cross(normal, a);

                    foreach (Vector3 axis in new[] { a, b })
                    {
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            Vector3 candidate = Quaternion.AngleAxis(sign * step, axis) * normal;
                            float score = AsymmetryAcross(vertices, candidate, size, out Vector3 p);
                            if (score >= best - 1e-5f) continue;

                            best = score;
                            normal = candidate;
                            planePoint = p;
                            improved = true;
                        }
                    }
                }
            }

            return best;
        }

        private static Vector3 Perpendicular(Vector3 n)
        {
            Vector3 pick = Mathf.Abs(n.x) < 0.9f ? Vector3.right : Vector3.up;
            return Vector3.Cross(n, pick).normalized;
        }

        /// <summary>
        /// One finger joint's local rotation, on the other hand.
        ///
        /// A joint's rotation takes its parent's axes to its own, and both are hand axes — so
        /// the mirrored joint is the rotation that takes the OTHER hand's axes to the mirrored
        /// directions. On a skeleton whose left hand is the right one turned inside out this
        /// comes back as the same quaternion, which is why such skeletons appear not to need
        /// mirroring at all.
        /// </summary>
        public static Quaternion MirrorJoint(Quaternion local, GraspHandAxes from, GraspHandAxes to)
        {
            Vector3 distal = MirrorVector(local * from.Distal, from, to);
            Vector3 dorsal = MirrorVector(local * from.Dorsal, from, to);

            return Quaternion.LookRotation(distal, dorsal) *
                   Quaternion.Inverse(Quaternion.LookRotation(to.Distal, to.Dorsal));
        }

        /// <summary>A whole finger shape, on the other hand. A new object; the source is left alone.</summary>
        public static GraspHandShape MirrorShape(GraspHandShape shape, GraspHandAxes from,
                                                 GraspHandAxes to)
        {
            GraspHandShape mirrored = shape.Clone();
            for (int i = 0; i < mirrored.Joints.Length; i++)
                mirrored.Joints[i] = MirrorJoint(shape.Joints[i], from, to);

            return mirrored;
        }

        /// <summary>
        /// A pose reflected in the plane through one of its frame's own axes — the mirror for a
        /// <see cref="GraspFrame.GrabPoint"/> placement, whose two hands' frames are reflections
        /// about one local axis rather than anatomical hand frames.
        /// </summary>
        public static Pose MirrorAcrossAxis(Pose local, GraspMirrorAxis axis)
        {
            Vector3 p = local.position;
            Quaternion q = local.rotation;

            switch (axis)
            {
                case GraspMirrorAxis.X:
                    return new Pose(new Vector3(-p.x, p.y, p.z),
                                    new Quaternion(q.x, -q.y, -q.z, q.w));

                case GraspMirrorAxis.Y:
                    return new Pose(new Vector3(p.x, -p.y, p.z),
                                    new Quaternion(-q.x, q.y, -q.z, q.w));

                default:
                    return new Pose(new Vector3(p.x, p.y, -p.z),
                                    new Quaternion(-q.x, -q.y, q.z, q.w));
            }
        }
    }
}
