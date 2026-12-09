#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using DSH.Presentation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 阶段 M 门槛 GM-1 自动化验收测试：
    ///   1. 主骨架（chr_hibiki）与异构第二测试骨架（chr_retarget_probe，不同骨名 Bip_* 与 1.92m 比例）均具备有效 Humanoid Avatar。
    ///   2. §5.3 要求的 14 项基础 locomotion 动画全部存在，且 AnimatorController 保持 0 条状态转移线（C4 铁律）。
    ///   3. 全套 14 项基础动作重定向到第二测试骨架采样时不发生 NaN、脊柱翻转或塌缩破形，且骨骼相对 T-pose 真实产生运动。
    /// </summary>
    public class Gm1HumanoidRetargetTests
    {
        private const string HibikiFbxPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.fbx";
        private const string ProbeFbxPath = "Assets/_Project/Art/Characters/RetargetProbe/chr_retarget_probe.fbx";
        private const string ProbePrefabPath = "Assets/_Project/Art/Characters/RetargetProbe/chr_retarget_probe.prefab";
        private const string AnimFbxPath = "Assets/_Project/Art/Animations/Common/anim_common_locomotion.fbx";
        private const string ControllerPath = "Assets/_Project/Art/Animations/Common/ac_common_fighter.controller";

        private static readonly string[] RequiredLocomotionClips =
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

        [Test]
        public void BothSkeletonsHaveValidDistinctHumanoidAvatars()
        {
            Avatar hibiki = AssetDatabase.LoadAssetAtPath<Avatar>(HibikiFbxPath);
            Avatar probe = AssetDatabase.LoadAssetAtPath<Avatar>(ProbeFbxPath);

            Assert.IsNotNull(hibiki, "主骨架 chr_hibiki.fbx 必须生成 Avatar（先执行 DSH/美术/3）");
            Assert.IsNotNull(probe, "第二测试骨架 chr_retarget_probe.fbx 必须生成 Avatar（先执行 DSH/美术/3）");
            Assert.IsTrue(hibiki.isValid && hibiki.isHuman, "Hibiki Avatar 必须是有效 Humanoid");
            Assert.IsTrue(probe.isValid && probe.isHuman, "第二骨架 Probe Avatar 必须是有效 Humanoid");

            var hibikiImporter = (ModelImporter)AssetImporter.GetAtPath(HibikiFbxPath);
            var probeImporter = (ModelImporter)AssetImporter.GetAtPath(ProbeFbxPath);

            Assert.GreaterOrEqual(hibikiImporter.humanDescription.human.Length, 15, "Hibiki 必选 15 根核心骨骼齐全");
            Assert.GreaterOrEqual(probeImporter.humanDescription.human.Length, 15, "Probe 必选 15 根核心骨骼齐全");

            string hibikiHips = FindMappedBone(hibikiImporter, "Hips");
            string probeHips = FindMappedBone(probeImporter, "Hips");
            Assert.AreNotEqual(hibikiHips, probeHips, "第二测试骨架必须采用不同的骨骼命名体系以验证真正的跨骨架重定向");
        }

        [Test]
        public void SharedControllerHasAllFourteenLocomotionClipsAndZeroTransitionsForC4()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller, "必须生成共享 AnimatorController：" + ControllerPath);

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            Assert.AreEqual(0, sm.anyStateTransitions.Length, "C4 铁律：禁止 AnyState 逻辑状态转移线");

            var stateNames = new HashSet<string>();
            foreach (ChildAnimatorState child in sm.states)
            {
                stateNames.Add(child.state.name);
                Assert.AreEqual(0, child.state.transitions.Length,
                    "C4 铁律：状态 " + child.state.name + " 禁止携带逻辑转移线，必须由 FighterAnimatorBridge 纯函数驱动");
                Assert.IsNotNull(child.state.motion, "状态 " + child.state.name + " 必须绑定有效 AnimationClip");
            }

            foreach (string required in RequiredLocomotionClips)
            {
                Assert.IsTrue(stateNames.Contains(required), "§5.3 缺少必选基础 locomotion 动作状态：" + required);
            }
        }

        [Test]
        public void AllFourteenLocomotionClipsRetargetToSecondSkeletonWithoutDeformation()
        {
            GameObject probePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbePrefabPath);
            Assert.IsNotNull(probePrefab, "必须生成第二测试骨架 Prefab：" + ProbePrefabPath);

            var clips = new Dictionary<string, AnimationClip>();
            foreach (Object obj in AssetDatabase.LoadAllAssetsAtPath(AnimFbxPath))
            {
                if (obj is AnimationClip c && !c.name.StartsWith("__preview__"))
                    clips[c.name] = c;
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(probePrefab);
            try
            {
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;
                Animator anim = inst.GetComponentInChildren<Animator>();
                Assert.IsNotNull(anim);

                Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Assert.IsNotNull(hips);
                Assert.IsNotNull(head);
                Assert.IsNotNull(rHand);

                // 记录 T-pose 下右手相对髋部位置，确认重定向后手部确实脱离了水平 T-pose
                Vector3 tPoseHandRel = rHand.position - hips.position;

                foreach (string clipName in RequiredLocomotionClips)
                {
                    Assert.IsTrue(clips.TryGetValue(clipName, out AnimationClip clip), "缺少剪辑：" + clipName);
                    SampleClip(anim, clip, clip.length * 0.5f);

                    Vector3 hipsPos = hips.position;
                    Vector3 headPos = head.position;
                    Vector3 handRel = rHand.position - hipsPos;

                    Assert.IsFalse(float.IsNaN(headPos.x) || float.IsNaN(headPos.y) || float.IsNaN(headPos.z),
                        clipName + " 重定向出现 NaN");

                    if (clipName == FighterAnimatorBridge.ClipDown)
                    {
                        Assert.Less(headPos.y, 1.15f, "down 倒地动作重定向后头部必须压低");
                    }
                    else
                    {
                        Assert.Greater(headPos.y, hipsPos.y + 0.30f,
                            clipName + " 重定向后脊柱不可翻转或塌缩破形");
                    }

                    Assert.Greater(Vector3.Distance(handRel, tPoseHandRel), 0.10f,
                        clipName + " 重定向后手部未脱离原始 T-pose（动作未生效）");
                }
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        private static string FindMappedBone(ModelImporter importer, string humanName)
        {
            foreach (HumanBone hb in importer.humanDescription.human)
            {
                if (hb.humanName == humanName) return hb.boneName;
            }
            return null;
        }

        private static void SampleClip(Animator anim, AnimationClip clip, float timeSeconds)
        {
            PlayableGraph graph = PlayableGraph.Create("GM1_Test");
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
#endif
