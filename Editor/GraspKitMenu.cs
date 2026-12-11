using System.IO;
using UnityEditor;
using UnityEngine;

namespace GraspKit.EditorTools
{
    /// <summary>
    /// The kit's framework-free menu items: make a library, bring home grasps recorded on a
    /// headset, export the package. Anything that names a grab framework lives in that
    /// framework's adapter folder instead.
    /// </summary>
    public static class GraspKitMenu
    {
        public const string MenuRoot = "Tools/Grasp Kit/";
        public const string RuntimeAssembly = "GraspKit";
        public const string DefaultLibraryFolder = "Assets/ScriptableObjects/GraspKit";
        public const string DefaultLibraryPath = DefaultLibraryFolder + "/GraspLibrary.asset";

        /// <summary>
        /// The kit's root folder (works under both <c>Assets/</c> and UPM <c>Packages/</c>),
        /// found from its runtime assembly definition rather than hardcoded.
        /// </summary>
        public static string PackageFolder()
        {
            foreach (string guid in AssetDatabase.FindAssets(RuntimeAssembly + " t:AssemblyDefinitionAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) != RuntimeAssembly) continue;

                // <root>/Runtime/GraspKit.asmdef
                string runtime = Path.GetDirectoryName(path);
                return Path.GetDirectoryName(runtime)?.Replace('\\', '/');
            }

            return null;
        }

        // ── Library ─────────────────────────────────────────────────────────────

        [MenuItem(MenuRoot + "Create Grasp Library", false, 20)]
        private static void CreateLibraryMenuItem()
        {
            GraspLibrary library = FindOrCreateLibrary(out string note);
            if (library == null) return;

            Selection.activeObject = library;
            EditorGUIUtility.PingObject(library);
            Debug.Log($"[GraspKit] {note}", library);
        }

        /// <summary>
        /// The project's library: the only one if there is one, a new one at the default path if
        /// there is none, and a refusal if there are several — choosing between them is a
        /// decision about where grasps live, and a wrong guess splits a project's recordings
        /// across two assets.
        /// </summary>
        public static GraspLibrary FindOrCreateLibrary(out string note)
        {
            string[] guids = AssetDatabase.FindAssets("t:" + nameof(GraspLibrary));

            if (guids.Length == 1)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                note = $"Using the project's Grasp Library at '{path}'.";
                return AssetDatabase.LoadAssetAtPath<GraspLibrary>(path);
            }

            if (guids.Length > 1)
            {
                note = null;
                var paths = new string[guids.Length];
                for (int i = 0; i < guids.Length; i++)
                    paths[i] = AssetDatabase.GUIDToAssetPath(guids[i]);

                Debug.LogError("[GraspKit] This project has more than one Grasp Library, and " +
                               "which one is meant is not something to guess: " +
                               string.Join(" | ", paths) + ". Assign the library on the tools " +
                               "by hand, or remove the ones that are not wanted.");
                return null;
            }

            EnsureFolder(DefaultLibraryFolder);

            var created = ScriptableObject.CreateInstance<GraspLibrary>();
            AssetDatabase.CreateAsset(created, DefaultLibraryPath);
            AssetDatabase.SaveAssets();

            note = $"Created a Grasp Library at '{DefaultLibraryPath}'. It sits OUTSIDE the " +
                   "package folder on purpose: exporting the kit must not carry one project's " +
                   "grasps into the next.";
            return created;
        }

        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);

            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // ── Bringing takes home from a build ────────────────────────────────────

