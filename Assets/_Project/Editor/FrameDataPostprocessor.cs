using System.IO;
using UnityEditor;
using UnityEngine;
using DSH.Presentation;
using DSH.Simulation;

namespace DSH.Editor
{
    public sealed class FrameDataPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] oldPaths)
        {
            foreach (string path in imported)
            {
                if (path.StartsWith("Assets/_Project/Data/framedata/", System.StringComparison.Ordinal) &&
                    path.EndsWith("/moves.csv", System.StringComparison.OrdinalIgnoreCase)) Import(path);
            }
        }

        internal static FrameDataAsset Import(string csvPath)
        {
            var parsed = MovesCsv.Parse(File.ReadAllText(csvPath));
            string output = Path.ChangeExtension(csvPath, ".asset");
            var asset = AssetDatabase.LoadAssetAtPath<FrameDataAsset>(output);
            if (!parsed.Ok)
            {
                foreach (var error in parsed.Errors) Debug.LogError(csvPath + ": " + error);
                return null;
            }
            if (asset == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(output) != null)
                {
                    Debug.LogError("Frame data output already occupied: " + output);
                    return null;
                }
                asset = ScriptableObject.CreateInstance<FrameDataAsset>();
                asset.SetImportedRows(parsed.Rows.ToArray());
                AssetDatabase.CreateAsset(asset, output);
            }
            else
            {
                asset.SetImportedRows(parsed.Rows.ToArray());
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            return asset;
        }
    }
}
