using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using DSH.Presentation;

namespace DSH.Editor
{
    /// <summary>
    /// 角色状态机动画调试诊断器（GM-2 / GM-7 的数值前置检查）：
    ///   逐条剪辑 × 两套骨架 × 多时刻采样，输出髋部/头部/双脚的世界高度与相对根节点偏移，
    ///   用来区分"动画本身没蹲下去"、"Root Transform 被锁掉垂直位移"、"重定向比例差异"三种成因。
    /// 只读，不改任何资产。
    /// </summary>
    public static class GmAnimationDiagnostics
    {
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
        private const string ProbePrefabPath = "Assets/_Project/Art/Characters/RetargetProbe/chr_retarget_probe.prefab";

        private static readonly string[] AllClips =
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

        [MenuItem("DSH/美术/8. 采样状态机动画高度诊断", priority = 37)]
        public static void RunFromMenu()
        {
            Debug.Log(Sample());
        }

        /// <summary>批处理入口：Unity.exe -batchmode -executeMethod DSH.Editor.GmAnimationDiagnostics.RunBatch</summary>
        public static void RunBatch()
        {
            Debug.Log(Sample());
        }

        public static string Sample()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-ANIM] 状态机动画高度诊断（世界坐标，根节点在原点、无缩放）：");

            Dictionary<string, AnimationClip> clips = Gm1AnimationPipelineTool.LoadAllCommonClips();
            sb.AppendLine($"  已加载剪辑 {clips.Count} 条。");

            DumpSkinned("Hibiki", HibikiPrefabPath, clips, sb);
            DumpSkinned("Probe", ProbePrefabPath, clips, sb);
            return sb.ToString();
        }

        private static void DumpSkinned(string label, string prefabPath, Dictionary<string, AnimationClip> clips, StringBuilder sb)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                sb.AppendLine($"  [{label}] 缺失 Prefab：{prefabPath}");
                return;
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null || anim.avatar == null)
                {
                    sb.AppendLine($"  [{label}] Animator/Avatar 缺失");
                    return;
                }

                sb.AppendLine();
                sb.AppendLine($"  === {label} ===  avatar={anim.avatar.name} valid={anim.avatar.isValid} human={anim.avatar.isHuman} rootScale={inst.transform.lossyScale.x:F3}");

                Transform root = anim.transform;
                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

                // T-pose 基准：不播任何剪辑时的站立高度
                SampleNoClip(anim);
                sb.AppendLine($"    T-pose 基准: hipsY={hips.position.y:F3} headY={head.position.y:F3} 身高={head.position.y - Mathf.Min(lFoot.position.y, rFoot.position.y):F3}m");

                sb.AppendLine("    剪辑                 时长   最早帧 hipsY  headY  feetY | 中段 hipsY  headY  feetY | 末帧 hipsY  headY  feetY");
                foreach (string clipName in AllClips)
                {
                    if (!clips.TryGetValue(clipName, out AnimationClip clip) || clip == null)
                    {
                        sb.AppendLine($"    {clipName,-20} 缺失");
                        continue;
                    }

                    Vector3 early = Probe(anim, clip, hips, head, lFoot, rFoot, 0.02f);
                    Vector3 mid = Probe(anim, clip, hips, head, lFoot, rFoot, 0.5f);
                    Vector3 late = Probe(anim, clip, hips, head, lFoot, rFoot, 0.98f);

                    sb.AppendLine($"    {clipName,-20} {clip.length,5:F2}s  "
                                  + $"{early.x,5:F2} {early.y,5:F2} {early.z,5:F2} | {mid.x,5:F2} {mid.y,5:F2} {mid.z,5:F2} | {late.x,5:F2} {late.y,5:F2} {late.z,5:F2}");
                }

                // 逐帧扫描 down 剪辑，找头最低点（倒地动作的关键验收量）
                if (clips.TryGetValue(FighterAnimatorBridge.ClipDown, out AnimationClip downClip) && downClip != null)
                {
                    float minHead = float.MaxValue;
                    float atTime = 0f;
                    const int steps = 60;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = downClip.length * i / steps;
                        SampleHumanoidClip(anim, downClip, t);
                        if (head.position.y < minHead)
                        {
                            minHead = head.position.y;
                            atTime = t;
                        }
                    }
                    sb.AppendLine($"    down 逐帧最低 headY = {minHead:F3}m @ {atTime:F3}s（{downClip.length:F3}s，采样 {steps + 1} 点）");
                }

                if (clips.TryGetValue(FighterAnimatorBridge.ClipLand, out AnimationClip landClip) && landClip != null)
                {
                    float minHead = float.MaxValue;
                    for (int i = 0; i <= 40; i++)
                    {
                        SampleHumanoidClip(anim, landClip, landClip.length * i / 40f);
                        if (head.position.y < minHead) minHead = head.position.y;
                    }
                    sb.AppendLine($"    land 逐帧最低 headY = {minHead:F3}m");
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static Vector3 Probe(Animator anim, AnimationClip clip, Transform hips, Transform head, Transform lFoot, Transform rFoot, float normalizedTime)
        {
            SampleHumanoidClip(anim, clip, clip.length * normalizedTime);
            float feet = Mathf.Min(lFoot.position.y, rFoot.position.y);
            return new Vector3(hips.position.y, head.position.y, feet);
        }

        private static void SampleNoClip(Animator anim)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_DiagIdle");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                graph.Evaluate(0f);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
            anim.Rebind();
        }

        public static void SampleHumanoidClip(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_Diag");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Anim", anim);
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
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
