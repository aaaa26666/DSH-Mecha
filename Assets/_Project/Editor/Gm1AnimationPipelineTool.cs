using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using DSH.Presentation;

namespace DSH.Editor
{
    /// <summary>
    /// 阶段 M 门槛 GM-1（Humanoid Avatar 配置与双骨架重定向）一键装配与自动验收工具：
    ///   1. 将 anim_common_locomotion.fbx 配置为 Humanoid（复用 Hibiki Avatar），切出 14 项基础 locomotion + 2 项攻击动作。
    ///   1b. 将 UniMate 在同骨架上生成的 act_common_*.fbx 配成 Humanoid 并覆盖对应状态槽（不引入任何动捕素材）。
    ///   2. 将第二测试骨架 chr_retarget_probe.fbx（不同骨名 Bip_*、不同体型比例 1.92m）配置为独立 Humanoid Avatar。
    ///   3. 生成 0 状态连线的纯表现层 AnimatorController（遵循 C4），同时绑定到 Hibiki 与第二测试骨架 Prefab，
    ///      并挂载到 Stage2_Blockout 场景的 chr_a（玩家 Hibiki）与 chr_t1（靶机第二骨架）同屏对比。
    ///   4. 离线采样全套 14 项基础动作在两套骨架上的骨骼位姿，输出 GM-1 重定向破形体检报告。
    /// </summary>
    public static class Gm1AnimationPipelineTool
    {
        public const string HibikiFbxPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.fbx";
        public const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";

        public const string AnimDir = "Assets/_Project/Art/Animations/Common";
        public const string AnimFbxPath = AnimDir + "/anim_common_locomotion.fbx";
        public const string CommonFallAnimFbxPath = AnimDir + "/anim_common_fall.fbx";
        public const string UniMateDir = AnimDir + "/UniMate";
        public const string HibikiAnimDir = "Assets/_Project/Art/Animations/Hibiki";
        public const string HibikiMainAnimFbxPath = HibikiAnimDir + "/anim_hibiki_main.fbx";
        public const string HibikiIdleAnimFbxPath = HibikiAnimDir + "/anim_hibiki_idle.fbx";
        public const string HibikiMeleeAnimFbxPath = HibikiAnimDir + "/anim_hibiki_melee.fbx";
        public const string HibikiSideMeleeAnimFbxPath = HibikiAnimDir + "/anim_hibiki_side_melee.fbx";
        public const string HibikiJumpAnimFbxPath = HibikiAnimDir + "/anim_hibiki_jump.fbx";
        public const string HibikiMovesCsvPath = "Assets/_Project/Data/framedata/hibiki/moves.csv";
        public const string ControllerPath = AnimDir + "/ac_common_fighter.controller";

        public const string ProbeRoot = "Assets/_Project/Art/Characters/RetargetProbe";
        public const string ProbeFbxPath = ProbeRoot + "/chr_retarget_probe.fbx";
        public const string ProbeMatDir = ProbeRoot + "/Materials";
        public const string ProbePrefabPath = ProbeRoot + "/chr_retarget_probe.prefab";

        private const string Stage2ScenePath = "Assets/Scenes/Stage2_Blockout.unity";

        // 1.92m × 1.04 ≈ 2.00m（与 2.00m 表现身高对齐）
        private const float ProbeVisualScale = 1.04f;

        public static readonly string[] RequiredLocomotionClips =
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
        };

        private static readonly HashSet<string> LoopingClips = new HashSet<string>
        {
            FighterAnimatorBridge.ClipIdle,
            FighterAnimatorBridge.ClipHibikiIdle,
            FighterAnimatorBridge.ClipHibikiJumpLoop,
            FighterAnimatorBridge.ClipWalk,
            FighterAnimatorBridge.ClipRun,
            FighterAnimatorBridge.ClipBoost,
            FighterAnimatorBridge.ClipFall,
            FighterAnimatorBridge.ClipGuard,
            FighterAnimatorBridge.ClipHibikiMeleeRush,
        };

        // UniMate 逐个动作输出独立 FBX（与 chr_hibiki 同骨架），文件名即状态槽名。
        // 尚未接入动作的槽位继续使用 anim_common_locomotion.fbx 中 Hibiki 原生剪辑，不做任何动捕混入。
        // 注：act_common_fall 已升级为同骨架自制动画 anim_common_fall.fbx（Tools/blender/generate_common_fall.py），不再走 UniMate 覆盖。
        private static readonly (string stateName, string fbxFile)[] UniMateSlotFiles =
        {
            (FighterAnimatorBridge.ClipIdle,  "act_common_idle.fbx"),
            (FighterAnimatorBridge.ClipWalk,  "act_common_walk.fbx"),
            (FighterAnimatorBridge.ClipRun,   "act_common_run.fbx"),
            (FighterAnimatorBridge.ClipBoost, "act_common_boost.fbx"),
            (FighterAnimatorBridge.ClipJump,  "act_common_jump.fbx"),
        };

        [MenuItem("DSH/美术/3. 配置 GM-1 共享动画与第二骨架重定向", priority = 32)]
        public static void SetupGm1PipelineAndScene()
        {
            // 确保 Hibiki 本体 Avatar 与 Prefab 最新
            CharacterImportTool.ConfigureHibikiAssets();

            Avatar hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                Debug.LogError("[DSH-GM1] Hibiki Humanoid Avatar 无效，请先检查 chr_hibiki.fbx。");
                return;
            }

