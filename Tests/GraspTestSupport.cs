using NUnit.Framework;
using UnityEngine;

namespace GraspKit.Tests
{
    /// <summary>Shared fixtures: the two hand conventions the kit has to survive, and
    /// comparisons that treat q and -q as the one rotation they are.</summary>
    internal static class GraspTestSupport
    {
        /// <summary>A skeleton whose left hand mirrors the right across local X.</summary>
        public static readonly GraspHandAxes ReflectedRight =
            new GraspHandAxes(Vector3.forward, Vector3.up, Vector3.left);

        public static readonly GraspHandAxes ReflectedLeft =
            new GraspHandAxes(Vector3.forward, Vector3.up, Vector3.right);

        /// <summary>A skeleton whose left hand is the right one turned inside out: every axis
        /// reversed.</summary>
        public static readonly GraspHandAxes InvertedRight =
            new GraspHandAxes(Vector3.right, Vector3.up, Vector3.forward);

        public static readonly GraspHandAxes InvertedLeft =
            new GraspHandAxes(Vector3.left, Vector3.down, Vector3.back);

        public static void AreEqual(Quaternion expected, Quaternion actual, string message = null)
        {
            Assert.Less(Quaternion.Angle(expected, actual), 0.05f,
                $"{message} expected {expected.eulerAngles}, got {actual.eulerAngles}");
        }

        public static void AreEqual(Vector3 expected, Vector3 actual, string message = null)
        {
            Assert.Less((expected - actual).magnitude, 1e-4f,
                $"{message} expected {expected:F5}, got {actual:F5}");
        }

        public static void AreEqual(Pose expected, Pose actual, string message = null)
        {
            AreEqual(expected.position, actual.position, message);
            AreEqual(expected.rotation, actual.rotation, message);
        }

        public static GraspHandShape Shape(string skeleton, float degrees)
        {
            var shape = new GraspHandShape();
            shape.Resize(skeleton, new[] { 3, 4, 4, 4, 4 });
            for (int i = 0; i < shape.Joints.Length; i++)
                shape.Joints[i] = Quaternion.Euler(degrees + i, i * 2f, -i);
            return shape;
        }

        public static GraspLibrary Library()
        {
            var library = ScriptableObject.CreateInstance<GraspLibrary>();
            library.hideFlags = HideFlags.HideAndDontSave;
            return library;
        }
    }
}
