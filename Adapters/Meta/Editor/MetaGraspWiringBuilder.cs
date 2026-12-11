using System.Collections.Generic;
using System.Linq;
using System.Text;
using GraspKit.EditorTools;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GraspKit.Adapters.Meta.EditorTools
{
    /// <summary>
    /// Puts the kit on every grabbable in the open scenes, takes it off again, and says what it
    /// found — so a project's instruments are wired in one click rather than fifty.
    ///
    /// <b>WIRING CHANGES NOTHING ABOUT HOW A TOOL IS HELD</b> until a grasp is recorded for it:
    /// an unrecorded tool is handed to the SDK's own free transformer.
    ///
    /// <b>⚠ BOTH TRANSFORMER SLOTS ARE FILLED, AND THE SECOND IS NOT DECORATION.</b>
    /// <c>Grabbable.Start</c> creates its default transformers only while BOTH slots are empty.
    /// With the one-grab slot alone filled, a two-handed grab has no transformer and the tool
    /// freezes in mid-air while still held, silently.
    ///
    /// <b>⚠ A TOOL WITH AUTHORED HAND GRAB POSES IS REFUSED.</b> The SDK already owns how that
    /// tool sits in the hand, and a recorded grasp would be a second owner of the same thing.
    ///
    /// Every report is one line, joined with " | ", so it survives a console reader that keeps
    /// only the first line of a message.
    /// </summary>
    public static class MetaGraspWiringBuilder
    {
        private const string Tag = "[GraspKit]";
        private const string Root = GraspKitMenu.MenuRoot + "Meta/";

        private const string OneGrab = "_oneGrabTransformer";
        private const string TwoGrab = "_twoGrabTransformer";

        // ── Report ──────────────────────────────────────────────────────────────

        [MenuItem(Root + "Report Scene Grasp Wiring", false, 0)]
        public static void Report()
        {
            List<Site> sites = Scan();

            int wired = sites.Count(s => s.Wired);
            int refused = sites.Count(s => s.Refusal != null);
            int inactive = sites.Count(s => s.Wired && !s.Go.activeInHierarchy);
            int ids = sites.Where(s => s.Wired).Select(s => s.Id).Distinct().Count();

            var line = new StringBuilder();
            line.Append($"{Tag} Grasp wiring in {DescribeScenes()}: {sites.Count} grabbable(s), ");
            line.Append($"{wired} wired across {ids} tool id(s), ");
            line.Append($"{sites.Count - wired - refused} not wired, {refused} refused");

            if (inactive > 0)
                line.Append($" | {inactive} wired tool(s) are INACTIVE in the hierarchy and do " +
                            "nothing until switched on");

            foreach (Site s in sites.Where(s => s.Refusal != null))
                line.Append($" | REFUSED {s.Path}: {s.Refusal}");

            foreach (Site s in sites.Where(s => s.Wired && s.TwoGrabMissing))
                line.Append($" | ⚠ {s.Path}: Two Grab Transformer is EMPTY — a two-handed grab " +
                            "will freeze it. Run Wire again");

            Debug.Log(line.ToString());
        }

        // ── Wire ────────────────────────────────────────────────────────────────

        [MenuItem(Root + "Wire Scene Grabbables", false, 1)]
        public static void Wire()
        {
            if (RefusedInPlayMode("wire")) return;

            List<Site> sites = Scan();
            if (sites.Count == 0)
            {
                Debug.LogWarning($"{Tag} No Grabbable in {DescribeScenes()} — nothing to wire. " +
                                 "Open the scene that holds the instruments first.");
                return;
            }

            GraspLibrary library = GraspKitMenu.FindOrCreateLibrary(out string libraryNote);
            if (library == null) return;

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Wire Grasp Kit (Meta)");

            var touched = new HashSet<Scene>();
            int wired = 0, already = 0, refused = 0;

            foreach (Site s in sites)
            {
                if (s.Refusal != null) { refused++; continue; }

                if (s.Wired && !s.TwoGrabMissing) already++; else wired++;

                WireOne(s, library);
                touched.Add(s.Go.scene);
            }

            Undo.CollapseUndoOperations(group);
            foreach (Scene scene in touched)
                if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log($"{Tag} Wired {DescribeScenes()}: {wired} wired, {already} already so, " +
                      $"{refused} refused, of {sites.Count} grabbable(s) | {libraryNote} | " +
                      "Nothing about how a tool is held changes until a grasp is recorded " +
                      "for it | SAVE THE SCENE" +
                      string.Concat(sites.Where(s => s.Refusal != null)
                                         .Select(s => $" | REFUSED {s.Path}: {s.Refusal}")));
        }

        private static void WireOne(Site s, GraspLibrary library)
        {
            // The tool first: adding the transformer would bring one anyway, and this way the
            // library is on it before anything looks.
            GraspTool tool = Ensure<GraspTool>(s.Go);
            var tso = new SerializedObject(tool);

            // The library is a choice, so it is filled in and never overwritten.
            SerializedProperty lib = Verified(tso, "_library");
            if (lib != null && lib.objectReferenceValue == null) lib.objectReferenceValue = library;

            // The target is a FACT about what the grab moves, so it is asserted.
            SerializedProperty target = Verified(tso, "_target");
            if (target != null) target.objectReferenceValue = s.GrabMoves;

            // The id and the mirror switch are places a person types a decision. Never written.
            tso.ApplyModifiedProperties();

            MetaGraspTransformer transformer = Ensure<MetaGraspTransformer>(s.Go);
            GrabFreeTransformer free = Ensure<GrabFreeTransformer>(s.Go);

            var gso = new SerializedObject(s.Grab);
            SerializedProperty one = Verified(gso, OneGrab);
            SerializedProperty two = Verified(gso, TwoGrab);

            if (one != null) one.objectReferenceValue = transformer;
            if (two != null && two.objectReferenceValue == null) two.objectReferenceValue = free;

            gso.ApplyModifiedProperties();
        }

        // ── Unwire ──────────────────────────────────────────────────────────────

        [MenuItem(Root + "Unwire Scene Grabbables", false, 20)]
        public static void Unwire()
        {
            if (RefusedInPlayMode("unwire")) return;

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Unwire Grasp Kit (Meta)");

            var touched = new HashSet<Scene>();
            int removed = 0;

            foreach (Site s in Scan().Where(s => s.Wired))
            {
                var gso = new SerializedObject(s.Grab);
                SerializedProperty one = Verified(gso, OneGrab);
                SerializedProperty two = Verified(gso, TwoGrab);

                // Both slots emptied together, so the Grabbable makes its own defaults again.
                Object free = two != null ? two.objectReferenceValue : null;
                if (one != null) one.objectReferenceValue = null;
                if (two != null && free is GrabFreeTransformer) two.objectReferenceValue = null;
                gso.ApplyModifiedProperties();

                foreach (MetaGraspTransformer t in s.Go.GetComponents<MetaGraspTransformer>())
                    Undo.DestroyObjectImmediate(t);
                foreach (GraspTool t in s.Go.GetComponents<GraspTool>())
                    Undo.DestroyObjectImmediate(t);
                if (free is GrabFreeTransformer component && component != null)
                    Undo.DestroyObjectImmediate(component);

                removed++;
                touched.Add(s.Go.scene);
            }

            Undo.CollapseUndoOperations(group);
            foreach (Scene scene in touched)
                if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log($"{Tag} Unwired {removed} grabbable(s) in {DescribeScenes()}. The library " +
                      "asset and everything recorded in it are untouched | SAVE THE SCENE");
        }

        // ── Recorder ────────────────────────────────────────────────────────────

        [MenuItem(Root + "Add Recorder To Scene", false, 40)]
        public static void AddRecorder()
        {
            if (RefusedInPlayMode("add a recorder")) return;

            GraspRecorder existing = Object.FindFirstObjectByType<GraspRecorder>(
                FindObjectsInactive.Include);

            if (existing != null)
            {
                Ensure<MetaGraspRig>(existing.gameObject);
                Selection.activeGameObject = existing.gameObject;
                Debug.Log($"{Tag} '{existing.name}' already carries the recorder. Made sure " +
                          "its Meta rig adapter is beside it.", existing);
                return;
            }

            GameObject go = BuildRecorder("Grasp Recorder");
            Undo.RegisterCreatedObjectUndo(go, "Add Grasp Recorder");
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;

            Debug.Log($"{Tag} Added '{go.name}' to '{go.scene.name}'. It records in the editor " +
                      "and in development builds, survives scene loads, and does nothing until " +
                      "both thumbsticks are clicked in together | SAVE THE SCENE", go);
        }

        /// <summary>
        /// A recorder with its Meta rig adapter, as a root object. Public so a project that
        /// builds its scenes from code can put one where it wants it.
        /// </summary>
        public static GameObject BuildRecorder(string name)
        {
            var go = new GameObject(name);
            go.AddComponent<GraspRecorder>();
            go.AddComponent<MetaGraspRig>();
            return go;
        }

        // ── Replacing GrabPoseKit ───────────────────────────────────────────────

        private const string OldBinding = "GrabPoseKit.GrabPoseBinding";
        private const string OldNamespace = "GrabPoseKit";
        private const string OldLibrary = "GrabPoseKit.GrabPoseLibrary";

        /// <summary>
        /// Move a scene from GrabPoseKit to this kit: every binding becomes a Grasp Tool with
        /// the same id, the old components come off, and the tools are wired.
        ///
        /// The old types are reached BY NAME, so this compiles and runs whether or not the old
        /// package is still in the project.
        /// </summary>
        [MenuItem(Root + "Replace GrabPoseKit Wiring In Open Scenes", false, 60)]
        public static void ReplaceGrabPoseKit()
        {
            if (RefusedInPlayMode("replace GrabPoseKit")) return;

            GraspLibrary library = GraspKitMenu.FindOrCreateLibrary(out string libraryNote);
            if (library == null) return;

            int imported = ImportOldLibraries(library, out string importNote);

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Replace GrabPoseKit With Grasp Kit");

            var touched = new HashSet<Scene>();
            int converted = 0, explicitIds = 0, strays = 0;

            foreach (MonoBehaviour old in AllBehaviours().Where(b => FullName(b) == OldBinding))
            {
                GameObject go = old.gameObject;
                var oso = new SerializedObject(old);

                string id = oso.FindProperty("_id")?.stringValue;
                SerializedProperty mirror = oso.FindProperty("_mirrorFromOtherHand");

                GraspTool tool = Ensure<GraspTool>(go);
                var tso = new SerializedObject(tool);

                if (!string.IsNullOrWhiteSpace(id))
                {
                    tso.FindProperty("_id").stringValue = id;
                    explicitIds++;
                }

                if (mirror != null)
                    tso.FindProperty("_mirrorFromOtherHand").boolValue = mirror.boolValue;

                tso.FindProperty("_library").objectReferenceValue = library;
                tso.ApplyModifiedProperties();

                converted++;
                touched.Add(go.scene);
            }

            // Everything the old package put in the scene, tools and authoring rigs alike. The
            // transformers go before the bindings they require.
            List<MonoBehaviour> leftovers = AllBehaviours()
                .Where(b => Namespace(b).StartsWith(OldNamespace))
                .OrderBy(b => FullName(b) == OldBinding ? 1 : 0)
                .ToList();

            var emptied = new HashSet<GameObject>();
            foreach (MonoBehaviour old in leftovers)
            {
                if (old == null) continue;

                GameObject go = old.gameObject;
                touched.Add(go.scene);

                bool authoringOnly = go.GetComponent<Grabbable>() == null &&
                                     go.GetComponent<GraspTool>() == null;

                Undo.DestroyObjectImmediate(old);
                if (authoringOnly) emptied.Add(go);
            }

            // Only an object that carried the old kit, and is now left with nothing but its
            // transform and no children, was the old kit's own. Leaves first, then whatever
            // that empties — an object with anything else on or under it is never removed.
            bool removedAny;
            do
            {
                removedAny = false;

                foreach (GameObject go in emptied.ToList())
                {
                    if (go == null) { emptied.Remove(go); continue; }
                    if (go.GetComponents<Component>().Length > 1) continue;
                    if (go.transform.childCount > 0) continue;

                    emptied.Remove(go);
                    Undo.DestroyObjectImmediate(go);
                    strays++;
                    removedAny = true;
                }
            }
            while (removedAny);

            int wired = 0, refused = 0;
            foreach (Site s in Scan())
            {
                if (s.Refusal != null) { refused++; continue; }
                if (s.Go.GetComponent<GraspTool>() == null) continue;

                WireOne(s, library);
                wired++;
                touched.Add(s.Go.scene);
            }

            Undo.CollapseUndoOperations(group);
            foreach (Scene scene in touched)
                if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log($"{Tag} Replaced GrabPoseKit in {DescribeScenes()}: {converted} " +
                      $"binding(s) became Grasp Tools ({explicitIds} carried an explicit id " +
                      $"across), {leftovers.Count} old component(s) removed, {strays} authoring " +
                      $"object(s) removed, {wired} tool(s) wired, {refused} refused | " +
                      $"{importNote} ({imported} grasp(s)) | {libraryNote} | SAVE THE SCENE");
        }

        /// <summary>
        /// Bring the old libraries' recordings across. They were measured from the grab point,
        /// not the wrist, and carry no fingers — and they are imported as exactly that, so each
        /// tool is held as it was until it is recorded again.
        /// </summary>
        private static int ImportOldLibraries(GraspLibrary into, out string note)
        {
            int imported = 0;
            var from = new List<string>();

            foreach (string guid in AssetDatabase.FindAssets("t:ScriptableObject"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (asset == null || asset.GetType().FullName != OldLibrary) continue;

                var so = new SerializedObject(asset);
                SerializedProperty entries = so.FindProperty("_entries");
                SerializedProperty axis = so.FindProperty("_mirrorAxis");
                if (entries == null) continue;

                if (axis != null) into.GrabPointMirrorAxis = (GraspMirrorAxis)axis.enumValueIndex;

                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty e = entries.GetArrayElementAtIndex(i);
                    string id = e.FindPropertyRelative("Id")?.stringValue;
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    var hand = (GraspHand)e.FindPropertyRelative("Hand").enumValueIndex;

                    // A grasp recorded with this kit is never overwritten by an old one.
                    GraspEntry existing = into.Find(id, hand);
                    if (existing != null && existing.Frame == GraspFrame.Wrist) continue;

                    var local = new Pose(
                        e.FindPropertyRelative("Position").vector3Value,
                        e.FindPropertyRelative("Rotation").quaternionValue);

                    if (into.Record(id, hand, GraspFrame.GrabPoint, local, null)) imported++;
                }

                from.Add(path);
            }

            note = from.Count == 0
                ? "No GrabPoseKit library found to import"
                : "Imported from " + string.Join(", ", from) +
                  " as placement-only grasps measured from the grab point";

            return imported;
        }

        // ── Scanning ────────────────────────────────────────────────────────────

        private sealed class Site
        {
            public Grabbable Grab;
            public GameObject Go;
            public string Path;
            public string Id;
            public Transform GrabMoves;
            public bool Wired;
            public bool TwoGrabMissing;
            public string Refusal;
        }

        private static List<Site> Scan()
        {
            Dictionary<Grabbable, int> authored = IndexAuthoredHandGrabPoses();
            var sites = new List<Site>();

            foreach (Grabbable grab in Object.FindObjectsByType<Grabbable>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (grab == null || !grab.gameObject.scene.IsValid()) continue;
                if (EditorSceneManager.IsPreviewSceneObject(grab.gameObject)) continue;

                var so = new SerializedObject(grab);
                Object one = so.FindProperty(OneGrab)?.objectReferenceValue;
                Object two = so.FindProperty(TwoGrab)?.objectReferenceValue;
                Object moves = so.FindProperty("_targetTransform")?.objectReferenceValue;

                GraspTool tool = grab.GetComponent<GraspTool>();

                var site = new Site
                {
                    Grab = grab,
                    Go = grab.gameObject,
                    Path = HierarchyPath(grab.gameObject),
                    Id = tool != null ? tool.Id : GraspMath.DeriveId(grab.name),
                    GrabMoves = moves as Transform,
                    Wired = one is MetaGraspTransformer,
                    TwoGrabMissing = two == null,
                };

                // The tool's own transform is what both sides fall back to, so it is left null.
                if (site.GrabMoves == grab.transform) site.GrabMoves = null;

                authored.TryGetValue(grab, out int poses);
                if (poses > 0)
                    site.Refusal = $"its HandGrabInteractable carries {poses} authored hand " +
                                   "grab pose(s), so the SDK already owns how it sits in the " +
                                   "hand. Clear them, or leave the tool to the SDK";
                else if (one != null && !(one is MetaGraspTransformer) &&
                         !Namespace(one as MonoBehaviour).StartsWith(OldNamespace))
                    site.Refusal = $"its One Grab Transformer is a '{one.GetType().Name}', " +
                                   "which somebody chose. Replacing it would change how the " +
                                   "tool moves in the hand";

                sites.Add(site);
            }

            return sites.OrderBy(s => s.Path, System.StringComparer.Ordinal).ToList();
        }

        private static Dictionary<Grabbable, int> IndexAuthoredHandGrabPoses()
        {
            var byGrabbable = new Dictionary<Grabbable, int>();

            foreach (HandGrabInteractable hgi in Object.FindObjectsByType<HandGrabInteractable>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (hgi == null) continue;

                var so = new SerializedObject(hgi);
                var owner = so.FindProperty("_pointableElement")?.objectReferenceValue as Grabbable;
                if (owner == null) continue;

                int count = hgi.HandGrabPoses != null ? hgi.HandGrabPoses.Count : 0;
                byGrabbable.TryGetValue(owner, out int running);
                byGrabbable[owner] = running + count;
            }

            return byGrabbable;
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private static IEnumerable<MonoBehaviour> AllBehaviours()
        {
            return Object.FindObjectsByType<MonoBehaviour>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(b => b != null && b.gameObject.scene.IsValid() &&
                            !EditorSceneManager.IsPreviewSceneObject(b.gameObject));
        }

        private static string FullName(MonoBehaviour b)
            => b != null ? b.GetType().FullName ?? string.Empty : string.Empty;

        private static string Namespace(MonoBehaviour b)
            => b != null ? b.GetType().Namespace ?? string.Empty : string.Empty;

        private static T Ensure<T>(GameObject go) where T : Component
        {
            T component = go.GetComponent<T>();
            return component != null ? component : Undo.AddComponent<T>(go);
        }

        /// <summary>A wrong field name must fail LOUDLY, not wire nothing in silence: these are
        /// private fields of classes this builder does not own.</summary>
        private static SerializedProperty Verified(SerializedObject so, string name)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null)
                Debug.LogError($"{Tag} '{so.targetObject.GetType().Name}' has no serialized " +
                               $"property '{name}' — this builder is out of date with the " +
                               "class.", so.targetObject);
            return p;
        }

        private static bool RefusedInPlayMode(string verb)
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode) return false;

            Debug.LogWarning($"{Tag} Will not {verb} in Play mode: scene edits made while " +
                             "playing are discarded on exit. Stop, then run it again.");
            return true;
        }

        private static string DescribeScenes()
        {
            var names = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded)
                    names.Add(string.IsNullOrEmpty(scene.name) ? "<untitled>" : scene.name);
            }

            return names.Count == 0 ? "no loaded scene" : string.Join(" + ", names);
        }

        private static string HierarchyPath(GameObject go)
        {
            string path = go.name;
            for (Transform p = go.transform.parent; p != null; p = p.parent)
                path = p.name + "/" + path;
            return path;
        }
    }
}
