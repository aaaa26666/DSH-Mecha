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
    /// 重定向失真归因器（GM-1 / GM-2 定位用）。
    ///
    /// 对每条 UniMate 剪辑同时在「它自己的 Avatar」和「Hibiki 的 Avatar」上采样，
    /// 比对髋/头高度。据此区分两种成因：
    ///   A. 两个 Avatar 上都低 → 剪辑本身是蹲/坐姿态，素材问题（改导入配置救不了）
    ///   B. 自己 Avatar 上正常、Hibiki 上低 → Humanoid 重定向或根位移设置问题（改导入配置能救）
    ///
    /// 只读。
    /// </summary>
    public static class GmRetargetAttribution
    {
        private const string UniMateDir = "Assets/_Project/Art/Animations/Common/UniMate";
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
        private const int Steps = 40;

        private static readonly string[] UniMateFiles =
        {
            "act_common_idle.fbx",
            "act_common_walk.fbx",
            "act_common_run.fbx",
            "act_common_boost.fbx",
            "act_common_jump.fbx",
            "act_common_fall.fbx",
        };

        [MenuItem("DSH/美术/10. 重定向失真归因", priority = 39)]
        public static void RunFromMenu() => Debug.Log(Build());

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmRetargetAttribution.RunBatch</summary>
        public static void RunBatch() => Debug.Log(Build());

        private static string Build()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-RETARGET] UniMate 剪辑在自有骨架 vs Hibiki 骨架上的高度对照");

            GameObject hibikiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            if (hibikiPrefab == null) { sb.AppendLine("缺失 Hibiki Prefab"); return sb.ToString(); }

            // Hibiki 绑定基准
            GameObject hibikiInst = (GameObject)PrefabUtility.InstantiatePrefab(hibikiPrefab);
            hibikiInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            float hibikiBindHips, hibikiBindHead, hibikiBindFeet;
            try
            {
                Animator a = hibikiInst.GetComponentInChildren<Animator>();
                a.runtimeAnimatorController = null;
                a.Rebind();
                Transform h = a.GetBoneTransform(HumanBodyBones.Hips);
                Transform hd = a.GetBoneTransform(HumanBodyBones.Head);
                Transform lf = a.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rf = a.GetBoneTransform(HumanBodyBones.RightFoot);
                hibikiBindHips = h.position.y;
                hibikiBindHead = hd.position.y;
                hibikiBindFeet = Mathf.Min(lf.position.y, rf.position.y);
            }
            finally { Object.DestroyImmediate(hibikiInst); }

            sb.AppendLine($"  Hibiki 绑定姿态：hipsY={hibikiBindHips:F3} headY={hibikiBindHead:F3} feetY={hibikiBindFeet:F3}");

            foreach (string file in UniMateFiles)
            {
                string path = UniMateDir + "/" + file;
                if (!File.Exists(path)) { sb.AppendLine($"  {file} 不存在"); continue; }

                AnimationClip clip = null;
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (obj is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }

                Avatar ownAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(path);
                if (clip == null) { sb.AppendLine($"  {file} 无剪辑"); continue; }

                // 自有骨架
                string own = SampleOnOwnModel(path, ownAvatar, clip);
                // Hibiki 骨架
                string onHibiki = SampleOnHibiki(HibikiPrefabPath, clip);

                sb.AppendLine();
                sb.AppendLine($"  === {file}  时长 {clip.length:F2}s  ownAvatar={(ownAvatar != null ? ownAvatar.name : "null")}");
                sb.AppendLine($"      自有骨架：{own}");
                sb.AppendLine($"      Hibiki  ：{onHibiki}");
            }

            return sb.ToString();
        }

        private static string SampleOnOwnModel(string fbxPath, Avatar avatar, AnimationClip clip)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (model == null || avatar == null) return "模型或 Avatar 缺失";

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null) anim = inst.GetComponent<Animator>();
                if (anim == null) return "无 Animator";

                anim.runtimeAnimatorController = null;
                anim.avatar = avatar;

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (hips == null || head == null) return "骨骼未映射（Humanoid 描述缺 Hips/Head）";

                anim.Rebind();
                float bindHips = hips.position.y;
                float bindHead = head.position.y;

                float mnH = float.MaxValue, mxH = float.MinValue, mnHp = float.MaxValue, mxHp = float.MinValue;
                for (int i = 0; i <= Steps; i++)
                {
                    Sample(anim, clip, clip.length * i / Steps);
                    float h = head.position.y, hp = hips.position.y;
                    if (h < mnH) mnH = h; if (h > mxH) mxH = h;
                    if (hp < mnHp) mnHp = hp; if (hp > mxHp) mxHp = hp;
                }

                return $"bind hipsY={bindHips:F3} headY={bindHead:F3} | 剪辑 headY {mnH:F2}~{mxH:F2}  hipsY {mnHp:F2}~{mxHp:F2}"
                       + $"  | 头顶相对绑定 {mxH - bindHead:+0.00;-0.00}m";
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static string SampleOnHibiki(string prefabPath, AnimationClip clip)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                anim.runtimeAnimatorController = null;
                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);

                anim.Rebind();
                float bindHead = head.position.y;

                float mnH = float.MaxValue, mxH = float.MinValue, mnHp = float.MaxValue, mxHp = float.MinValue;
                for (int i = 0; i <= Steps; i++)
                {
                    Sample(anim, clip, clip.length * i / Steps);
                    float h = head.position.y, hp = hips.position.y;
                    if (h < mnH) mnH = h; if (h > mxH) mxH = h;
                    if (hp < mnHp) mnHp = hp; if (hp > mxHp) mxHp = hp;
                }

                return $"剪辑 headY {mnH:F2}~{mxH:F2}  hipsY {mnHp:F2}~{mxHp:F2}  | 头顶相对绑定 {mxH - bindHead:+0.00;-0.00}m";
            }
            finally { Object.DestroyImmediate(inst); }
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_Attr");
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
