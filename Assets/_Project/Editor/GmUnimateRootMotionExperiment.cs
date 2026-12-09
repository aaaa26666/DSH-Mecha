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
    /// UniMate 剪辑根位移校正实验器（GM-2 定位用）。
    ///
    /// 假设：UniMate 输出的单条 FBX 绑定髋高与 chr_hibiki 不一致（实测 0.308m vs 0.977m），
    ///   剪辑里烘焙的是绝对世界位移。当前导入配置 lockRootHeightY=false + keepOriginalPositionY=true
    ///   会把这套绝对位移原样套到 Hibiki 上，导致整体被压到地面。
    /// 做法：改成 lockRootHeightY=true + heightFromFeet=true（由脚底推导根高度），再测一遍。
    ///
    /// 只改 UniMate 目录下的 6 个 FBX 导入设置，可重跑；不改任何代码与控制器。
    /// </summary>
    public static class GmUnimateRootMotionExperiment
    {
        private const string UniMateDir = "Assets/_Project/Art/Animations/Common/UniMate";
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
        private const int Steps = 40;

        private static readonly string[] Files =
        {
            "act_common_idle.fbx",
            "act_common_walk.fbx",
            "act_common_run.fbx",
            "act_common_boost.fbx",
            "act_common_jump.fbx",
            "act_common_fall.fbx",
        };

        /// <summary>批处理：先测基线，再改设置重测，输出对照。</summary>
        public static void RunBatch()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-ROOTEXP] UniMate 根位移校正实验");

            float bindHead = MeasureHibikiBindHead();

            sb.AppendLine();
            sb.AppendLine("  ── 基线（lockRootHeightY=false / keepOriginalPositionY=true）──");
            foreach (string row in MeasureAll(bindHead)) sb.AppendLine(row);

            // 应用候选设置
            int changed = 0;
            foreach (string file in Files)
            {
                string path = UniMateDir + "/" + file;
                if (!File.Exists(path)) continue;
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;

                ModelImporterClipAnimation[] clips = importer.clipAnimations;
                if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
                if (clips == null || clips.Length == 0) continue;

                foreach (ModelImporterClipAnimation c in clips)
                {
                    c.lockRootRotation = true;
                    c.keepOriginalOrientation = true;
                    c.lockRootPositionXZ = true;
                    c.keepOriginalPositionXZ = true;
                    c.lockRootHeightY = true;      // 关掉绝对 Y 位移
                    c.heightFromFeet = true;       // 由脚底推导根高度
                    c.keepOriginalPositionY = false;
                }
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
                changed++;
            }
            sb.AppendLine();
            sb.AppendLine($"  已重导 {changed} 个 UniMate FBX（lockRootHeightY=true + heightFromFeet=true）");

            sb.AppendLine();
            sb.AppendLine("  ── 校正后 ──");
            foreach (string row in MeasureAll(bindHead)) sb.AppendLine(row);

            Debug.Log(sb.ToString());
        }

        private static float MeasureHibikiBindHead()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                anim.runtimeAnimatorController = null;
                anim.Rebind();
                return anim.GetBoneTransform(HumanBodyBones.Head).position.y;
            }
            finally { Object.DestroyImmediate(inst); }
        }

        private static List<string> MeasureAll(float bindHead)
        {
            var rows = new List<string>();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                anim.runtimeAnimatorController = null;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);

                foreach (string file in Files)
                {
                    string path = UniMateDir + "/" + file;
                    if (!File.Exists(path)) { rows.Add($"  {file} 不存在"); continue; }

                    AnimationClip clip = null;
                    foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(path))
                        if (obj is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
                    if (clip == null) { rows.Add($"  {file} 无剪辑"); continue; }

                    float mnHead = float.MaxValue, mxHead = float.MinValue;
                    float mnHips = float.MaxValue, mxHips = float.MinValue;
                    float mnFeet = float.MaxValue, mxFeet = float.MinValue;

                    for (int i = 0; i <= Steps; i++)
                    {
                        Sample(anim, clip, clip.length * i / Steps);
                        float h = head.position.y, hp = hips.position.y;
                        float f = Mathf.Min(lf.position.y, rf.position.y);
                        if (h < mnHead) mnHead = h; if (h > mxHead) mxHead = h;
                        if (hp < mnHips) mnHips = hp; if (hp > mxHips) mxHips = hp;
                        if (f < mnFeet) mnFeet = f; if (f > mxFeet) mxFeet = f;
                    }

                    string verdict = Judge(mnHead, mxHead, mnFeet, mxFeet, bindHead);
                    rows.Add($"  {file,-26} headY {mnHead,6:F2}~{mxHead,6:F2}  hipsY {mnHips,6:F2}~{mxHips,6:F2}  feetY {mnFeet,6:F2}~{mxFeet,6:F2}  | {verdict}");
                }
            }
            finally { Object.DestroyImmediate(inst); }

            return rows;
        }

        private static string Judge(float mnHead, float mxHead, float mnFeet, float mxFeet, float bindHead)
        {
            var issues = new List<string>();
            if (mxHead > bindHead * 1.35f) issues.Add("悬空");
            if (mxHead < bindHead * 0.70f) issues.Add("压地");
            if (mnFeet < -0.25f) issues.Add("脚穿地");
            if (mxFeet > 1.2f) issues.Add("脚悬空");
            return issues.Count == 0 ? "OK" : string.Join("/", issues);
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_RootExp");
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
