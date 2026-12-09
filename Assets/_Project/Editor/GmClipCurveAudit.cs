using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DSH.Editor
{
    /// <summary>
    /// 剪辑位移曲线原始审计：直接读 AnimationClip 的绑定曲线，不经过任何重定向。
    ///
    /// 目的：判断"髋部高度不动"到底是
    ///   A. 文件里根本没有 Y 位移曲线（素材没做位移）
    ///   B. 有 Y 曲线，但被导入设置吞掉（Root Transform 配置问题）
    ///   C. 有 Y 曲线且导入正常，是 Humanoid 重定向没把它接到 body transform
    /// 这三种的修法完全不同，必须先看曲线。
    ///
    /// 只读。
    /// </summary>
    public static class GmClipCurveAudit
    {
        private const string AnimFbxPath = "Assets/_Project/Art/Animations/Common/anim_common_locomotion.fbx";
        private const string UniMateDir = "Assets/_Project/Art/Animations/Common/UniMate";

        [MenuItem("DSH/美术/13. 审计剪辑位移曲线", priority = 42)]
        public static void RunFromMenu() => Debug.Log(Build());

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmClipCurveAudit.RunBatch</summary>
        public static void RunBatch() => Debug.Log(Build());

        private static string Build()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-CURVE] 剪辑位移曲线原始审计");

            sb.AppendLine();
            sb.AppendLine("  ═══ anim_common_locomotion.fbx ═══");
            foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(AnimFbxPath))
            {
                if (!(obj is AnimationClip clip) || clip.name.StartsWith("__preview__")) continue;
                DumpClip(clip, sb);
            }

            foreach (string file in new[] { "act_common_idle.fbx", "act_common_down.fbx", "act_common_jump.fbx", "act_common_boost.fbx" })
            {
                string path = UniMateDir + "/" + file;
                if (!System.IO.File.Exists(path)) continue;
                sb.AppendLine();
                sb.AppendLine($"  ═══ {file} ═══");
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(obj is AnimationClip clip) || clip.name.StartsWith("__preview__")) continue;
                    DumpClip(clip, sb);
                }
            }

            return sb.ToString();
        }

        private static void DumpClip(AnimationClip clip, StringBuilder sb)
        {
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            sb.AppendLine($"    ── {clip.name}  时长 {clip.length:F2}s  绑定数 {bindings.Length} ──");

            // Humanoid 剪辑存的是肌肉曲线（path 为空，属性名如 RootT.y / LeftArm.z），
            // 不是 m_LocalPosition。查位移必须看 RootT.*（根位移）与 RootQ.*（根朝向）。
            bool anyRootT = false;
            foreach (EditorCurveBinding b in bindings)
            {
                if (!b.propertyName.StartsWith("RootT.") && !b.propertyName.StartsWith("RootQ.")) continue;
                anyRootT = true;

                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null || curve.length == 0) continue;

                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < curve.length; i++)
                {
                    float v = curve.keys[i].value;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
                sb.AppendLine($"       {b.propertyName,-12} {min,9:F4} ~ {max,9:F4}   幅度 {max - min:F4}   关键帧 {curve.length}");
            }

            if (!anyRootT)
                sb.AppendLine("       ⚠ 无 RootT/RootQ 曲线 —— 该剪辑完全不驱动根节点位移与朝向");

            // 统计各类肌肉曲线数量，确认确实是 Humanoid 肌肉空间
            var kinds = new Dictionary<string, int>();
            foreach (EditorCurveBinding b in bindings)
            {
                string key = b.propertyName.StartsWith("RootT.") ? "RootT"
                           : b.propertyName.StartsWith("RootQ.") ? "RootQ"
                           : b.propertyName.StartsWith("m_") ? "m_*（Transform 直接曲线）"
                           : "肌肉曲线";
                if (!kinds.ContainsKey(key)) kinds[key] = 0;
                kinds[key]++;
            }
            var parts = new List<string>();
            foreach (var kv in kinds) parts.Add($"{kv.Key}={kv.Value}");
            sb.AppendLine($"       曲线类型分布：{string.Join("  ", parts)}");
        }
    }
}
