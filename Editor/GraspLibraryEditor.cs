using UnityEditor;
using UnityEngine;

namespace GraspKit.EditorTools
{
    /// <summary>
    /// The library as a list a person can read: one line per grasp, with the two things worth
    /// changing by hand — which fingers stay free, and whether the grasp should exist at all.
    ///
    /// The default inspector shows every entry as a wall of quaternions, which is accurate and
    /// tells nobody whether the scalpel has been recorded.
    /// </summary>
    [CustomEditor(typeof(GraspLibrary))]
    public class GraspLibraryEditor : Editor
    {
        private bool _showRaw;

        private static void DrawMirrorPlane(GraspLibrary library, GraspEntry entry)
        {
            if (entry.Frame != GraspFrame.Wrist) return;

            if (!entry.HasMirrorPlane)
            {
                EditorGUILayout.LabelField(
                    "Mirror plane not measured — mirrors about the PIVOT. Run Tools ▸ Grasp " +
                    "Kit ▸ Measure Mirror Planes with the tool's scene open.",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }

            EditorGUI.BeginChangeCheck();
            Vector3 normal = EditorGUILayout.Vector3Field(
                new GUIContent("Mirror normal",
                    "The normal of the tool's plane of symmetry, in the tool's space."),
                entry.MirrorNormal);
            Vector3 centre = EditorGUILayout.Vector3Field(
                new GUIContent("Mirror centre",
                    "A point on that plane, in the tool's space."),
                entry.MirrorCentre);

            if (!EditorGUI.EndChangeCheck()) return;

            Undo.RecordObject(library, "Set Mirror Plane");
            library.SetMirrorPlane(entry.Id, normal, centre);
        }

        public override void OnInspectorGUI()
        {
            var library = (GraspLibrary)target;

            EditorGUILayout.HelpBox(
                "Grasps are recorded in the headset: switch recording on, hold the tool in one " +
                "hand, place the other hand on it, press the record button on the hand holding " +
                "the tool. A hand with nothing recorded uses the other hand's grasp, mirrored.",
                MessageType.Info);

            EditorGUILayout.LabelField($"Grasps ({library.Entries.Count})", EditorStyles.boldLabel);

            GraspEntry remove = null;

            foreach (GraspEntry entry in library.Entries)
            {
                if (entry == null) continue;

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(entry.Id, EditorStyles.boldLabel,
                                                   GUILayout.MinWidth(120));
                        GUILayout.Label(entry.Hand.ToString(), GUILayout.Width(40));

                        if (GUILayout.Button("Remove", GUILayout.Width(64))) remove = entry;
                    }

                    bool fingers = entry.Shape != null && !entry.Shape.IsEmpty;
                    string what = entry.Frame == GraspFrame.GrabPoint
                        ? "placement only (imported, measured from the grab point)"
                        : fingers ? "placement and fingers" : "placement only";

                    EditorGUILayout.LabelField(what + "   ·   " + entry.RecordedUtc,
                                               EditorStyles.miniLabel);

                    if (!fingers) continue;

                    EditorGUI.BeginChangeCheck();
                    var free = (GraspFingers)EditorGUILayout.EnumFlagsField(
                        new GUIContent("Free fingers",
                            "Fingers that keep following the wearer while the tool is held."),
                        entry.FreeFingers);

                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(library, "Set Free Fingers");
                        library.SetFreeFingers(entry.Id, entry.Hand, free);
                    }

                    DrawMirrorPlane(library, entry);
                }
            }

            if (library.Entries.Count > 0)
                EditorGUILayout.HelpBox(
                    "The other hand uses a grasp MIRRORED about the tool's own plane of " +
                    "symmetry, measured from its mesh. If a mirrored grasp sits wrong, the " +
                    "plane is wrong for that tool: change its normal here, or record the " +
                    "second hand, which always wins.", MessageType.None);

            if (remove != null)
            {
                Undo.RecordObject(library, "Remove Grasp");
                library.Remove(remove.Id, remove.Hand);
            }

            if (library.Entries.Count == 0)
                EditorGUILayout.LabelField("Nothing recorded yet.", EditorStyles.miniLabel);
            else if (!library.CanMirrorWristGrasps)
                EditorGUILayout.HelpBox(
                    "This library does not know the rig's hand axes yet, so wrist grasps are " +
                    "not mirrored to the other hand. The first recording fills them in.",
                    MessageType.Warning);

            EditorGUILayout.Space();
            _showRaw = EditorGUILayout.Foldout(_showRaw, "Settings and raw data");
            if (_showRaw) DrawDefaultInspector();
        }
    }
}
