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
    /// 状态机动画姿态出图器（GM-7：姿态对不对只能看图，算不出来）。
    ///
    /// 为什么画骨架线图而不是渲染模型：
    ///   批处理（-batchmode）下没有 GPU 蒙皮更新，cam.Render() 每个时刻取回的是同一份
    ///   SkinnedMeshRenderer 结果（实测 61 张同哈希），渲染路线在 CI 里不可用于姿态验收。
    ///   骨架投影图走纯 CPU：把采样时的骨骼世界坐标正交投影到 XY 平面画成线段，
    ///   站 / 蹲 / 躺 / 悬空 一眼可辨，且逐帧必然不同。
    ///
    /// 骨骼姿态采样仍走 PlayableGraph（Evaluate 后立刻读世界坐标，读值时刻有效）。
    /// </summary>
    public static class GmAnimationPoseShooter
    {
        private const int ImgW = 420;
        private const int ImgH = 520;
        private const int SamplesPerClip = 6;
        private const float WorldTopY = 3.0f;
        private const float WorldBottomY = -0.4f;
        private const float WorldHalfWidth = 1.2f;
        private const string OutDir = "docs/captures/anim-poses";

        private static readonly string[] Clips =
        {
            FighterAnimatorBridge.ClipIdle,
            FighterAnimatorBridge.ClipWalk,
            FighterAnimatorBridge.ClipRun,
            FighterAnimatorBridge.ClipBoost,
            FighterAnimatorBridge.ClipJump,
            FighterAnimatorBridge.ClipFall,
            FighterAnimatorBridge.ClipLand,
            FighterAnimatorBridge.ClipDown,
            FighterAnimatorBridge.ClipGetUp,
            FighterAnimatorBridge.ClipGuard,
        };

        /// <summary>骨架连线：每对表示一根骨段（HumanBodyBones）。</summary>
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

        /// <summary>批处理入口：-executeMethod DSH.Editor.GmAnimationPoseShooter.RunBatch</summary>
        public static void RunBatch()
        {
            string root = Path.GetFullPath(OutDir);
            Directory.CreateDirectory(root);

            var log = new StringBuilder();
            log.AppendLine("[DSH-POSE] 状态机动画姿态投影图（CPU 骨架线）：");

            Dictionary<string, AnimationClip> clips = Gm1AnimationPipelineTool.LoadAllCommonClips();
            ShootForPrefab("hibiki", "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab", clips, root, log);
            ShootForPrefab("probe", "Assets/_Project/Art/Characters/RetargetProbe/chr_retarget_probe.prefab", clips, root, log);

            Debug.Log(log.ToString());
        }

        private static void ShootForPrefab(string tag, string prefabPath, Dictionary<string, AnimationClip> clips, string root, StringBuilder log)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                log.AppendLine($"  [{tag}] 缺失 Prefab：{prefabPath}");
                return;
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null || anim.avatar == null || !anim.avatar.isValid)
                {
                    log.AppendLine($"  [{tag}] Animator/Avatar 无效");
                    return;
                }

                anim.runtimeAnimatorController = null;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                log.AppendLine($"  === {tag} === avatar={anim.avatar.name}");

                int index = 1;
                foreach (string clipName in Clips)
                {
                    if (!clips.TryGetValue(clipName, out AnimationClip clip) || clip == null) continue;

                    for (int i = 0; i < SamplesPerClip; i++)
                    {
                        float t = clip.length * i / (SamplesPerClip - 1f);
                        if (i == SamplesPerClip - 1) t = clip.length * 0.98f;

                        Vector3[] joints = SampleJoints(anim, clip, t);
                        string file = Path.Combine(root, $"{tag}_{index:D2}_{clipName}_{i}.png");
                        DrawSkeleton(joints, file);
                    }

                    log.AppendLine($"  [{tag}] {clipName,-20} 已出 {SamplesPerClip} 帧");
                    index++;
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        /// <summary>采样指定剪辑时刻的骨骼世界坐标，按 HumanBodyBones 顺序排列。</summary>
        private static Vector3[] SampleJoints(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("DSH_PoseCapture");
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

                int n = AllBones.Length;
                var joints = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Transform t = anim.GetBoneTransform(AllBones[i]);
                    joints[i] = t != null ? t.position : Vector3.zero;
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

        private static int BoneIndex(HumanBodyBones b)
        {
            for (int i = 0; i < AllBones.Length; i++) if (AllBones[i] == b) return i;
            return -1;
        }

        private static readonly Color BgColor = new Color(0.10f, 0.11f, 0.14f);
        private static readonly Color GroundColor = new Color(0.28f, 0.32f, 0.38f);
        private static readonly Color BoneColor = new Color(0.55f, 0.92f, 1.00f);
        private static readonly Color HipsColor = new Color(1.00f, 0.72f, 0.20f);
        private static readonly Color HeadColor = new Color(1.00f, 0.42f, 0.42f);
        private static readonly Color FootColor = new Color(0.55f, 1.00f, 0.45f);

        private static void DrawSkeleton(Vector3[] joints, string path)
        {
            var px = new Color32[ImgW * ImgH];
            Color32 bg = BgColor;
            for (int i = 0; i < px.Length; i++) px[i] = bg;

            // 地面线 y = 0
            int groundY = WorldToPixelY(0f);
            for (int x = 0; x < ImgW; x++) SetPx(px, x, groundY, GroundColor);

            // 参考刻度：每 0.5m 一条淡线
            for (float y = 0.5f; y <= 2.5f; y += 0.5f)
            {
                int gy = WorldToPixelY(y);
                if (gy < 0 || gy >= ImgH) continue;
                Color c = new Color(0.18f, 0.20f, 0.24f);
                for (int x = 0; x < ImgW; x += 3) SetPx(px, x, gy, c);
            }

            foreach (var (from, to) in BoneEdges)
            {
                int a = BoneIndex(from);
                int b = BoneIndex(to);
                if (a < 0 || b < 0) continue;
                DrawLine(px, joints[a], joints[b], BoneColor, 2);
            }

            DrawDot(px, joints[BoneIndex(HumanBodyBones.Hips)], HipsColor, 5);
            DrawDot(px, joints[BoneIndex(HumanBodyBones.Head)], HeadColor, 5);
            DrawDot(px, joints[BoneIndex(HumanBodyBones.LeftFoot)], FootColor, 4);
            DrawDot(px, joints[BoneIndex(HumanBodyBones.RightFoot)], FootColor, 4);

            // 顶部标尺文字用像素块表示：在左上角画 3 段短横线表示 0.5/1.0/1.5m 高度（够区分）
            var tex = new Texture2D(ImgW, ImgH, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static int WorldToPixelX(float worldX)
        {
            float t = (worldX + WorldHalfWidth) / (2f * WorldHalfWidth);
            return Mathf.Clamp(Mathf.RoundToInt(t * (ImgW - 1)), 0, ImgW - 1);
        }

        private static int WorldToPixelY(float worldY)
        {
            float t = (worldY - WorldBottomY) / (WorldTopY - WorldBottomY);
            return Mathf.Clamp(Mathf.RoundToInt(t * (ImgH - 1)), 0, ImgH - 1);
        }

        private static void DrawLine(Color32[] px, Vector3 a, Vector3 b, Color color, int thickness)
        {
            int x0 = WorldToPixelX(a.x), y0 = WorldToPixelY(a.y);
            int x1 = WorldToPixelX(b.x), y1 = WorldToPixelY(b.y);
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

        private static void DrawDot(Color32[] px, Vector3 p, Color color, int radius)
        {
            int cx = WorldToPixelX(p.x), cy = WorldToPixelY(p.y);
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
    }
}
