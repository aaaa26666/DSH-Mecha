using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DSH.Editor
{
    /// <summary>
    /// Root Transform 四组合对照实验（GM-2 定位用）。
    ///
    /// 已确认的事实：
    ///   - anim_common_locomotion.fbx 的 16 条剪辑曲线完整（down 的 RootT.y 0.99→0.17，幅度 0.82m）。
    ///   - 基线 keepOriginalPositionY=true 会把髋高钉死在绑定高度（实测 hipsY 恒 0.96~0.98），
    ///     于是 down 躺不下去、getup/jump 的垂直位移全被吞掉。
    ///   - 只把 keepOriginalPositionY 改 false 又会让整体下沉约 0.9m。
    ///
    /// 本工具把四种组合跑一遍，按"站立高度贴合绑定 / down 能躺下 / 脚不穿地"三条判据选出可用的那组。
    /// 跑完会把结论组写回导入设置，保证工程停在可用状态。
    /// </summary>
    public static class GmRootTransformSemantics
    {
        private const string AnimFbxPath = "Assets/_Project/Art/Animations/Common/anim_common_locomotion.fbx";
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
        private const int Steps = 40;

        private static readonly string[] ProbeClips =
        {
            "act_common_idle", "act_common_walk", "act_common_land",
            "act_common_down", "act_common_getup", "act_common_jump", "act_common_fall",
        };

        private struct Variant
        {
            public string Name;
            public bool LockRootHeightY;
            public bool KeepOriginalPositionY;
            public bool HeightFromFeet;
        }

        private static readonly Variant[] Variants =
        {
            new Variant { Name = "A 基线 keepY=true",            LockRootHeightY = false, KeepOriginalPositionY = true,  HeightFromFeet = false },
            new Variant { Name = "B lockY=true + feet",          LockRootHeightY = true,  KeepOriginalPositionY = false, HeightFromFeet = true  },
            new Variant { Name = "C keepY=false 单独",            LockRootHeightY = false, KeepOriginalPositionY = false, HeightFromFeet = false },
            new Variant { Name = "D lockY=true keepY=true",       LockRootHeightY = true,  KeepOriginalPositionY = true,  HeightFromFeet = false },
        };

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmRootTransformSemantics.RunBatch</summary>
        public static void RunBatch()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-SEMANTICS] Root Transform 四组合对照（anim_common_locomotion.fbx）");

            float bindHips = 0f, bindHead = 0f;
            var results = new List<(string name, List<string> rows, float idleHips, float downMinHead, float minFeet)>();

            foreach (Variant v in Variants)
            {
                Apply(v);
                List<string> rows = Measure(out float idleHips, out float downMinHead, out float minFeet, out bindHips, out bindHead);

                sb.AppendLine();
                sb.AppendLine($"  ── {v.Name} ──   (锁定 {bindHips:F3} / 绑定头顶 {bindHead:F3})");
                foreach (string r in rows) sb.AppendLine(r);

                results.Add((v.Name, rows, idleHips, downMinHead, minFeet));
            }

            // 选型：idle 髋高最接近绑定、down 头顶最低、脚穿地最轻
            sb.AppendLine();
            sb.AppendLine("  ── 选型判据 ──");
            sb.AppendLine("     组合                        idle髋高 与绑定差   down最低头顶   最小脚高   判定");
            string best = null;
            float bestScore = float.MinValue;
            foreach (var r in results)
            {
                float hipsDelta = Mathf.Abs(r.idleHips - bindHips);
                bool standOk = hipsDelta < 0.08f;
                bool lieOk = r.downMinHead < bindHead * 0.55f;
                bool feetOk = r.minFeet > -0.15f;

                int score = (standOk ? 2 : 0) + (lieOk ? 2 : 0) + (feetOk ? 1 : 0);
                string verdict = (standOk && lieOk && feetOk) ? "✅ 可用" : $"✗ 站={standOk} 躺={lieOk} 脚={feetOk}";

                sb.AppendLine($"     {r.name,-26} {r.idleHips,6:F3} {hipsDelta,8:F3}      {r.downMinHead,8:F3}    {r.minFeet,8:F3}   {verdict}");

                if (score > bestScore) { bestScore = score; best = r.name; }
            }

            sb.AppendLine();
            sb.AppendLine($"  ── 结论：最佳组合 = {best}（得分 {bestScore}/5）──");

            // 把最佳组合写回导入设置，保证工程停在可用状态
            Variant chosen = Variants[0];
            foreach (Variant v in Variants) if (v.Name == best) chosen = v;
            Apply(chosen);
            sb.AppendLine($"  已写回导入设置：{chosen.Name}");

            Debug.Log(sb.ToString());
        }

        private static void Apply(Variant v)
        {
            var importer = AssetImporter.GetAtPath(AnimFbxPath) as ModelImporter;
            if (importer == null) return;

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return;

            foreach (ModelImporterClipAnimation c in clips)
            {
                c.lockRootRotation = true;
                c.keepOriginalOrientation = true;
                c.lockRootPositionXZ = true;
                c.keepOriginalPositionXZ = true;
                c.lockRootHeightY = v.LockRootHeightY;
                c.keepOriginalPositionY = v.KeepOriginalPositionY;
                c.heightFromFeet = v.HeightFromFeet;
            }
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        private static List<string> Measure(out float idleHips, out float downMinHead, out float minFeet,
                                            out float bindHips, out float bindHead)
        {
            idleHips = 0f; downMinHead = 0f; minFeet = float.MaxValue; bindHips = 0f; bindHead = 0f;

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

                anim.Rebind();
                bindHips = hips.position.y;
                bindHead = head.position.y;
                rows.Add($"     绑定 hipsY={bindHips:F3} headY={bindHead:F3}");

                foreach (string name in ProbeClips)
                {
                    AnimationClip clip = FindClip(name);
                    if (clip == null) { rows.Add($"     {name} 缺失"); continue; }

                    float mnH = float.MaxValue, mxH = float.MinValue;
                    float mnHp = float.MaxValue, mxHp = float.MinValue;
                    float mnF = float.MaxValue, mxF = float.MinValue;

                    for (int i = 0; i <= Steps; i++)
                    {
                        Sample(anim, clip, clip.length * i / Steps);
                        float h = head.position.y, hp = hips.position.y, f = Mathf.Min(lf.position.y, rf.position.y);
                        if (h < mnH) mnH = h; if (h > mxH) mxH = h;
                        if (hp < mnHp) mnHp = hp; if (hp > mxHp) mxHp = hp;
                        if (f < mnF) mnF = f; if (f > mxF) mxF = f;
                    }

                    rows.Add($"     {name,-20} headY {mnH,5:F2}~{mxH,5:F2}  hipsY {mnHp,5:F2}~{mxHp,5:F2}  feetY {mnF,5:F2}~{mxF,5:F2}");

                    if (name == "act_common_idle") idleHips = (mnHp + mxHp) * 0.5f;
                    if (name == "act_common_down") downMinHead = mnH;
                    if (mnF < minFeet && name != "act_common_getup") minFeet = mnF;
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(inst); }

            return rows;
        }

        private static AnimationClip FindClip(string name)
        {
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(AnimFbxPath))
                if (obj is AnimationClip c && c.name == name) return c;
            return null;
        }

        private static void Sample(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_Semantics");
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
