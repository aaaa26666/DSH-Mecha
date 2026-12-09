using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DSH.Editor
{
    /// <summary>
    /// UniMate 剪辑姿态体检闸门（GM-2 / GM-7 的自动化前置）。
    ///
    /// 背景：UniMate 生成的 6 条动作里有相当一部分是"蹲着 / 缩着"的坏姿态，
    ///   实测 act_common_idle 在 Hibiki 骨架上头顶只有 0.74m（绑定姿态 1.417m），
    ///   在它自己的骨架上髋高/头顶比也只有 0.51（正常站立约 0.68）。
    ///   这类剪辑一旦进状态机，角色一进 idle 就半蹲 —— 光看曲线看不出来，必须量姿态。
    ///
    /// 判据只用"与自己骨架的绑定姿态相比"的相对量，不引入外部魔法数字：
    ///   - 站立类（idle/walk/run）：头顶必须达到绑定姿态的 90%，且不得高过 115%
    ///   - 空中类（jump/fall/boost）：只要求不得下陷到 60% 以下（这几种本来就会离地）
    ///
    /// 只读，不改资产；拒绝理由返回给调用方打日志。
    /// </summary>
    public static class UniMatePoseGate
    {
        private const int Steps = 24;

        /// <summary>返回 null 表示通过；返回字符串表示拒绝理由。</summary>
        public static string ShouldReject(string slotName, AnimationClip clip)
        {
            string fbxPath = AssetDatabase.GetAssetPath(clip);
            Avatar ownAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(fbxPath);
            if (ownAvatar == null || !ownAvatar.isValid || !ownAvatar.isHuman)
                return "自有 Humanoid Avatar 无效（无法按比例重定向）";

            // 关键：判据必须在「它真正会被播放的骨架」上取。
            // UniMate 自有骨架的绑定头高只有 0.6m，按那个骨架算 idle 是"通过"的，
            // 但实际是接到 chr_hibiki（绑定头高 1.417m）上播，所以必须在 Hibiki 上量。
            GameObject hibikiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab");
            if (hibikiPrefab == null) return "Hibiki Prefab 缺失，无法按目标骨架体检";

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(hibikiPrefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null || anim.avatar == null || !anim.avatar.isValid)
                    return "Hibiki Animator/Avatar 无效";

                anim.runtimeAnimatorController = null;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (hips == null || head == null) return "骨骼未映射（Hips/Head 缺失）";

                anim.Rebind();
                float bindHead = head.position.y;
                float bindHips = hips.position.y;
                if (bindHead <= 0.01f || bindHips <= 0.01f) return "绑定姿态异常（头顶或髋高接近 0）";

                float maxHead = float.MinValue;
                float minHead = float.MaxValue;
                float maxHips = float.MinValue;
                float minTorso = float.MaxValue;

                for (int i = 0; i <= Steps; i++)
                {
                    Sample(anim, clip, clip.length * i / Steps);
                    float h = head.position.y;
                    float hp = hips.position.y;
                    if (h > maxHead) maxHead = h;
                    if (h < minHead) minHead = h;
                    if (hp > maxHips) maxHips = hp;

                    // 躯干长度（头顶 - 髋部）不受腿/手臂姿势影响，是判断"人是否被压扁/蹲缩"的稳定度量
                    float torso = h - hp;
                    if (torso < minTorso) minTorso = torso;
                }

                float bindTorso = bindHead - bindHips;
                float standRatio = maxHead / bindHead;
                bool isAirborne = slotName == "act_common_jump" || slotName == "act_common_fall" || slotName == "act_common_boost"
                                  || slotName == "act_common_land" || slotName == "act_common_getup";

                // 判据一（全类型）：躯干不得被压扁。蹲/坐/缩这类坏姿态的共同特征就是躯干长度骤降。
                // 实测坏 idle 躯干 0.34m / 绑定 0.44m = 78%，坏 fall 躯干 0.21m = 48%。
                if (minTorso < bindTorso * 0.80f)
                    return $"躯干被压扁（最短 {minTorso:F2}m / 目标骨架绑定 {bindTorso:F2}m = {minTorso / bindTorso:P0}，下限 80%）";

                if (isAirborne)
                {
                    if (standRatio < 0.60f)
                        return $"最高头顶仅为目标骨架绑定姿态的 {standRatio:P0}（空中类下限 60%）";
                    if (standRatio > 2.50f)
                        return $"最高头顶达目标骨架绑定姿态的 {standRatio:P0}（空中类上限 250%，位移失真）";

                    // 判据三（空中类）：整段不能沉到地面以下。起跳/离地高度由模拟层驱动，
                    // 剪辑只负责姿态；头顶低于绑定髋高的 50% 说明位移曲线失真。
                    if (minHead < bindHips * 0.50f)
                        return $"整段下沉（最低头顶 {minHead:F2}m < 绑定髋高 50% 的 {bindHips * 0.50f:F2}m，位移失真）";

                    return null;
                }

                if (standRatio < 0.90f)
                    return $"最高头顶仅为目标骨架绑定姿态的 {standRatio:P0}（站立类下限 90%，头顶仅 {maxHead:F2}m / 绑定 {bindHead:F2}m）";
                if (standRatio > 1.15f)
                    return $"最高头顶超出目标骨架绑定姿态 {standRatio:P0}（站立类上限 115%，整体悬空）";

                return null;
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_PoseGate");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Anim", anim);
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetApplyPlayableIK(false);
                playable.SetApplyFootIK(false);
                playable.SetTime(timeSeconds);
                output.SetSourcePlayable(playable);
                graph.Evaluate(0f);
            }
            finally { if (graph.IsValid()) graph.Destroy(); }
        }

        [MenuItem("DSH/美术/14. UniMate 剪辑姿态体检", priority = 43)]
        public static void RunFromMenu() => Debug.Log(RunReport());

        /// <summary>批处理入口：-executeMethod DSH.Editor.UniMatePoseGate.RunBatch</summary>
        public static void RunBatch() => Debug.Log(RunReport());

        private static string RunReport()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("[DSH-GATE] UniMate 剪辑姿态体检");

            string dir = "Assets/_Project/Art/Animations/Common/UniMate";
            var slots = new (string slot, string file)[]
            {
                ("act_common_idle",  "act_common_idle.fbx"),
                ("act_common_walk",  "act_common_walk.fbx"),
                ("act_common_run",   "act_common_run.fbx"),
                ("act_common_boost", "act_common_boost.fbx"),
                ("act_common_jump",  "act_common_jump.fbx"),
                ("act_common_fall",  "act_common_fall.fbx"),
            };

            foreach (var (slot, file) in slots)
            {
                string path = dir + "/" + file;
                if (!System.IO.File.Exists(path)) { sb.AppendLine($"  {slot,-20} 文件缺失"); continue; }

                AnimationClip clip = null;
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (obj is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }

                if (clip == null) { sb.AppendLine($"  {slot,-20} 无剪辑"); continue; }

                string reject = ShouldReject(slot, clip);
                sb.AppendLine($"  {slot,-20} {(reject == null ? "✅ 通过" : "❌ " + reject)}");
            }

            return sb.ToString();
        }
    }
}
