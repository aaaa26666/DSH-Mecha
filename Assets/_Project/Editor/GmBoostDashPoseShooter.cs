using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using DSH.Presentation;
using DSH.Simulation;

namespace DSH.Editor
{
    /// <summary>
    /// BD 累积转身的**序列**验收（GM-7：朝向对不对只能看图）。
    ///
    /// 需求原话：「左旋半圈摇杆，面向的变化应该是 前-左-后」。
    /// 所以本工具不按"8 个方向各出一张"，而是按**操作序列**逐步累积并出图：
    ///   初始(前) → 左BD(左) → 再左BD(后) → 用武装(回正)
    /// 每步都画出双肩连线（身体朝向）与髋→胸（正面朝向），可直接读出转了多少。
    ///
    /// 复刻 FighterView 的姿态合成：yaw − 累积转角。
    /// 只读，不驱动模拟层、不改资产。
    /// </summary>
    public static class GmBoostDashPoseShooter
    {
        private const int ImgW = 440;
        private const int ImgH = 460;
        private const float WorldHalfSpan = 1.7f;

        /// <summary>
        /// 视觉跟随：**临界阻尼**（与 FighterView 默认值一致）。
        /// 上一版是定速限幅，两端速度突变（起步瞬间满速 / 到位瞬间刹停）——
        /// 那才是"还是硬"的根因，调速率改不掉。
        /// </summary>
        private const float TurnResponseSeconds = 0.13f;

        /// <summary>转身侧倾上限（度），让转身有重心。</summary>
        private const float MaxTurnBankDegrees = 14f;
        private const float TurnBankFullSpeed = 420f;

        private const float SampleDt = 1f / 60f;
        private const string OutDir = "docs/captures/anim-poses/bd-turn";

        /// <summary>
        /// 一次"按住 BD 持续喷射、摇杆推到后"的 0→180° 转身过程，逐帧采样（见 RunBatch 的循环）。
        /// 不用固定帧表：临界阻尼的加速/减速段是连续曲线，固定步长会跳过关键帧。
        /// </summary>

        public static void RunBatch()
        {
            string root = Path.GetFullPath(OutDir);
            Directory.CreateDirectory(root);

            var log = new StringBuilder();
            log.AppendLine("[DSH-BDTURN] BD 朝向临界阻尼跟随（俯视图，按 60fps 逐帧推进）：" + root);
            log.AppendLine($"  响应时间 {TurnResponseSeconds}s，dt={SampleDt:F4}s，转身侧倾上限 {MaxTurnBankDegrees}°");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab");
            if (prefab == null) { log.AppendLine("  缺失 Hibiki Prefab"); Debug.Log(log.ToString()); return; }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                anim.runtimeAnimatorController = null;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Dictionary<string, AnimationClip> clips = Gm1AnimationPipelineTool.LoadAllCommonClips();
                clips.TryGetValue(FighterAnimatorBridge.ClipIdle, out AnimationClip idle);

                log.AppendLine();
                log.AppendLine("  帧  朝向°   角速度°/s   侧倾°   判定");

                float facingDeg = 0f;
                float velDeg = 0f;
                int captured = 0;

                // 逐帧推进 0→180，每 4 帧出一张图（能看出加速段与减速段）
                for (int frame = 0; frame <= 60; frame++)
                {
                    BoostDashQuantizer.CriticalDampTurn(
                        ref facingDeg, ref velDeg, 180f, TurnResponseSeconds, SampleDt);

                    if (frame % 4 != 0 && frame != 60) continue;

                    float bank = MechMath.Clamp(velDeg / TurnBankFullSpeed, -1f, 1f) * MaxTurnBankDegrees;
                    var joints = SamplePosed(anim, idle, facingDeg, bank);
                    string file = Path.Combine(root, $"f{frame:D2}_{facingDeg:F0}deg.png");
                    DrawTopDown(joints, file);

                    log.AppendLine($"  {frame,2}  {facingDeg,6:F1}  {velDeg,10:F1}  {bank,7:F1}   {Describe(facingDeg)}");
                    captured++;
                }

                log.AppendLine();
                log.AppendLine($"  已出 {captured} 帧（含加速段与减速段）");
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }

            Debug.Log(log.ToString());
        }

        private static string Describe(float facingDeg)
        {
            float abs = MechMath.Abs(facingDeg);
            if (abs < 22f) return "面向敌人（前）";
            if (abs > 150f) return "背对敌人（后）";
            return facingDeg > 0f ? "侧向左边" : "侧向右边";
        }

