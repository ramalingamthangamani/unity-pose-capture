using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static GraspKit.Tests.GraspTestSupport;

namespace GraspKit.Tests
{
    /// <summary>
    /// The component an instrument carries: what it is called, what it measures, and which
    /// hands it says have hold of it.
    /// </summary>
    public class GraspToolTests
    {
        private GameObject _go;
        private GraspTool _tool;
        private GraspLibrary _library;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("Pin (7)");
            _tool = _go.AddComponent<GraspTool>();
            _library = Library();
            _tool.Library = _library;
        }

        [TearDown]
        public void TearDown()
        {
            _tool.SetHolders(false, false);
            Object.DestroyImmediate(_go);
            Object.DestroyImmediate(_library);
        }

        [Test]
        public void A_tool_is_called_what_its_object_is_called_without_the_clone_number()
        {
            Assert.AreEqual("Pin", _tool.Id);
        }

        [Test]
        public void A_tool_places_its_own_transform_unless_told_otherwise()
        {
            Assert.AreSame(_go.transform, _tool.Target);
        }

        [Test]
        public void A_recording_is_the_tool_measured_from_the_wrist()
        {
            _go.transform.SetPositionAndRotation(new Vector3(1f, 1f, 1.1f), Quaternion.identity);
            var wrist = new Pose(new Vector3(1f, 1f, 1f), Quaternion.identity);

            Assert.IsTrue(_tool.Record(wrist, GraspHand.Right, Shape("s", 10f)));

            GraspEntry entry = _library.Find("Pin", GraspHand.Right);
            Assert.NotNull(entry);
            Assert.AreEqual(GraspFrame.Wrist, entry.Frame);
            AreEqual(new Vector3(0f, 0f, 0.1f), entry.Position);
        }

        [Test]
        public void What_was_recorded_is_what_is_resolved()
        {
            var wrist = new Pose(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            _go.transform.SetPositionAndRotation(new Vector3(0.1f, 0f, 0f), Quaternion.identity);
            _tool.Record(wrist, GraspHand.Right, null);

            Assert.IsTrue(_tool.TryResolve(GraspHand.Right, out GraspResolved resolved));

            // Replayed against the same wrist, the tool is back where it was.
            AreEqual(new Pose(_go.transform.position, _go.transform.rotation),
                     GraspMath.ToWorld(wrist, resolved.Local));
        }

        [Test]
        public void A_tool_with_no_library_resolves_nothing_and_says_so_once()
        {
            _tool.Library = null;
            LogAssert.Expect(LogType.Warning,
                             new System.Text.RegularExpressions.Regex("No Grasp Library"));

            Assert.IsFalse(_tool.TryResolve(GraspHand.Right, out _));
            Assert.IsFalse(_tool.TryResolve(GraspHand.Right, out _));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void A_tool_with_no_library_refuses_to_record()
        {
            _tool.Library = null;
            LogAssert.Expect(LogType.Error,
                             new System.Text.RegularExpressions.Regex("nowhere to record"));

            Assert.IsFalse(_tool.Record(Pose.identity, GraspHand.Right, null));
        }

        [Test]
        public void A_held_tool_is_on_the_list_of_held_tools()
        {
            Assert.IsFalse(_tool.IsHeld);
            CollectionAssert.DoesNotContain(GraspTool.Held, _tool);

            _tool.SetHolders(true, false);

            Assert.IsTrue(_tool.IsHeldBy(GraspHand.Left));
            Assert.IsFalse(_tool.IsHeldBy(GraspHand.Right));
            Assert.AreEqual(1, _tool.HandCount);
            CollectionAssert.Contains(GraspTool.Held, _tool);
        }

        [Test]
        public void A_second_hand_does_not_list_the_tool_twice()
        {
            int before = GraspTool.Held.Count;

            _tool.SetHolders(true, false);
            _tool.SetHolders(true, true);

            Assert.AreEqual(2, _tool.HandCount);
            Assert.AreEqual(before + 1, GraspTool.Held.Count);
        }

        [Test]
        public void A_tool_let_go_leaves_the_list()
        {
            _tool.SetHolders(false, true);
            _tool.SetHolders(false, false);

            Assert.IsFalse(_tool.IsHeld);
            CollectionAssert.DoesNotContain(GraspTool.Held, _tool);
        }
    }
}