        [MenuItem(MenuRoot + "Import Grasps Recorded On A Headset…", false, 21)]
        private static void ImportRecorded()
        {
            GraspLibrary library = Selection.activeObject as GraspLibrary;
            if (library == null) library = FindOrCreateLibrary(out _);
            if (library == null) return;

            string file = EditorUtility.OpenFilePanel(
                $"Grasps to merge into '{library.name}'", Application.persistentDataPath, "json");
            if (string.IsNullOrEmpty(file)) return;

            Undo.RecordObject(library, "Import Grasps");
            int merged = library.MergeJson(File.ReadAllText(file));

            if (merged < 0)
            {
                Debug.LogError($"[GraspKit] '{file}' is not a grasp file this kit wrote. " +
                               "Nothing was imported.", library);
                return;
            }

            Debug.Log($"[GraspKit] Merged {merged} grasp(s) from '{file}' into " +
                      $"'{AssetDatabase.GetAssetPath(library)}'. Each replaced the entry for " +
                      "its own tool and hand and touched nothing else.", library);
        }

        // ── Mirror planes ───────────────────────────────────────────────────────

        /// <summary>
        /// Measure the plane of symmetry of every tool in the open scenes that has a grasp,
        /// and store it on the grasp. A take does this by itself; this is for grasps that
        /// were recorded before planes were measured, or imported, or whose tool's model has
        /// since been swapped.
        /// </summary>
        [MenuItem(MenuRoot + "Measure Mirror Planes From Open Scenes", false, 22)]
        public static void MeasureMirrorPlanes()
        {
            var done = new System.Collections.Generic.HashSet<string>();
            var report = new System.Text.StringBuilder();
            int measured = 0, failed = 0, asymmetric = 0;

            foreach (GraspTool tool in Object.FindObjectsByType<GraspTool>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (tool == null || tool.Library == null) continue;
                if (!done.Add(tool.Library.GetInstanceID() + "/" + tool.Id)) continue;

                bool has = tool.Library.Find(tool.Id, GraspHand.Left) != null ||
                           tool.Library.Find(tool.Id, GraspHand.Right) != null;
                if (!has) continue;

                if (!tool.TryMeasureMirrorPlane(out GraspTool.MirrorPlaneMeasurement plane))
                {
                    failed++;
                    report.Append($" | {tool.Id}: NO MESH to measure");
                    continue;
                }

                Undo.RecordObject(tool.Library, "Measure Mirror Planes");
                if (!tool.Library.SetMirrorPlane(tool.Id, plane.Normal, plane.Centre)) continue;

                measured++;
                if (!plane.IsSymmetric) asymmetric++;
                report.Append($" | {tool.Id}: {plane.Describe()}, normal {plane.Normal:F2}, " +
                              $"centre {plane.Centre:F3} m " +
                              $"({plane.Centre.magnitude * 100f:F0} cm from the pivot)" +
                              (plane.IsSymmetric ? string.Empty : " ⚠ NOT SYMMETRIC — record " +
                                                                  "both hands"));
            }

            Debug.Log($"[GraspKit] Measured {measured} mirror plane(s), {failed} failed, " +
                      $"{asymmetric} tool(s) with no true plane of symmetry" + report);
        }

        // ── Export ──────────────────────────────────────────────────────────────

        [MenuItem(MenuRoot + "Export Package…", false, 40)]
        private static void ExportPackage()
        {
            string folder = PackageFolder();
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
            {
                Debug.LogError("[GraspKit] Could not find the kit's own folder (no assembly " +
                               $"definition named '{RuntimeAssembly}'), so there is nothing to export.");
                return;
            }

            string file = EditorUtility.SaveFilePanel("Export Grasp Kit", "", "GraspKit",
                                                      "unitypackage");
            if (string.IsNullOrEmpty(file)) return;

            // ⚠ Recurse, and NOT IncludeDependencies: dependencies would drag the grab
            // framework's whole SDK into the package through the adapter's references.
            AssetDatabase.ExportPackage(folder, file, ExportPackageOptions.Recurse);

            Debug.Log($"[GraspKit] Exported '{folder}' to '{file}', without " +
                      "dependencies. The library asset is not in it — that is this project's " +
                      "data.");
            EditorUtility.RevealInFinder(file);
        }
    }
}
