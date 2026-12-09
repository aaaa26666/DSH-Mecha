using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DSH.Editor
{
    /// <summary>
    /// 直接测量 anim_common_locomotion.fbx 自带的 16 条剪辑（不受 UniMate 覆盖影响）。
    ///
    /// 用途：决定"绕开 UniMate 回退到这些原生剪辑"是否安全 —— 回退前必须先证明原生剪辑本身可用，
    /// 否则等于从一个坏状态换到另一个坏状态。
    ///
    /// 只读。
    /// </summary>
    public static class GmLocomotionNativeAudit
    {
        private const string AnimFbxPath = "Assets/_Project/Art/Animations/Common/anim_common_locomotion.fbx";
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
        private const int Steps = 40;

        [MenuItem("DSH/美术/12. 审计 locomotion 原生剪辑", priority = 41)]
        public static void RunFromMenu() => Debug.Log(Build());

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmLocomotionNativeAudit.RunBatch</summary>
        public static void RunBatch() => Debug.Log(Build());

        private static string Build()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-NATIVE] anim_common_locomotion.fbx 原生剪辑审计（不受 UniMate 覆盖）");

            GameObject fbxModel = AssetDatabase.LoadAssetAtPath<GameObject>(AnimFbxPath);
            if (fbxModel == null) { sb.AppendLine("  缺失 " + AnimFbxPath); return sb.ToString(); }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbxModel);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject hibiki = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            GameObject hibikiInst = (GameObject)PrefabUtility.InstantiatePrefab(hibiki);
            hibikiInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>(true);
                if (anim == null)
                {
                    // 纯动画 FBX 的根节点可能没有挂 Animator，这里补一个并指到本文件自己的 Avatar
                    anim = inst.GetComponent<Animator>();
                    if (anim == null) anim = inst.AddComponent<Animator>();
                    Avatar ownAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(AnimFbxPath);
                    if (ownAvatar != null) anim.avatar = ownAvatar;
                }
                if (anim == null || anim.avatar == null)
                {
                    sb.AppendLine("  动画文件无可用 Animator/Avatar");
                    return sb.ToString();
                }
                anim.runtimeAnimatorController = null;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Animator hibAnim = hibikiInst.GetComponentInChildren<Animator>();
                hibAnim.runtimeAnimatorController = null;

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);

                Transform hHips = hibAnim.GetBoneTransform(HumanBodyBones.Hips);
                Transform hHead = hibAnim.GetBoneTransform(HumanBodyBones.Head);
                Transform hLf = hibAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform hRf = hibAnim.GetBoneTransform(HumanBodyBones.RightFoot);

                anim.Rebind();
                hibAnim.Rebind();
                sb.AppendLine($"  本文件绑定：hipsY={hips.position.y:F3} headY={head.position.y:F3} feetY={Mathf.Min(lf.position.y, rf.position.y):F3}");
                sb.AppendLine($"  Hibiki  绑定：hipsY={hHips.position.y:F3} headY={hHead.position.y:F3} feetY={Mathf.Min(hLf.position.y, hRf.position.y):F3}");
                float bindHeadOnHibiki = hHead.position.y;

                sb.AppendLine();
                sb.AppendLine("  剪辑                 时长 | 本文件 headY / feetY              | 重定向到 Hibiki headY 范围       | 判定");

                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(AnimFbxPath))
                {
                    if (!(obj is AnimationClip clip) || clip.name.StartsWith("__preview__")) continue;

                    float mnH = float.MaxValue, mxH = float.MinValue, mnF = float.MaxValue, mxF = float.MinValue;
                    for (int i = 0; i <= Steps; i++)
                    {
                        Sample(anim, clip, clip.length * i / Steps);
                        float h = head.position.y, f = Mathf.Min(lf.position.y, rf.position.y);
                        if (h < mnH) mnH = h; if (h > mxH) mxH = h;
                        if (f < mnF) mnF = f; if (f > mxF) mxF = f;
                    }

                    float rmnH = float.MaxValue, rmxH = float.MinValue, rmnF = float.MaxValue, rmxF = float.MinValue;
                    for (int i = 0; i <= Steps; i++)
                    {
                        Sample(hibAnim, clip, clip.length * i / Steps);
                        float h = hHead.position.y, f = Mathf.Min(hLf.position.y, hRf.position.y);
                        if (h < rmnH) rmnH = h; if (h > rmxH) rmxH = h;
                        if (f < rmnF) rmnF = f; if (f > rmxF) rmxF = f;
                    }

                    string verdict = Judge(rmnH, rmxH, rmnF, rmxF, bindHeadOnHibiki, clip.name);
                    sb.AppendLine($"  {clip.name,-20} {clip.length,5:F2}s | {mnH,5:F2}~{mxH,5:F2} / {mnF,5:F2}~{mxF,5:F2} | {rmnH,5:F2}~{rmxH,5:F2} / feet {rmnF,5:F2}~{rmxF,5:F2} | {verdict}");
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
                Object.DestroyImmediate(hibikiInst);
            }

            return sb.ToString();
        }

        private static string Judge(float mnH, float mxH, float mnF, float mxF, float bindHead, string clipName)
        {
            var issues = new List<string>();

            if (mnF < -0.30f) issues.Add("脚穿地");
            if (mxF > 0.90f && clipName != "act_common_jump" && clipName != "act_common_fall" && clipName != "act_common_boost")
                issues.Add("常态悬空");

            if (clipName == "act_common_down")
            {
                if (mnH > 0.95f) issues.Add("未躺倒");
            }
            else if (clipName != "act_common_getup")
            {
                if (mxH < bindHead * 0.70f) issues.Add("压地");
                if (mxH > bindHead * 1.60f) issues.Add("悬空");
            }

            return issues.Count == 0 ? "OK" : string.Join("/", issues);
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_NativeAudit");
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
    }
}
