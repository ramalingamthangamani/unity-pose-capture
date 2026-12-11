using NUnit.Framework;
using UnityEngine;
using static GraspKit.Tests.GraspTestSupport;

namespace GraspKit.Tests
{
    /// <summary>
    /// Mirroring about the tool's GEOMETRY. A tool's pivot is wherever its mesh was exported
    /// from, and a mirror about the pivot puts the tool twice the pivot's distance from the hand
    /// — a valid pose, so nothing logs. These pin the mirror to the mesh instead.
    /// </summary>
    public class GraspMirrorPlaneTests
    {
        /// <summary>A grasp of a tool whose mesh sits 27 cm from its pivot.</summary>
        private static readonly Pose Placement = new Pose(
            new Vector3(0.19f, 0.12f, 0.12f), Quaternion.Euler(35f, -120f, 60f));

        private static readonly Vector3 Centre = new Vector3(0.02f, 0.26f, -0.05f);
        private static readonly Vector3 Normal = new Vector3(1f, 0.4f, -0.2f).normalized;

        private GameObject _root;
        private GraspLibrary _library;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            if (_library != null) Object.DestroyImmediate(_library);
            GraspTool.ReplaySuspended = false;
        }

        // ── The maths ───────────────────────────────────────────────────────────

        [Test]
        public void Every_point_of_the_tool_lands_on_the_mirror_image_of_its_opposite_number(
            [Values(true, false)] bool inverted)
        {
            GraspHandAxes right = inverted ? InvertedRight : ReflectedRight;
            GraspHandAxes left = inverted ? InvertedLeft : ReflectedLeft;

            Pose mirrored = GraspMath.MirrorPlacement(Placement, right, left, Normal, Centre);

            foreach (Vector3 point in new[]
                     {
                         Centre, Vector3.zero, new Vector3(0.1f, 0.3f, 0f),
                         new Vector3(-0.04f, 0.2f, 0.07f),
                     })
            {
                Vector3 opposite = GraspMath.ReflectInPlane(point, Normal, Centre);

                Vector3 inRightHand = Placement.position + Placement.rotation * point;
                Vector3 inLeftHand = mirrored.position + mirrored.rotation * opposite;

                AreEqual(GraspMath.MirrorVector(inRightHand, right, left), inLeftHand,
                         $"Tool point {point:F2}:");
            }
        }

        [Test]
        public void The_mesh_stays_in_the_hand_however_far_away_the_pivot_is()
        {
            Pose mirrored = GraspMath.MirrorPlacement(
                Placement, ReflectedRight, ReflectedLeft, Normal, Centre);

            float before = (Placement.position + Placement.rotation * Centre).magnitude;
            float after = (mirrored.position + mirrored.rotation * Centre).magnitude;

            Assert.AreEqual(before, after, 1e-4f,
                "The middle of the tool is as far from the wrist in one hand as in the other.");
        }

        [Test]
        public void A_mirror_about_the_pivot_moves_the_mesh_and_that_is_the_fault_being_fixed()
        {
            Pose aboutPivot = GraspMath.MirrorPlacement(
                Placement, ReflectedRight, ReflectedLeft, Normal, Vector3.zero);
            Pose aboutMesh = GraspMath.MirrorPlacement(
                Placement, ReflectedRight, ReflectedLeft, Normal, Centre);

            Vector3 wrong = aboutPivot.position + aboutPivot.rotation * Centre;
            Vector3 right = aboutMesh.position + aboutMesh.rotation * Centre;

            float expected = 2f * Mathf.Abs(Vector3.Dot(Centre, Normal));
            Assert.AreEqual(expected, (wrong - right).magnitude, 1e-4f,
                "Off by twice the mesh's distance from the pivot, across the plane.");
        }

        [Test]
        public void A_plane_through_the_pivot_is_the_old_axis_mirror(
            [Values(GraspMirrorAxis.X, GraspMirrorAxis.Y, GraspMirrorAxis.Z)] GraspMirrorAxis axis)
        {
            AreEqual(
                GraspMath.MirrorPlacement(Placement, InvertedRight, InvertedLeft, axis),
                GraspMath.MirrorPlacement(Placement, InvertedRight, InvertedLeft,
                                          GraspMath.AxisVector(axis), Vector3.zero));
        }

