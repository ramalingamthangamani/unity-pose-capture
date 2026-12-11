using UnityEditor;
using UnityEngine;

namespace GraspKit.EditorTools
{
    /// <summary>
    /// Writes a library to disk the moment it changes.
    ///
    /// <b>Why it exists.</b> Grasps are recorded in Play mode. A change to an asset made there
    /// survives Stop in memory, and is only on DISK once the asset is marked dirty and saved —
    /// which nothing does by itself. Without this a take looks kept, and is gone after the next
    /// editor restart or version-control update.
    ///
    /// The runtime raises <see cref="GraspLibrary.Changed"/> and knows nothing of the editor;
    /// this is the editor's half of that seam.
    /// </summary>
    [InitializeOnLoad]
    public static class GraspLibraryAutosave
    {
        static GraspLibraryAutosave()
        {
            GraspLibrary.Changed -= Save;
            GraspLibrary.Changed += Save;
        }

        private static void Save(GraspLibrary library)
        {
            if (library == null) return;

            if (!EditorUtility.IsPersistent(library))
            {
                // A warning, not an error: this hook cannot tell a person recording into a
                // library they forgot to save from a test building one in memory.
                Debug.LogWarning($"[GraspKit] '{library.name}' is not an asset on disk, so " +
                                 "what was just recorded lives in memory only and will be lost. " +
                                 "Create one with Tools ▸ Grasp Kit ▸ Create Grasp Library.",
                                 library);
                return;
            }

            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }
    }
}