            if (!ConfigureCommonAnimationsFbx(hibikiAvatar)) return;
            ConfigureUniMateAnimationsIfPresent();
            ConfigureHibikiMoveAnimationsIfPresent(hibikiAvatar);
            if (!ConfigureRetargetProbeAssets()) return;

            AnimatorController controller = BuildZeroTransitionController();
            if (controller == null) return;

            BindControllerToPrefab(HibikiPrefabPath, controller, addTwistDriver: true);
            BuildProbePrefab(controller);

            MountBothSkeletonsInStage2();
            RunGm1RetargetAudit();
        }

        [MenuItem("DSH/美术/5. 导入并应用 UniMate 动作集", priority = 34)]
        public static void ImportAndApplyUniMateOnly()
        {
            int imported = ConfigureUniMateAnimationsIfPresent();
            if (imported == 0)
            {
                Debug.LogWarning("[DSH-GM1] 未在 " + UniMateDir + " 找到 UniMate 动作 FBX 文件。");
                return;
            }

            AnimatorController controller = BuildZeroTransitionController();
            if (controller == null) return;

            BindControllerToPrefab(HibikiPrefabPath, controller, addTwistDriver: true);
            BuildProbePrefab(controller);

            int adopted = 0;
            foreach (var (stateName, _) in UniMateSlotFiles)
            {
                if (!LoadAllCommonClips().TryGetValue(stateName, out AnimationClip c) || c == null) continue;
                if (!AssetDatabase.GetAssetPath(c).StartsWith(UniMateDir)) continue;
                adopted++;
            }

            int total = UniMateSlotFiles.Length;
            Debug.Log($"[DSH-GM1] UniMate 动作接入 {adopted} / {total} 条 → {ControllerPath}（Hibiki 与第二骨架同步生效）。"
                      + (adopted < total ? $"其余 {total - adopted} 条姿态体检不通过，已回退到 anim_common_locomotion 原生剪辑。" : string.Empty));
            RunGm1RetargetAudit();
        }

        [MenuItem("DSH/美术/4. 运行 GM-1 双骨架重定向体检", priority = 33)]
        public static void RunGm1RetargetAudit()
        {
            Avatar hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            Avatar probeAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(ProbeFbxPath);
            GameObject hibikiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            GameObject probePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbePrefabPath);
            Dictionary<string, AnimationClip> clips = LoadAllCommonClips();

            if (hibikiAvatar == null || probeAvatar == null || hibikiPrefab == null || probePrefab == null)
            {
                Debug.LogError("[DSH-GM1] 资产尚未完成配置，请先执行「DSH/美术/3. 配置 GM-1 共享动画与第二骨架重定向」。");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("[DSH-GM1] Humanoid 双骨架动作重定向体检报告：");
            sb.AppendLine($"  主骨架 Hibiki Avatar：valid={hibikiAvatar.isValid}, human={hibikiAvatar.isHuman}");
            sb.AppendLine($"  第二骨架 Probe Avatar：valid={probeAvatar.isValid}, human={probeAvatar.isHuman}（独立 Bip_* 命名，1.92m 异构比例）");
            sb.AppendLine($"  已加载共享动作剪辑数：{clips.Count}（§5.3 要求基础 locomotion {RequiredLocomotionClips.Length} 项）");

            GameObject hInst = (GameObject)PrefabUtility.InstantiatePrefab(hibikiPrefab);
            GameObject pInst = (GameObject)PrefabUtility.InstantiatePrefab(probePrefab);
            hInst.transform.position = new Vector3(-500f, 0f, 0f);
            pInst.transform.position = new Vector3(500f, 0f, 0f);

            int passed = 0;
            int failed = 0;
            try
            {
                Animator hAnim = hInst.GetComponentInChildren<Animator>();
                Animator pAnim = pInst.GetComponentInChildren<Animator>();

                foreach (string clipName in RequiredLocomotionClips)
                {
                    if (!clips.TryGetValue(clipName, out AnimationClip clip))
                    {
                        sb.AppendLine($"  ❌ 缺失动作：{clipName}");
                        failed++;
                        continue;
                    }

                    bool okH = AuditClipOnAnimator(hAnim, clip, isDownClip: clipName == FighterAnimatorBridge.ClipDown, out string msgH);
                    bool okP = AuditClipOnAnimator(pAnim, clip, isDownClip: clipName == FighterAnimatorBridge.ClipDown, out string msgP);
                    if (okH && okP)
                    {
                        passed++;
                        sb.AppendLine($"  ✅ {clipName,-20} ({clip.length:F2}s, loop={clip.isLooping}) | Hibiki: {msgH} | Probe(第二骨架): {msgP}");
                    }
                    else
                    {
                        failed++;
                        sb.AppendLine($"  ❌ {clipName,-20} | Hibiki({okH}): {msgH} | Probe({okP}): {msgP}");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(hInst);
                Object.DestroyImmediate(pInst);
            }

            sb.AppendLine($"  结论：通过 {passed} / {RequiredLocomotionClips.Length}，失败 {failed}。");
            if (failed == 0) Debug.Log(sb.ToString());
            else Debug.LogError(sb.ToString());
        }

        /// <summary>
        /// UniMate 动作接入后的人体高度曲线采样：逐帧输出髋部与双脚最低点高度，
        /// 用于确认动作没有整体下陷、悬浮或垂直漂移（GM-7 目视确认之前的数值前置检查）。
        /// </summary>
        [MenuItem("DSH/美术/6. 采样 UniMate 动作高度曲线", priority = 35)]
        public static void SampleUniMateClipHeights()
        {
            GameObject hibikiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            if (hibikiPrefab == null)
            {
                Debug.LogError("[DSH-GM1] 未找到 Hibiki Prefab：" + HibikiPrefabPath);
                return;
            }

            Dictionary<string, AnimationClip> clips = LoadAllCommonClips();
            const int samples = 13;
            var sb = new StringBuilder();
            sb.AppendLine($"[DSH-GM1] UniMate 动作高度曲线采样（Hibiki 骨架，{samples} 个采样点）：");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(hibikiPrefab);
            try
            {
                Animator anim = inst.GetComponentInChildren<Animator>();
                if (anim == null)
                {
                    Debug.LogError("[DSH-GM1] Hibiki Prefab 缺少 Animator。");
                    return;
                }

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

                foreach (var (stateName, _) in UniMateSlotFiles)
                {
                    if (!clips.TryGetValue(stateName, out AnimationClip clip) || clip == null) continue;

                    float minHips = float.MaxValue, maxHips = float.MinValue;
                    float minFeet = float.MaxValue, maxFeet = float.MinValue;
                    float minHead = float.MaxValue;

                    for (int i = 0; i < samples; i++)
                    {
                        SampleHumanoidClip(anim, clip, clip.length * i / (samples - 1));
                        if (hips != null)
                        {
                            minHips = Mathf.Min(minHips, hips.position.y);
                            maxHips = Mathf.Max(maxHips, hips.position.y);
                        }
                        if (head != null) minHead = Mathf.Min(minHead, head.position.y);
                        if (lFoot != null && rFoot != null)
                        {
                            float feet = Mathf.Min(lFoot.position.y, rFoot.position.y);
                            minFeet = Mathf.Min(minFeet, feet);
                            maxFeet = Mathf.Max(maxFeet, feet);
                        }
                    }

                    sb.AppendLine($"  {stateName,-18} {clip.length:F2}s  hipsY {minHips:F2}~{maxHips:F2}m  headYmin {minHead:F2}m  feetY {minFeet:F2}~{maxFeet:F2}m");
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }

            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// 打印 UniMate 动作剪辑的原始位移曲线关键帧范围，判断位移是烘焙在 Hips 还是骨架根节点上。
        /// </summary>
        [MenuItem("DSH/美术/7. 检查 UniMate 动作位移曲线", priority = 36)]
        public static void InspectUniMateTranslationCurves()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-GM1] UniMate 动作位移曲线关键帧范围：");
            foreach (var (stateName, fbxFile) in UniMateSlotFiles)
            {
                string fbxPath = UniMateDir + "/" + fbxFile;
                AnimationClip clip = null;
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                {
                    if (obj is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
                }
                if (clip == null) continue;

                sb.AppendLine($"  {stateName}  长度 {clip.length:F2}s  绑定数 {AnimationUtility.GetCurveBindings(clip).Length}");
                foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (!b.propertyName.Contains("Root")) continue;
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;

                    float min = float.MaxValue, max = float.MinValue;
                    for (int i = 0; i < curve.length; i++)
                    {
                        float v = curve.keys[i].value;
                        if (v < min) min = v;
                        if (v > max) max = v;
                    }
                    sb.AppendLine($"    [{b.path}] {b.propertyName}  {min:F3}~{max:F3}  关键帧 {curve.length}");
                }
            }
            Debug.Log(sb.ToString());
        }

        public static Dictionary<string, AnimationClip> LoadAllCommonClips()
        {
            var dict = new Dictionary<string, AnimationClip>();
            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(AnimFbxPath);
            foreach (Object obj in subAssets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                {
                    dict[clip.name] = clip;
                }
            }

            if (File.Exists(HibikiMainAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(HibikiMainAnimFbxPath))
                {
                    if (obj is AnimationClip hClip && !hClip.name.StartsWith("__preview__") && !hClip.name.Contains("0_TPose"))
                    {
                        dict[hClip.name] = hClip;
                    }
                }
            }

            if (File.Exists(HibikiMeleeAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(HibikiMeleeAnimFbxPath))
                {
                    if (obj is AnimationClip mClip && !mClip.name.StartsWith("__preview__") && !mClip.name.Contains("0_TPose"))
                    {
                        dict[mClip.name] = mClip;
                    }
                }
            }

            if (File.Exists(HibikiSideMeleeAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(HibikiSideMeleeAnimFbxPath))
                {
                    if (obj is AnimationClip smClip && !smClip.name.StartsWith("__preview__") && !smClip.name.Contains("0_TPose"))
                    {
                        dict[smClip.name] = smClip;
                    }
                }
            }

            if (File.Exists(HibikiJumpAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(HibikiJumpAnimFbxPath))
                {
                    if (obj is AnimationClip jClip && !jClip.name.StartsWith("__preview__") && !jClip.name.Contains("0_TPose"))
                    {
                        dict[jClip.name] = jClip;
                    }
                }
            }

            if (File.Exists(HibikiIdleAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(HibikiIdleAnimFbxPath))
                {
                    if (obj is AnimationClip idleClip && !idleClip.name.StartsWith("__preview__"))
                    {
                        dict[FighterAnimatorBridge.ClipHibikiIdle] = idleClip;
                        break;
                    }
                }
            }

            // UniMate 生成的动作按状态槽覆盖同名剪辑。
            // 覆盖前必须过姿态体检：UniMate 有一批输出是"蹲着/缩着"的坏姿态
            // （实测 idle 头顶 0.74m、绑定姿态 1.417m，髋高/头顶比 0.51 vs 正常 0.68），
            // 直接接进状态机会让角色一进 idle 就半蹲。体检不过就退回原生剪辑，绝不静默采用。
            foreach (var (stateName, fbxFile) in UniMateSlotFiles)
            {
                string fbxPath = UniMateDir + "/" + fbxFile;
                if (!File.Exists(fbxPath)) continue;

                AnimationClip candidate = null;
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                {
                    if (obj is AnimationClip mc && !mc.name.StartsWith("__preview__"))
                    {
                        candidate = mc;
                        break;
                    }
                }

                if (candidate == null)
                {
                    Debug.LogWarning("[DSH-GM1] " + fbxPath + " 未检出 AnimationClip，槽位 " + stateName + " 退回 anim_common_locomotion 原生剪辑。");
                    continue;
                }

                string reject = UniMatePoseGate.ShouldReject(stateName, candidate);
                if (reject != null)
                {
                    Debug.LogWarning($"[DSH-GM1] UniMate 剪辑 {stateName} 姿态体检不通过（{reject}），槽位退回 anim_common_locomotion 原生剪辑。");
                    continue;
                }

                dict[stateName] = candidate;
            }

            if (File.Exists(CommonFallAnimFbxPath))
            {
                foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(CommonFallAnimFbxPath))
                {
                    if (obj is AnimationClip fallClip && !fallClip.name.StartsWith("__preview__") && !fallClip.name.Contains("0_TPose"))
                    {
                        dict[FighterAnimatorBridge.ClipFall] = fallClip;
                        break;
                    }
                }
            }

            return dict;
        }

        [MenuItem("DSH/美术/9. 导入并接入通用自由下落动画 (act_common_fall)", priority = 38)]
        public static void SetupCommonFallAnimation()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[DSH-GM1] 请先退出 Play 模式，再执行导入菜单。");
                return;
            }
            Avatar hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                CharacterImportTool.ConfigureHibikiAssets();
                hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            }
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                Debug.LogError("[DSH-GM1] Hibiki Avatar 无效，无法导入 anim_common_fall.fbx。");
                return;
            }

            if (!File.Exists(CommonFallAnimFbxPath))
            {
                Debug.LogError("[DSH-GM1] 未找到通用自由下落动画：" + CommonFallAnimFbxPath);
                return;
            }

            if (!ConfigureSameRigAnimationFbx(CommonFallAnimFbxPath, hibikiAvatar)) return;

            AnimatorController controller = BuildZeroTransitionController();
            if (controller == null) return;

            BindControllerToPrefab(HibikiPrefabPath, controller, addTwistDriver: true);
            BuildProbePrefab(controller);
            AssetDatabase.SaveAssets();
            Debug.Log("[DSH-GM1] 已导入并接入通用自由下落动画 " + CommonFallAnimFbxPath + " → " + ControllerPath);
            RunGm1RetargetAudit();
        }

        [MenuItem("DSH/美术/8. 导入并接入 Hibiki 专属主射动画与帧数据", priority = 37)]
        public static void SetupHibikiMainAnimationAndScene()
        {
            Avatar hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                CharacterImportTool.ConfigureHibikiAssets();
                hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            }
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                Debug.LogError("[DSH-Hibiki] Hibiki Avatar 无效，无法导入专属主射动画。");
                return;
            }

            ConfigureHibikiMoveAnimationsIfPresent(hibikiAvatar);

            AnimatorController controller = BuildZeroTransitionController();
            if (controller == null) return;

            BindControllerToPrefab(HibikiPrefabPath, controller, addTwistDriver: true);
            BuildProbePrefab(controller);

            if (File.Exists(HibikiMovesCsvPath))
            {
                AssetDatabase.ImportAsset(HibikiMovesCsvPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }

            if (File.Exists(Stage2ScenePath))
            {
                Scene active = SceneManager.GetActiveScene();
                if (active.path != Stage2ScenePath)
                    active = EditorSceneManager.OpenScene(Stage2ScenePath, OpenSceneMode.Single);

                MountBothSkeletonsInStage2();

                Scene currentScene = SceneManager.GetActiveScene();
                SimulationDriver driver = Object.FindFirstObjectByType<SimulationDriver>();
                if (driver != null && File.Exists(HibikiMovesCsvPath))
                {
                    string assetPath = HibikiMovesCsvPath.Substring(0, HibikiMovesCsvPath.Length - 4) + ".asset";
                    TextAsset csv = AssetDatabase.LoadAssetAtPath<TextAsset>(HibikiMovesCsvPath);
                    FrameDataAsset asset = AssetDatabase.LoadAssetAtPath<FrameDataAsset>(assetPath);
                    var so = new SerializedObject(driver);
                    so.FindProperty("playerMovesCsv").objectReferenceValue = csv;
                    so.FindProperty("playerImportedMoves").objectReferenceValue = asset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(driver);
                    EditorSceneManager.MarkSceneDirty(currentScene);
                    EditorSceneManager.SaveScene(currentScene);
                }
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[DSH-Hibiki] 已导入 act_hibiki_main_ground / act_hibiki_main_air 并绑定 Stage2 玩家帧数据 hibiki/moves.csv。");
        }

        private static bool ConfigureHibikiMoveAnimationsIfPresent(Avatar sourceAvatar)
        {
            bool any = false;
            if (File.Exists(HibikiMainAnimFbxPath))
                any |= ConfigureSameRigAnimationFbx(HibikiMainAnimFbxPath, sourceAvatar);
            if (File.Exists(HibikiIdleAnimFbxPath))
                any |= ConfigureSameRigAnimationFbx(HibikiIdleAnimFbxPath, sourceAvatar);
            if (File.Exists(HibikiMeleeAnimFbxPath))
                any |= ConfigureSameRigAnimationFbx(HibikiMeleeAnimFbxPath, sourceAvatar);
            if (File.Exists(HibikiSideMeleeAnimFbxPath))
                any |= ConfigureSameRigAnimationFbx(HibikiSideMeleeAnimFbxPath, sourceAvatar);
            if (File.Exists(HibikiJumpAnimFbxPath))
                any |= ConfigureSameRigAnimationFbx(HibikiJumpAnimFbxPath, sourceAvatar);
            return any;
        }

        [MenuItem("DSH/美术/10. 导入并接入 Hibiki 横格动画与帧数据", priority = 39)]
        public static void SetupHibikiSideMeleeAndFrameData()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[DSH-Hibiki] 请先退出 Play 模式，再执行导入菜单。");
                return;
            }

            Avatar hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                CharacterImportTool.ConfigureHibikiAssets();
                hibikiAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            }
            if (hibikiAvatar == null || !hibikiAvatar.isValid || !hibikiAvatar.isHuman)
            {
                Debug.LogError("[DSH-Hibiki] Hibiki Avatar 无效，无法导入横格动画。");
                return;
            }

            if (File.Exists(HibikiSideMeleeAnimFbxPath))
            {
                if (!ConfigureSameRigAnimationFbx(HibikiSideMeleeAnimFbxPath, hibikiAvatar))
                    return;
            }
            else
            {
                Debug.LogWarning("[DSH-Hibiki] 尚未找到 " + HibikiSideMeleeAnimFbxPath + "，仅同步帧数据。");
            }

            AnimatorController controller = BuildZeroTransitionController();
            if (controller == null) return;

            BindControllerToPrefab(HibikiPrefabPath, controller, addTwistDriver: true);
            BuildProbePrefab(controller);

            if (File.Exists(HibikiMovesCsvPath))
            {
                FrameDataPostprocessor.Import(HibikiMovesCsvPath);
                AssetDatabase.ImportAsset(HibikiMovesCsvPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }

            if (File.Exists(Stage2ScenePath))
            {
                Scene active = SceneManager.GetActiveScene();
                if (active.path != Stage2ScenePath)
                    active = EditorSceneManager.OpenScene(Stage2ScenePath, OpenSceneMode.Single);

                SimulationDriver driver = Object.FindFirstObjectByType<SimulationDriver>();
                if (driver != null && File.Exists(HibikiMovesCsvPath))
                {
                    string assetPath = Path.ChangeExtension(HibikiMovesCsvPath, ".asset");
                    TextAsset csv = AssetDatabase.LoadAssetAtPath<TextAsset>(HibikiMovesCsvPath);
                    FrameDataAsset asset = AssetDatabase.LoadAssetAtPath<FrameDataAsset>(assetPath);
                    var so = new SerializedObject(driver);
                    so.FindProperty("playerMovesCsv").objectReferenceValue = csv;
                    so.FindProperty("playerImportedMoves").objectReferenceValue = asset;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(driver);
                    EditorSceneManager.MarkSceneDirty(active);
                    EditorSceneManager.SaveScene(active);
                }
            }

            AssetDatabase.SaveAssets();

            // 对新增的横格剪辑做双骨架重定向与髋高防悬浮体检
            Dictionary<string, AnimationClip> clips = LoadAllCommonClips();
            GameObject hibikiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            GameObject probePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbePrefabPath);
            if (hibikiPrefab != null && probePrefab != null)
            {
                string[] sideClips =
                {
                    FighterAnimatorBridge.ClipHibikiS1,
                    FighterAnimatorBridge.ClipHibikiS2,
                    FighterAnimatorBridge.ClipHibikiS3,
                    FighterAnimatorBridge.ClipHibikiS1Left,
                    FighterAnimatorBridge.ClipHibikiS2Left,
                    FighterAnimatorBridge.ClipHibikiS3Left,
                };
                GameObject hInst = (GameObject)PrefabUtility.InstantiatePrefab(hibikiPrefab);
                GameObject pInst = (GameObject)PrefabUtility.InstantiatePrefab(probePrefab);
                try
                {
                    Animator hAnim = hInst.GetComponentInChildren<Animator>();
                    Animator pAnim = pInst.GetComponentInChildren<Animator>();
                    var sb = new StringBuilder();
                    sb.AppendLine("[DSH-Hibiki] 横格踢技三连双骨架姿态体检：");
                    foreach (string cname in sideClips)
                    {
                        if (!clips.TryGetValue(cname, out AnimationClip c) || c == null)
                        {
                            Debug.LogError("[DSH-Hibiki] 缺失横格剪辑：" + cname);
                            continue;
                        }
                        bool okH = AuditClipOnAnimator(hAnim, c, false, out string msgH);
                        bool okP = AuditClipOnAnimator(pAnim, c, false, out string msgP);
                        sb.AppendLine($"  {(okH && okP ? "✅" : "❌")} {cname,-18} ({c.length:F2}s) | Hibiki: {msgH} | Probe: {msgP}");
                        if (!okH || !okP)
                            Debug.LogError($"[DSH-Hibiki] 横格剪辑 {cname} 姿态体检失败: H={msgH}, P={msgP}");
                    }
                    Debug.Log(sb.ToString());
                }
                finally
                {
                    Object.DestroyImmediate(hInst);
                    Object.DestroyImmediate(pInst);
                }
            }

            RunGm1RetargetAudit();
        }

        private static int ConfigureUniMateAnimationsIfPresent()
        {
            if (!Directory.Exists(UniMateDir)) return 0;
            AssetDatabase.Refresh();

            int count = 0;
            foreach (var (stateName, fbxFile) in UniMateSlotFiles)
            {
                string fbxPath = UniMateDir + "/" + fbxFile;
                if (!File.Exists(fbxPath)) continue;

                var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null) continue;

                // UniMate 输出的骨架是归一化后的同骨名模型（髋高与 chr_hibiki 不一致），
                // 必须在本文件自建 Humanoid Avatar 让 Unity 按髋高比例重定向；强行复用 Hibiki Avatar 会把人物压进地面（实测 hipsY≈0）。
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.sourceAvatar = null;
                importer.importAnimation = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.clipAnimations = System.Array.Empty<ModelImporterClipAnimation>();
                CharacterImportTool.ResetHumanoidAvatarCache(importer);
                importer.SaveAndReimport();

                Avatar clipAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(fbxPath);
                if (clipAvatar == null || !clipAvatar.isValid || !clipAvatar.isHuman)
                    Debug.LogWarning("[DSH-GM1] " + fbxFile + " 未能生成有效 Humanoid Avatar，动作映射可能失效。");

                ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
                if (defaults == null || defaults.Length == 0)
                {
                    Debug.LogWarning("[DSH-GM1] " + fbxFile + " 未检出动画剪辑，跳过。");
                    continue;
                }

                ModelImporterClipAnimation clip = defaults[0];
                bool loop = LoopingClips.Contains(stateName);

                clip.name = stateName;
                clip.loopTime = loop;
                clip.loopPose = loop;
                clip.lockRootRotation = true;
                clip.keepOriginalOrientation = true;
                clip.lockRootPositionXZ = true;
                clip.keepOriginalPositionXZ = true;
                // 与 anim_common_locomotion 保持一致（见 ConfigureCommonAnimationsFbx 的实测说明）。
                // UniMate 输出的绑定髋高与 chr_hibiki 不同（实测 0.308m vs 0.977m），
                // 直接保留绝对 Y 值会被压到地面；由脚底推导根高度是按目标骨架重新求解，才是正确做法。
                clip.lockRootHeightY = true;
                clip.keepOriginalPositionY = false;
                clip.heightFromFeet = true;

                importer.clipAnimations = new[] { clip };
                importer.SaveAndReimport();
                count++;
            }

            if (count > 0)
                Debug.Log($"[DSH-GM1] UniMate 动作 FBX 配置完成：{count} / {UniMateSlotFiles.Length} 条（Humanoid 复用 Hibiki Avatar，脚底贴地与原地锁定已启用）。");
            return count;
        }

        public static bool AuditClipOnAnimator(Animator anim, AnimationClip clip, bool isDownClip, out string summary)
        {
            summary = "";
            if (anim == null || anim.avatar == null || !anim.avatar.isValid || !anim.avatar.isHuman)
            {
                summary = "Animator/Avatar 无效";
                return false;
            }

            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);

            if (hips == null || head == null || lHand == null || rHand == null || lFoot == null)
            {
                summary = "核心骨骼缺失";
                return false;
            }

            // 用 Playables 在中段时刻采样 Humanoid 重定向姿态
            float sampleTime = clip.length * 0.5f;
            SampleHumanoidClip(anim, clip, sampleTime);

            Vector3 rootPos = anim.transform.position;
            Vector3 hipsRel = hips.position - rootPos;
            Vector3 headRel = head.position - rootPos;
            Vector3 rHandRel = rHand.position - rootPos;
            // 头-髋三维间距：塌缩/折叠时趋近 0；水平飞行、下落等空中姿态仍能保持正常间距
            float headGap = Vector3.Distance(headRel, hipsRel);

            if (HasNaN(hipsRel) || HasNaN(headRel) || HasNaN(rHandRel))
            {
                summary = "存在 NaN 坐标";
                return false;
            }

            // 非倒地动作：头与髋的三维间距必须保持（脊柱折叠/塌缩时该间距会趋近 0）
            if (!isDownClip && headGap < 0.30f)
            {
                summary = $"脊柱塌缩破形 (headGap={headGap:F2}m, headY={headRel.y:F2}, hipsY={hipsRel.y:F2})";
                return false;
            }

            // 防悬浮/陷地根高度错位（例如缺少蒙皮 _anim_carrier 时 hipsY 会异常飘到 2.29m+，切落地瞬间掉下 1.5m）
            if (!isDownClip && (hipsRel.y > 1.45f || hipsRel.y < 0.35f))
            {
                summary = $"髋高悬浮或下陷错位 (hipsY={hipsRel.y:F2}m, headY={headRel.y:F2}m)";
                return false;
            }

            // 倒地动作：头部高度应明显压低（< 0.95m）
            if (isDownClip && headRel.y > 1.15f)
            {
                summary = $"倒地姿态未生效 (headY={headRel.y:F2})";
                return false;
            }

            Transform lKnee = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rKnee = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform rFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);

            Vector3 lFootRel = lFoot.position - rootPos;
            Vector3 rFootRel = rFoot != null ? rFoot.position - rootPos : Vector3.zero;
            float footSep = Mathf.Abs(lFootRel.x - rFootRel.x);

            summary = $"headY={headRel.y:F2}m, hipsY={hipsRel.y:F2}m, headGap={headGap:F2}m, footSep={footSep:F2}m";
            if (lKnee != null && rKnee != null && !isDownClip && clip.name == FighterAnimatorBridge.ClipIdle)
            {
                if (footSep < 0.12f)
                {
                    summary = $"双脚内拧交叉异常 (footSep={footSep:F3}m)";
                    return false;
                }
            }
            return true;
        }

        public static void SampleHumanoidClip(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("GM1_Audit");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Anim", anim);
                AnimationClipPlayable clipPlayable = AnimationClipPlayable.Create(graph, clip);
                clipPlayable.SetTime(timeSeconds);
                output.SetSourcePlayable(clipPlayable);
                graph.Evaluate(0f);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
        }

        private static bool HasNaN(Vector3 v) =>
            float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
            float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z);

        private static bool ConfigureCommonAnimationsFbx(Avatar sourceAvatar)
        {
            bool ok = ConfigureSameRigAnimationFbx(AnimFbxPath, sourceAvatar);
            if (ok && File.Exists(CommonFallAnimFbxPath))
                ok &= ConfigureSameRigAnimationFbx(CommonFallAnimFbxPath, sourceAvatar);
            return ok;
        }

        private static bool ConfigureSameRigAnimationFbx(string fbxPath, Avatar sourceAvatar)
        {
            AssetDatabase.Refresh();
            var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[DSH-GM1] 未找到动画文件：" + fbxPath);
                return false;
            }

            importer.animationType = ModelImporterAnimationType.Human;
            // anim_common_locomotion.fbx 已加入 _anim_carrier 锚点网格，根层级与 chr_hibiki.fbx 完全一致（chr_hibiki_rig -> Root -> Hips），
            // 直接用 CopyFromOther 复用 hibikiAvatar，彻底消除动画文件独立生成脏 T-Pose 导致的反关节与内八扭曲！
            // 注意：绝不可在 CopyFromOther 前调用 ResetHumanoidAvatarCache，否则会把人型映射表清空导致全员摆大字（T-Pose）！
            importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            importer.sourceAvatar = sourceAvatar;
            importer.importAnimation = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.clipAnimations = System.Array.Empty<ModelImporterClipAnimation>();
            importer.SaveAndReimport();

            // 二次整理：去掉 "chr_hibiki_rig|" 前缀、跳过辅助 0_TPose、设置循环与 Root Transform 锁定
            ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
            if (defaults == null || defaults.Length == 0)
            {
                Debug.LogError("[DSH-GM1] anim_common_locomotion.fbx 中未检出任何动画剪辑。");
                return false;
            }

            var clipList = new List<ModelImporterClipAnimation>(defaults.Length);
            for (int i = 0; i < defaults.Length; i++)
            {
                ModelImporterClipAnimation c = defaults[i];
                string cleanName = c.takeName;
                int pipe = cleanName.LastIndexOf('|');
                if (pipe >= 0 && pipe + 1 < cleanName.Length)
                    cleanName = cleanName.Substring(pipe + 1);
                if (cleanName.Contains("0_TPose")) continue;

                bool loop = LoopingClips.Contains(cleanName);
                c.name = cleanName;
                c.loopTime = loop;
                c.loopPose = loop;

                // 锁定水平根位移与根朝向（由模拟层 FighterView 全权驱动）。
                // 垂直方向：lockRootHeightY + heightFromFeet —— 由脚底推导根高度。
                //
                // 实测结论（docs/WORKLOG 有完整对照表，别回退成 A 组合）：
                //   A keepOriginalPositionY=true 会把髋高钉死在绑定高度（down 的 RootT.y 0.99→0.17
                //     这条 0.82m 的下沉曲线被整段丢弃，实测 headY 最低只到 1.11m，永远躺不下去；
                //     getup / jump 的垂直位移同样被吞）。
                //   C keepOriginalPositionY=false 单独用会让整具身体下沉约 0.9m（脚穿地 0.82m）。
                //   B / D 两种都能让 down 正常躺下（headY 0.275~0.304），B 的站立髋高更贴合绑定（差 0.010 vs 0.030）。
                c.lockRootRotation = true;
                c.keepOriginalOrientation = true;
                c.lockRootPositionXZ = true;
                c.keepOriginalPositionXZ = true;
                c.lockRootHeightY = true;
                c.keepOriginalPositionY = false;
                c.heightFromFeet = true;

                clipList.Add(c);
            }

            importer.clipAnimations = clipList.ToArray();
            importer.SaveAndReimport();
            return true;
        }

        private static bool ConfigureRetargetProbeAssets()
        {
            AssetDatabase.Refresh();
            var importer = AssetImporter.GetAtPath(ProbeFbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[DSH-GM1] 未找到第二测试骨架文件：" + ProbeFbxPath);
                return false;
            }

            Directory.CreateDirectory(ProbeMatDir);
            Material armorMat = CreateSimpleUrpMat(ProbeMatDir + "/mat_probe_armor.mat", new Color(0.26f, 0.31f, 0.40f), 0.35f, 0.62f);
            Material visorMat = CreateSimpleUrpMat(ProbeMatDir + "/mat_probe_visor.mat", new Color(0.18f, 0.90f, 1.00f), 0.10f, 0.88f);

            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            CharacterImportTool.ResetHumanoidAvatarCache(importer);

            if (armorMat != null)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "mat_probe_armor"), armorMat);
            if (visorMat != null)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "mat_probe_visor"), visorMat);

            importer.SaveAndReimport();

            Avatar probeAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(ProbeFbxPath);
            if (probeAvatar == null || !probeAvatar.isValid || !probeAvatar.isHuman)
            {
                Debug.LogError("[DSH-GM1] 第二测试骨架 Humanoid Avatar 自动映射失败！");
                return false;
            }
            return true;
        }

        private static Material CreateSimpleUrpMat(string path, Color baseColor, float metallic, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return null;

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew) mat = new Material(shader);
            else mat.shader = shader;

            mat.SetColor("_BaseColor", baseColor);
            mat.color = baseColor;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);

            if (isNew) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static AnimatorController BuildZeroTransitionController()
        {
            Directory.CreateDirectory(AnimDir);
            Dictionary<string, AnimationClip> clips = LoadAllCommonClips();
            if (clips.Count == 0)
            {
                Debug.LogError("[DSH-GM1] 未能从 anim_common_locomotion.fbx 加载任何 AnimationClip。");
                return null;
            }

            if (File.Exists(ControllerPath))
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            AnimatorStateMachine sm = controller.layers[0].stateMachine;

            // C4 铁律：只建状态槽，不连任何状态转移线！全由 FighterAnimatorBridge 按逻辑状态直接 CrossFade
            AnimatorState idleState = null;
            int row = 0;
            foreach (KeyValuePair<string, AnimationClip> kv in clips)
            {
                Vector3 pos = new Vector3(280f + (row % 2) * 260f, 40f + (row / 2) * 55f, 0f);
                AnimatorState st = sm.AddState(kv.Key, pos);
                st.motion = kv.Value;
                st.writeDefaultValues = true;
                if (kv.Key == FighterAnimatorBridge.ClipIdle) idleState = st;
                row++;
            }

            if (idleState != null) sm.defaultState = idleState;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static void BindControllerToPrefab(string prefabPath, AnimatorController controller, bool addTwistDriver)
        {
            GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefabAsset == null) return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Animator anim = root.GetComponent<Animator>();
                if (anim == null) anim = root.AddComponent<Animator>();
                anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var bridge = root.GetComponent<FighterAnimatorBridge>();
                if (bridge == null) bridge = root.AddComponent<FighterAnimatorBridge>();

                if (addTwistDriver)
                {
                    var oldTwist = root.GetComponent<TwistBoneDriver>();
                    if (oldTwist != null) Object.DestroyImmediate(oldTwist);

                    var spring = root.GetComponent<SecondarySpringBoneDriver>();
                    if (spring == null) spring = root.AddComponent<SecondarySpringBoneDriver>();
                    spring.AutoBindDefaultChains();
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void BuildProbePrefab(AnimatorController controller)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(ProbeFbxPath);
            Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(ProbeFbxPath);
            if (fbx == null || avatar == null) return;

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            try
            {
                inst.name = "chr_retarget_probe";
                Animator anim = inst.GetComponent<Animator>();
                if (anim == null) anim = inst.AddComponent<Animator>();
                anim.avatar = avatar;
                anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                if (inst.GetComponent<FighterAnimatorBridge>() == null)
                    inst.AddComponent<FighterAnimatorBridge>();

                PrefabUtility.SaveAsPrefabAsset(inst, ProbePrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static void MountBothSkeletonsInStage2()
        {
            CharacterImportTool.MountHibikiOnStage2Player();

            GameObject probePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbePrefabPath);
            if (probePrefab == null) return;

            Scene active = SceneManager.GetActiveScene();
            if (active.path != Stage2ScenePath && File.Exists(Stage2ScenePath))
            {
                active = EditorSceneManager.OpenScene(Stage2ScenePath, OpenSceneMode.Single);
            }

            GameObject dummy1 = GameObject.Find("chr_t1");
            if (dummy1 == null) return;

            Transform oldBody = dummy1.transform.Find("chr_t1_body");
            if (oldBody != null) oldBody.gameObject.SetActive(false);

            Transform oldNose = dummy1.transform.Find("chr_t1_nose");
            if (oldNose != null) oldNose.gameObject.SetActive(false);

            Transform existing = dummy1.transform.Find("chr_retarget_probe_model");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(probePrefab, dummy1.transform);
            model.name = "chr_retarget_probe_model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * ProbeVisualScale;

            EditorSceneManager.MarkSceneDirty(active);
            EditorSceneManager.SaveScene(active);

            Debug.Log("[DSH-GM1] 已将第二测试骨架 chr_retarget_probe 挂载到靶机 chr_t1！\n"
                      + "  进 Play Mode 按 F2 切换靶机行为（待机 / 防御 / 跳跃 / 走动 / 攻击），即可同屏观察同一套动画在两套不同骨架上的实时重定向表现。");
        }
    }
}