        [Test]
        public void Mirroring_twice_about_the_mesh_is_no_mirror_at_all()
        {
            Pose there = GraspMath.MirrorPlacement(
                Placement, ReflectedRight, ReflectedLeft, Normal, Centre);
            Pose back = GraspMath.MirrorPlacement(
                there, ReflectedLeft, ReflectedRight, Normal, Centre);

            AreEqual(Placement, back);
        }

        [Test]
        public void A_point_on_the_plane_is_its_own_reflection()
        {
            AreEqual(Centre, GraspMath.ReflectInPlane(Centre, Normal, Centre));

            Vector3 inPlane = Centre + Vector3.Cross(Normal, Vector3.up) * 0.3f;
            AreEqual(inPlane, GraspMath.ReflectInPlane(inPlane, Normal, Centre));
        }

        // ── The library ─────────────────────────────────────────────────────────

        [Test]
        public void A_measured_plane_is_what_the_other_hand_is_mirrored_about()
        {
            _library = Library();
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Placement, Shape("s", 10f));
            _library.SetMirrorPlane("Pen", Normal, Centre);

            Assert.IsTrue(_library.TryResolve("Pen", GraspHand.Right, true,
                                              out GraspResolved resolved));

            AreEqual(GraspMath.MirrorPlacement(Placement, ReflectedLeft, ReflectedRight,
                                               Normal, Centre), resolved.Local);
        }

        [Test]
        public void A_grasp_with_no_measured_plane_still_mirrors_about_the_pivot()
        {
            _library = Library();
            _library.SetHandAxes(ReflectedLeft, ReflectedRight);
            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Placement, null);

            _library.TryResolve("Pen", GraspHand.Right, true, out GraspResolved resolved);

            AreEqual(GraspMath.MirrorPlacement(Placement, ReflectedLeft, ReflectedRight,
                                               GraspMirrorAxis.X), resolved.Local);
        }

        [Test]
        public void The_plane_belongs_to_the_tool_so_both_hands_share_it()
        {
            _library = Library();
            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Placement, null);
            _library.Record("Pen", GraspHand.Right, GraspFrame.Wrist, Placement, null);
            _library.Record("Saw", GraspHand.Right, GraspFrame.Wrist, Placement, null);

            Assert.IsTrue(_library.SetMirrorPlane("Pen", Normal * 3f, Centre));

            Assert.IsTrue(_library.Find("Pen", GraspHand.Left).HasMirrorPlane);
            AreEqual(Normal, _library.Find("Pen", GraspHand.Right).MirrorNormal,
                     "Stored as a unit normal.");
            Assert.IsFalse(_library.Find("Saw", GraspHand.Right).HasMirrorPlane);
        }

        [Test]
        public void A_plane_with_no_direction_is_refused()
        {
            _library = Library();
            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Placement, null);

            Assert.IsFalse(_library.SetMirrorPlane("Pen", Vector3.zero, Centre));
            Assert.IsFalse(_library.Find("Pen", GraspHand.Left).HasMirrorPlane);
        }

        [Test]
        public void An_imported_grab_point_grasp_is_given_no_plane()
        {
            // Its mirror is about its grab point's own axis; a mesh plane means nothing to it.
            _library = Library();
            _library.Record("Punch", GraspHand.Right, GraspFrame.GrabPoint, Placement, null);

            Assert.IsFalse(_library.SetMirrorPlane("Punch", Normal, Centre));
        }

        [Test]
        public void A_new_take_keeps_the_plane_that_was_set()
        {
            _library = Library();
            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Placement, null);
            _library.SetMirrorPlane("Pen", Normal, Centre);

            _library.Record("Pen", GraspHand.Left, GraspFrame.Wrist, Pose.identity, null);

            Assert.IsTrue(_library.Find("Pen", GraspHand.Left).HasMirrorPlane);
        }

        // ── Measuring a tool ────────────────────────────────────────────────────

        private GraspTool Tool(Vector3 meshOffset, Vector3 meshSize, Quaternion meshTurn)
        {
            _root = new GameObject("Blade");
            GraspTool tool = _root.AddComponent<GraspTool>();

            GameObject mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mesh.name = "Mesh";
            mesh.transform.SetParent(_root.transform, false);
            mesh.transform.localPosition = meshOffset;
            mesh.transform.localRotation = meshTurn;
            mesh.transform.localScale = meshSize;

            return tool;
        }

        [Test]
        public void The_plane_runs_through_the_middle_of_the_mesh_not_the_pivot()
        {
            GraspTool tool = Tool(new Vector3(0f, 0.27f, 0f), new Vector3(0.002f, 0.12f, 0.02f),
                                  Quaternion.identity);

            Assert.IsTrue(tool.TryMeasureMirrorPlane(out Vector3 normal, out Vector3 centre));

            AreEqual(new Vector3(0f, 0.27f, 0f), centre);
            Assert.AreEqual(1f, Mathf.Abs(Vector3.Dot(normal, Vector3.right)), 1e-3f,
                "A blade 2 mm thick is symmetric about the plane its thickness crosses.");
        }

        [Test]
        public void The_plane_follows_a_mesh_that_is_turned_inside_the_tool()
        {
            // The mesh's thin side is its own X; turned a quarter about Y that is the tool's Z.
            GraspTool tool = Tool(Vector3.zero, new Vector3(0.002f, 0.12f, 0.02f),
                                  Quaternion.Euler(0f, 90f, 0f));

            tool.TryMeasureMirrorPlane(out Vector3 normal, out _);

            Assert.AreEqual(1f, Mathf.Abs(Vector3.Dot(normal, Vector3.forward)), 1e-3f);
        }

        [Test]
        public void The_largest_mesh_decides_and_a_label_beside_it_does_not()
        {
            GraspTool tool = Tool(new Vector3(0f, 0.1f, 0f), new Vector3(0.004f, 0.2f, 0.03f),
                                  Quaternion.identity);

            GameObject label = GameObject.CreatePrimitive(PrimitiveType.Cube);
            label.transform.SetParent(_root.transform, false);
            label.transform.localPosition = new Vector3(0.065f, 0.1f, 0f);
            label.transform.localScale = new Vector3(0.04f, 0.001f, 0.02f);

            tool.TryMeasureMirrorPlane(out Vector3 normal, out Vector3 centre);

            AreEqual(new Vector3(0f, 0.1f, 0f), centre);
            Assert.AreEqual(1f, Mathf.Abs(Vector3.Dot(normal, Vector3.right)), 1e-3f);
        }

        /// <summary>
        /// A pliers-shaped tool as one mesh: a flat plate with a jaw block on ONE end of ONE
        /// face. Thinnest across Y; a mirror image of itself across Z only.
        /// </summary>
        private GraspTool PliersTool()
        {
            _root = new GameObject("Rongeur");
            GraspTool tool = _root.AddComponent<GraspTool>();

            var go = new GameObject("Mesh");
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshRenderer>();
            go.AddComponent<MeshFilter>().sharedMesh = BoxesMesh(
                new Bounds(new Vector3(0f, 0.005f, 0f), new Vector3(0.2f, 0.01f, 0.05f)),
                new Bounds(new Vector3(0.075f, 0.025f, 0f), new Vector3(0.05f, 0.03f, 0.05f)));

            return tool;
        }

        private static Mesh BoxesMesh(params Bounds[] boxes)
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            foreach (Bounds b in boxes)
            {
                // Corners plus face centres: enough for a reflection to find, or miss, a match.
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                        {
                            if (x == 0 && y == 0 && z == 0) continue;
                            vertices.Add(b.center + Vector3.Scale(b.extents, new Vector3(x, y, z)));
                        }
            }

            var mesh = new Mesh { vertices = vertices.ToArray() };
            mesh.RecalculateBounds();
            return mesh;
        }

        [Test]
        public void A_pliers_shaped_tool_mirrors_between_its_arms_not_across_its_flat()
        {
            GraspTool tool = PliersTool();

            Assert.IsTrue(tool.TryMeasureMirrorPlane(out GraspTool.MirrorPlaneMeasurement plane));

            Assert.AreEqual("Z", plane.Axis,
                "The thinnest side is Y, but the jaw sits on one face only, so Y is not a " +
                $"plane of symmetry. Scores: {plane.Scores}");
            Assert.AreEqual(1f, Mathf.Abs(Vector3.Dot(plane.Normal, Vector3.forward)), 1e-3f);
            Assert.IsTrue(plane.IsSymmetric, plane.Describe());
        }

        [Test]
        public void A_plane_tilted_off_every_mesh_axis_is_found_by_tilting()
        {
            // A lopsided cloud and its reflection in a plane 20° off X: symmetric about THAT
            // plane only. Found from the X axis by refinement, within a degree or two.
            Vector3 trueNormal = (Quaternion.AngleAxis(20f, Vector3.up) * Vector3.right).normalized;
            Vector3 onPlane = new Vector3(0.01f, 0.02f, -0.015f);

            var points = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i < 40; i++)
            {
                var p = new Vector3(0.02f + 0.003f * i, 0.05f * Mathf.Sin(i * 0.7f),
                                    0.04f * Mathf.Cos(i * 1.3f) - 0.1f + 0.004f * i);
                points.Add(p);
                points.Add(GraspMath.ReflectInPlane(p, trueNormal, onPlane));
            }

            _root = new GameObject("Jig");
            GraspTool tool = _root.AddComponent<GraspTool>();
            var go = new GameObject("Mesh");
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshRenderer>();
            var mesh = new Mesh { vertices = points.ToArray() };
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;

            Assert.IsTrue(tool.TryMeasureMirrorPlane(out GraspTool.MirrorPlaneMeasurement plane));

            Assert.Less(Vector3.Angle(plane.Normal, trueNormal) % 180f, 2.5f, plane.Describe());
            Assert.IsTrue(plane.IsSymmetric, plane.Describe());
            Assert.Less(Mathf.Abs(Vector3.Dot(plane.Centre - onPlane, trueNormal)), 1e-3f,
                "The stored centre must lie on the plane.");
        }

        [Test]
        public void A_tool_symmetric_about_nothing_is_reported_as_such()
        {
            _root = new GameObject("Lump");
            GraspTool tool = _root.AddComponent<GraspTool>();

            var go = new GameObject("Mesh");
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshRenderer>();
            go.AddComponent<MeshFilter>().sharedMesh = BoxesMesh(
                new Bounds(Vector3.zero, new Vector3(0.2f, 0.02f, 0.05f)),
                new Bounds(new Vector3(0.08f, 0.03f, 0.02f), new Vector3(0.03f, 0.04f, 0.01f)),
                new Bounds(new Vector3(-0.06f, -0.03f, -0.02f), new Vector3(0.05f, 0.04f, 0.01f)));

            Assert.IsTrue(tool.TryMeasureMirrorPlane(out GraspTool.MirrorPlaneMeasurement plane));
            Assert.IsFalse(plane.IsSymmetric, plane.Describe());
        }

        [Test]
        public void A_perfect_mirror_scores_zero_and_a_lopsided_one_does_not()
        {
            Vector3[] box =
            {
                new Vector3(-1f, -1f, -1f), new Vector3(1f, -1f, -1f), new Vector3(-1f, 1f, -1f),
                new Vector3(1f, 1f, -1f), new Vector3(-1f, -1f, 1f), new Vector3(1f, -1f, 1f),
                new Vector3(-1f, 1f, 1f), new Vector3(1f, 1f, 1f),
            };

            Assert.AreEqual(0f, GraspMath.Asymmetry(box, Vector3.right, Vector3.zero, 2f), 1e-6f);

            Vector3[] lopsided = { new Vector3(-1f, 0f, 0f), new Vector3(1f, 0f, 0f),
                                   new Vector3(1f, 1f, 0f) };
            Assert.Greater(GraspMath.Asymmetry(lopsided, Vector3.right, Vector3.zero, 2f), 0.1f);
            Assert.AreEqual(0f, GraspMath.Asymmetry(lopsided, Vector3.forward, Vector3.zero, 2f),
                            1e-6f, "Every point lies ON the Z plane, so it is its own reflection.");
        }

        [Test]
        public void A_mesh_that_is_switched_off_is_not_measured()
        {
            GraspTool tool = Tool(Vector3.zero, Vector3.one * 0.1f, Quaternion.identity);
            _root.GetComponentInChildren<Renderer>().enabled = false;

            Assert.IsFalse(tool.TryMeasureMirrorPlane(out _, out _));
        }

        [Test]
        public void A_take_measures_the_plane_as_it_records()
        {
            GraspTool tool = Tool(new Vector3(0f, 0.27f, 0f), new Vector3(0.002f, 0.12f, 0.02f),
                                  Quaternion.identity);
            _library = Library();
            tool.Library = _library;

            Assert.IsTrue(tool.Record(Pose.identity, GraspHand.Left, null));

            GraspEntry entry = _library.Find("Blade", GraspHand.Left);
            Assert.IsTrue(entry.HasMirrorPlane);
            AreEqual(new Vector3(0f, 0.27f, 0f), entry.MirrorCentre);
        }

        // ── Holding freely while recording ──────────────────────────────────────

        [Test]
        public void Replay_is_on_unless_something_suspends_it()
        {
            Assert.IsFalse(GraspTool.ReplaySuspended);
        }
    }
}
