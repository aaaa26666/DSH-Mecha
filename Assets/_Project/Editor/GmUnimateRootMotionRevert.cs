using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DSH.Editor
{
    /// <summary>
    /// 把 UniMate 6 个 FBX 的 Root Transform 设置恢复为基线配置
    /// （与 Gm1AnimationPipelineTool.ConfigureUniMateAnimationsIfPresent 保持一致）。
    ///
    /// 背景：曾试过 lockRootHeightY=true + heightFromFeet=true 的"脚底推导根高度"方案，
    /// 实测反而使 boost/jump/fall 更差（boost 头顶从 6.55m 变到 3.96m 但最低点掉到 -2.84m）。
    /// 结论：UniMate 剪辑的质量问题不能靠导入开关解决，必须回退到基线。
    /// </summary>
    public static class GmUnimateRootMotionRevert
    {
        private const string UniMateDir = "Assets/_Project/Art/Animations/Common/UniMate";

        private static readonly string[] Files =
        {
            "act_common_idle.fbx",
            "act_common_walk.fbx",
            "act_common_run.fbx",
            "act_common_boost.fbx",
            "act_common_jump.fbx",
            "act_common_fall.fbx",
        };

        [MenuItem("DSH/美术/11. 恢复 UniMate 根位移基线设置", priority = 40)]
        public static void RunFromMenu() => Debug.Log(Apply());

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmUnimateRootMotionRevert.RunBatch</summary>
        public static void RunBatch() => Debug.Log(Apply());

        private static string Apply()
        {
            var sb = new StringBuilder();
            int changed = 0;
            foreach (string file in Files)
            {
                string path = UniMateDir + "/" + file;
                if (!File.Exists(path)) continue;
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;

                ModelImporterClipAnimation[] clips = importer.clipAnimations;
                if (clips == null || clips.Length == 0) continue;

                foreach (ModelImporterClipAnimation c in clips)
                {
                    c.lockRootRotation = true;
                    c.keepOriginalOrientation = true;
                    c.lockRootPositionXZ = true;
                    c.keepOriginalPositionXZ = true;
                    c.lockRootHeightY = false;
                    c.keepOriginalPositionY = true;
                    c.heightFromFeet = false;
                }
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
                changed++;
            }
            sb.AppendLine($"[DSH-REVERT] 已恢复 {changed} 个 UniMate FBX 的 Root Transform 基线设置（lockRootHeightY=false / keepOriginalPositionY=true / heightFromFeet=false）。");
            return sb.ToString();
        }
    }
}
