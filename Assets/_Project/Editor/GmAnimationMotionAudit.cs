using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using DSH.Presentation;

namespace DSH.Editor
{
    /// <summary>
    /// 状态机动画动作幅度审计（GM-2 前置）。
    ///
    /// 目的：区分三种"动画看着不对"的成因，不让它们混在一起猜：
    ///   A. 剪辑本身是静止姿态（几乎没有骨骼运动）→ 素材没做出来，改参数救不了
    ///   B. 剪辑有动作但根节点高度错误（整体下沉/悬空）→ 导入设置问题
    ///   C. 剪辑有动作且高度正确，只是姿态不理想 → 美术问题
    ///
    /// 输出：每条剪辑 60 采样点上的 headY/hipsY/feetY 极值 + 关键骨骼累计角位移 + 位移幅度。
    /// 只读，不改资产。
    /// </summary>
    public static class GmAnimationMotionAudit
    {
        private const int Steps = 60;

        private static readonly string[] Slots =
        {
            FighterAnimatorBridge.ClipIdle,
            FighterAnimatorBridge.ClipWalk,
            FighterAnimatorBridge.ClipRun,
            FighterAnimatorBridge.ClipBoost,
            FighterAnimatorBridge.ClipStep,
            FighterAnimatorBridge.ClipJump,
            FighterAnimatorBridge.ClipFall,
            FighterAnimatorBridge.ClipLand,
            FighterAnimatorBridge.ClipHit,
            FighterAnimatorBridge.ClipHitstun,
            FighterAnimatorBridge.ClipDown,
            FighterAnimatorBridge.ClipGetUp,
            FighterAnimatorBridge.ClipGuard,
            FighterAnimatorBridge.ClipAwaken,
            FighterAnimatorBridge.ClipShoot,
            FighterAnimatorBridge.ClipSlash,
        };

        private static readonly HumanBodyBones[] TrackedBones =
        {
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.Spine,
            HumanBodyBones.Head,
        };

        [MenuItem("DSH/美术/9. 审计状态机动画动作幅度", priority = 38)]
        public static void RunFromMenu() => Debug.Log(BuildReport());

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmAnimationMotionAudit.RunBatch</summary>
        public static void RunBatch() => Debug.Log(BuildReport());

        /// <summary>输出用 Html 风格换行，避免 batchmode 控制台吞行。</summary>
        private static string BuildReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-MOTION] 状态机动画动作幅度审计");

            // 1) 来源清单：哪些槽位被 UniMate 覆盖、哪些回落到 locomotion
            sb.AppendLine();
            sb.AppendLine("  ── 槽位来源 ──");
            foreach (string slot in Slots)
            {
                string src = ResolveSource(slot);
                sb.AppendLine($"    {slot,-20} <- {src}");
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab");
            if (prefab == null)
            {
                sb.AppendLine("  缺失 Hibiki Prefab");
                return sb.ToString();
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null || anim.avatar == null)
                {
                    sb.AppendLine("  Animator/Avatar 无效");
                    return sb.ToString();
                }

                anim.runtimeAnimatorController = null;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

                // 绑定姿态基准
                anim.Rebind();
                float bindHips = hips.position.y;
                float bindHead = head.position.y;
                float bindFeet = Mathf.Min(lFoot.position.y, rFoot.position.y);
                Quaternion[] bindRot = CaptureBindRotations(anim);

                sb.AppendLine();
                sb.AppendLine($"  ── 绑定姿态基准 ── hipsY={bindHips:F3} headY={bindHead:F3} feetY={bindFeet:F3} 身高={bindHead - bindFeet:F3}m");

                Dictionary<string, AnimationClip> clips = Gm1AnimationPipelineTool.LoadAllCommonClips();

                sb.AppendLine();
                sb.AppendLine("  ── 逐剪辑 ──");
                sb.AppendLine("    剪辑                 时长 | headY 范围      hipsY 范围      feetY 范围     | 最大偏摆° | 判定");

                foreach (string slot in Slots)
                {
                    if (!clips.TryGetValue(slot, out AnimationClip clip) || clip == null)
                    {
                        sb.AppendLine($"    {slot,-20} 缺失");
                        continue;
                    }

                    float mnHead = float.MaxValue, mxHead = float.MinValue;
                    float mnHips = float.MaxValue, mxHips = float.MinValue;
                    float mnFeet = float.MaxValue, mxFeet = float.MinValue;
                    float maxAngle = 0f;

                    for (int i = 0; i <= Steps; i++)
                    {
                        float t = clip.length * i / Steps;
                        Sample(anim, clip, t);

                        float h = head.position.y, hp = hips.position.y;
                        float f = Mathf.Min(lFoot.position.y, rFoot.position.y);
                        if (h < mnHead) mnHead = h;
                        if (h > mxHead) mxHead = h;
                        if (hp < mnHips) mnHips = hp;
                        if (hp > mxHips) mxHips = hp;
                        if (f < mnFeet) mnFeet = f;
                        if (f > mxFeet) mxFeet = f;

                        for (int b = 0; b < TrackedBones.Length; b++)
                        {
                            Transform bone = anim.GetBoneTransform(TrackedBones[b]);
                            if (bone == null) continue;
                            float ang = Quaternion.Angle(bindRot[b], bone.localRotation);
                            if (ang > maxAngle) maxAngle = ang;
                        }
                    }

                    string verdict = Classify(mxHead - bindHead, mnHead - bindHead, maxAngle, slot);
                    sb.AppendLine($"    {slot,-20} {clip.length,5:F2}s | "
                                  + $"{mnHead,5:F2}~{mxHead,5:F2} ({mxHead - mnHead,5:F2})  "
                                  + $"{mnHips,5:F2}~{mxHips,5:F2}  "
                                  + $"{mnFeet,5:F2}~{mxFeet,5:F2}  | "
                                  + $"{maxAngle,6:F1} | {verdict}");
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }

            return sb.ToString();
        }

        private static string Classify(float headTopDelta, float headBottomDelta, float maxAngle, string slot)
        {
            if (maxAngle < 8f) return "A 静止姿态（几乎无骨骼运动）";

            bool settled = Mathf.Abs(headTopDelta) < 0.10f;
            if (!settled) return $"B 高度偏移（头顶 {headTopDelta:+0.00;-0.00}m）";

            return maxAngle >= 25f ? "C 有动作（待看图）" : "C 动作幅度偏小";
        }

        private static Quaternion[] CaptureBindRotations(Animator anim)
        {
            var arr = new Quaternion[TrackedBones.Length];
            for (int i = 0; i < TrackedBones.Length; i++)
            {
                Transform t = anim.GetBoneTransform(TrackedBones[i]);
                arr[i] = t != null ? t.localRotation : Quaternion.identity;
            }
            return arr;
        }

        private static string ResolveSource(string slot)
        {
            string uniMate = "Assets/_Project/Art/Animations/Common/UniMate/act_common_" + slot.Replace("act_common_", "") + ".fbx";
            if (slot.StartsWith("act_common_") && File.Exists(uniMate)) return "UniMate 单条 FBX";
            return "anim_common_locomotion.fbx";
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_MotionAudit");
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
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
        }
    }
}