        /// <summary>采样 idle 姿态后叠上转身（yaw）与转身侧倾（bank），返回骨骼世界坐标。</summary>
        private static Vector3[] SamplePosed(Animator anim, AnimationClip clip, float turnDeg, float bankDeg)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_BDTurn");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Anim", anim);

                if (clip != null)
                {
                    AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetTime(clip.length * 0.5f);
                    output.SetSourcePlayable(playable);
                    graph.Evaluate(0f);
                }

                Transform root = anim.transform;
                // 复刻 FighterView：yaw 转身 × 侧倾（逻辑角 + 转角 → Unity yaw − 转角）
                Quaternion turn = Quaternion.Euler(0f, -turnDeg, 0f);
                Quaternion bank = Quaternion.Euler(0f, 0f, bankDeg);
                Quaternion total = turn * bank;

                var joints = new Vector3[AllBones.Length];
                for (int i = 0; i < AllBones.Length; i++)
                {
                    Transform t = anim.GetBoneTransform(AllBones[i]);
                    if (t == null) { joints[i] = Vector3.zero; continue; }
                    joints[i] = total * (t.position - root.position) + root.position;
                }
                return joints;
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
        }

        private static readonly HumanBodyBones[] AllBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        private static readonly (HumanBodyBones from, HumanBodyBones to)[] BoneEdges =
        {
            (HumanBodyBones.Hips, HumanBodyBones.Spine),
            (HumanBodyBones.Spine, HumanBodyBones.Chest),
            (HumanBodyBones.Chest, HumanBodyBones.Neck),
            (HumanBodyBones.Neck, HumanBodyBones.Head),
            (HumanBodyBones.Chest, HumanBodyBones.LeftShoulder),
            (HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.Chest, HumanBodyBones.RightShoulder),
            (HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            (HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            (HumanBodyBones.Hips, HumanBodyBones.RightUpperLeg),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
        };

        private static int BoneIndex(HumanBodyBones b)
        {
            for (int i = 0; i < AllBones.Length; i++) if (AllBones[i] == b) return i;
            return -1;
        }

        /// <summary>
        /// 俯视图：屏幕右 = 世界 +X，屏幕上 = 世界 +Z（机体基线朝向）。
        /// 黄线是双肩连线、红线是髋→胸（身体正面方向），这两条最能代表"朝向"。
        /// </summary>
        private static void DrawTopDown(Vector3[] joints, string path)
        {
            var px = new Color32[ImgW * ImgH];
            Color32 bg = new Color(0.10f, 0.11f, 0.14f);
            for (int i = 0; i < px.Length; i++) px[i] = bg;

            // 基线朝向参考（世界 +Z）
            DrawLineXZ(px, new Vector3(0f, 0f, 0.30f), new Vector3(0f, 0f, 1.45f), new Color(0.26f, 0.30f, 0.36f), 1);

            foreach (var (from, to) in BoneEdges)
            {
                int a = BoneIndex(from);
                int b = BoneIndex(to);
                if (a < 0 || b < 0) continue;
                DrawLineXZ(px, joints[a], joints[b], new Color(0.45f, 0.78f, 0.90f), 2);
            }

            // 双肩连线（高亮黄）：身体"侧面朝向"的判据
            DrawLineXZ(px, joints[BoneIndex(HumanBodyBones.LeftShoulder)],
                            joints[BoneIndex(HumanBodyBones.RightShoulder)],
                       new Color(1.00f, 0.85f, 0.30f), 3);

            // 髋→胸（红）：身体"正面朝向"的判据
            DrawLineXZ(px, joints[BoneIndex(HumanBodyBones.Hips)],
                            joints[BoneIndex(HumanBodyBones.Chest)],
                       new Color(1.00f, 0.42f, 0.42f), 3);

            DrawDotXZ(px, joints[BoneIndex(HumanBodyBones.Hips)], new Color(1.00f, 0.72f, 0.20f), 6);

            WritePng(px, path);
        }

        private static int XZtoPxX(float worldX)
        {
            float t = (worldX + WorldHalfSpan) / (2f * WorldHalfSpan);
            return Mathf.Clamp(Mathf.RoundToInt(t * (ImgW - 1)), 0, ImgW - 1);
        }

        private static int XZtoPxY(float worldZ)
        {
            float t = (worldZ + WorldHalfSpan) / (2f * WorldHalfSpan);
            return Mathf.Clamp(Mathf.RoundToInt((1f - t) * (ImgH - 1)), 0, ImgH - 1);
        }

        private static void DrawLineXZ(Color32[] px, Vector3 a, Vector3 b, Color color, int thickness)
        {
            int x0 = XZtoPxX(a.x), y0 = XZtoPxY(a.z);
            int x1 = XZtoPxX(b.x), y1 = XZtoPxY(b.z);
            int dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            while (true)
            {
                for (int ox = -thickness; ox <= thickness; ox++)
                    for (int oy = -thickness; oy <= thickness; oy++)
                        SetPx(px, x0 + ox, y0 + oy, color);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
        }

        private static void DrawDotXZ(Color32[] px, Vector3 p, Color color, int radius)
        {
            int cx = XZtoPxX(p.x), cy = XZtoPxY(p.z);
            for (int ox = -radius; ox <= radius; ox++)
                for (int oy = -radius; oy <= radius; oy++)
                    if (ox * ox + oy * oy <= radius * radius)
                        SetPx(px, cx + ox, cy + oy, color);
        }

        private static void SetPx(Color32[] px, int x, int y, Color color)
        {
            if (x < 0 || x >= ImgW || y < 0 || y >= ImgH) return;
            px[y * ImgW + x] = color;
        }

        private static void WritePng(Color32[] px, string path)
        {
            var tex = new Texture2D(ImgW, ImgH, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
