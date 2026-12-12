#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using DSH.Presentation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 动作来源守卫（GM-2 / GM-7 前置约束）：
    ///   角色状态机的全部动画必须来自同骨架自制动作（anim_common_locomotion.fbx）与 UniMate 同骨架生成动作，
    ///   严禁任何第三方动捕素材（Mixamo / X_Bot_*）回流进产线。
    ///   一旦有人把动捕 FBX 放回工程或接进控制器，本测试直接失败。
    /// </summary>
    public class AnimationSourceGuardTests
    {
        private const string CommonDir = "Assets/_Project/Art/Animations/Common";
        private const string HibikiDir = "Assets/_Project/Art/Animations/Hibiki";
        private const string UniMateDir = "Assets/_Project/Art/Animations/Common/UniMate";
        private const string ControllerPath = "Assets/_Project/Art/Animations/Common/ac_common_fighter.controller";

        private static readonly string[] BannedPathFragments =
        {
            "Mixamo",
            "X_Bot_",
            "mixamo",
        };

        [Test]
        public void NoMotionCaptureAssetsExistInProject()
        {
            Assert.IsFalse(AssetDatabase.IsValidFolder("Assets/_Project/Art/Animations/Mixamo"),
                "已决定彻底放弃动捕：Assets/_Project/Art/Animations/Mixamo 不得存在。");

            string[] guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { "Assets/_Project/Art" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (string banned in BannedPathFragments)
                {
                    Assert.IsFalse(path.Contains(banned),
                        "动捕素材回流：" + path + "（禁止 " + banned + "）");
                }
            }
        }

        [Test]
        public void AllControllerClipsComeFromSelfAuthoredOrUniMateSources()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller, "必须存在共享控制器：" + ControllerPath);

            var clips = new List<AnimationClip>();
            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            foreach (ChildAnimatorState child in sm.states)
            {
                AnimationClip clip = child.state.motion as AnimationClip;
                Assert.IsNotNull(clip, "状态 " + child.state.name + " 必须绑定 AnimationClip");
                clips.Add(clip);
            }

            Assert.Greater(clips.Count, 0, "控制器内必须有动画状态槽");

            foreach (AnimationClip clip in clips)
            {
                string path = AssetDatabase.GetAssetPath(clip);
                Assert.IsTrue(
                    path.StartsWith(CommonDir) || path.StartsWith(HibikiDir),
                    "状态槽 " + clip.name + " 的剪辑来源必须在 " + CommonDir + " 或 " + HibikiDir + " 内，实际：" + path);

                foreach (string banned in BannedPathFragments)
                {
                    Assert.IsFalse(path.Contains(banned),
                        "状态槽 " + clip.name + " 引用了动捕素材：" + path);
                }

                if (path.StartsWith(UniMateDir))
                {
                    Assert.IsTrue(File.Exists(path),
                        "UniMate 剪辑文件必须真实存在：" + path);
                }
            }
        }

        [Test]
        public void NoAnimatorStateTransitionsAddedToController()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller);

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            Assert.AreEqual(0, sm.anyStateTransitions.Length,
                "C4：Animator 只做表现，禁止 AnyState 逻辑转移");
            Assert.AreEqual(0, sm.entryTransitions.Length,
                "C4：禁止 Entry 连线，状态由 FighterAnimatorBridge 直接 CrossFade");

            foreach (ChildAnimatorState child in sm.states)
            {
                Assert.AreEqual(0, child.state.transitions.Length,
                    "C4：状态 " + child.state.name + " 禁止携带逻辑转移线");
            }
        }

        [Test]
        public void HibikiIdleSolesStayOnTheGround()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab");
            GameObject fighter = Object.Instantiate(prefab);
            var baked = new Mesh();
            try
            {
                Animator animator = fighter.GetComponentInChildren<Animator>();
                var body = System.Array.Find(fighter.GetComponentsInChildren<SkinnedMeshRenderer>(),
                    renderer => renderer.name == "chr_hibiki_body");
                Assert.IsNotNull(body);
                animator.Rebind();
                int state = Animator.StringToHash("Base Layer." + FighterAnimatorBridge.ClipHibikiIdle);
                Assert.IsTrue(animator.HasState(0, state));
                for (int i = 0; i < 8; i++)
                {
                    animator.Play(state, 0, i / 8f);
                    animator.Update(0f);
                    Assert.AreEqual(state, animator.GetCurrentAnimatorStateInfo(0).fullPathHash);
                    body.BakeMesh(baked);
                    float lowest = float.PositiveInfinity;
                    foreach (Vector3 vertex in baked.vertices)
                    {
                        Vector3 local = fighter.transform.InverseTransformPoint(body.transform.TransformPoint(vertex));
                        lowest = Mathf.Min(lowest, local.y);
                    }
                    Assert.That(lowest, Is.InRange(-0.025f, 0.025f), "Idle sole height, sample " + i);
                }
            }
            finally
            {
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(fighter);
            }
        }

        [Test]
        public void EveryBridgeClipConstantHasAControllerState()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller);

            var stateNames = new HashSet<string>();
            foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states)
                stateNames.Add(child.state.name);

            string[] required =
            {
                FighterAnimatorBridge.ClipIdle, FighterAnimatorBridge.ClipWalk, FighterAnimatorBridge.ClipRun,
                FighterAnimatorBridge.ClipBoost, FighterAnimatorBridge.ClipStep, FighterAnimatorBridge.ClipJump,
                FighterAnimatorBridge.ClipFall, FighterAnimatorBridge.ClipLand, FighterAnimatorBridge.ClipHit,
                FighterAnimatorBridge.ClipHitstun, FighterAnimatorBridge.ClipDown, FighterAnimatorBridge.ClipGetUp,
                FighterAnimatorBridge.ClipGuard, FighterAnimatorBridge.ClipAwaken, FighterAnimatorBridge.ClipShoot,
                FighterAnimatorBridge.ClipSlash, FighterAnimatorBridge.ClipHibikiIdle, FighterAnimatorBridge.ClipHibikiMainGround, FighterAnimatorBridge.ClipHibikiMainAir,
                FighterAnimatorBridge.ClipHibikiMeleeRush, FighterAnimatorBridge.ClipHibikiN1,
                FighterAnimatorBridge.ClipHibikiN2, FighterAnimatorBridge.ClipHibikiN3,
                FighterAnimatorBridge.ClipHibikiJumpStart, FighterAnimatorBridge.ClipHibikiJumpLoop,
                FighterAnimatorBridge.ClipHibikiS1, FighterAnimatorBridge.ClipHibikiS2, FighterAnimatorBridge.ClipHibikiS3,
                FighterAnimatorBridge.ClipHibikiS1Left, FighterAnimatorBridge.ClipHibikiS2Left, FighterAnimatorBridge.ClipHibikiS3Left,
            };

            foreach (string name in required)
                Assert.IsTrue(stateNames.Contains(name),
                    "FighterAnimatorBridge 会请求状态 " + name + "，但控制器内无此槽位（运行时会静默失败）");
        }

        [TestCase(FighterAnimatorBridge.ClipHibikiS1, 40)]
        [TestCase(FighterAnimatorBridge.ClipHibikiS1Left, 40)]
        [TestCase(FighterAnimatorBridge.ClipHibikiS2, 46)]
        [TestCase(FighterAnimatorBridge.ClipHibikiS2Left, 46)]
        [TestCase(FighterAnimatorBridge.ClipHibikiS3, 52)]
        [TestCase(FighterAnimatorBridge.ClipHibikiS3Left, 52)]
        public void HibikiKickClipMatchesExport(string stateName, int frames)
        {
            AssertHibikiExport(stateName, frames, false, "anim_hibiki_side_melee.fbx");
        }

        [TestCase(FighterAnimatorBridge.ClipHibikiJumpStart, 10, false)]
        [TestCase(FighterAnimatorBridge.ClipHibikiJumpLoop, 42, true)]
        public void HibikiJumpClipMatchesExport(string stateName, int frames, bool loop)
        {
            AssertHibikiExport(stateName, frames, loop, "anim_hibiki_jump.fbx");
        }

        private static void AssertHibikiExport(string stateName, int frames, bool loop, string file)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller);
            var state = System.Array.Find(controller.layers[0].stateMachine.states,
                child => child.state.name == stateName).state;
            Assert.IsNotNull(state);
            var clip = state.motion as AnimationClip;
            Assert.IsNotNull(clip);
            Assert.AreEqual(HibikiDir + "/" + file, AssetDatabase.GetAssetPath(clip));
            Assert.AreEqual(stateName, clip.name);
            Assert.IsTrue(clip.humanMotion);
            Assert.AreEqual(loop, clip.isLooping);
            Assert.AreEqual(frames / 60f, clip.length, 0.001f);
        }

        [Test]
        public void CommonFallClipUsesSelfAuthoredFbxAndLoopsCleanly()
        {
            const string expectedPath = CommonDir + "/anim_common_fall.fbx";
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            Assert.IsNotNull(controller);

            AnimationClip fallClip = null;
            foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states)
            {
                if (child.state.name == FighterAnimatorBridge.ClipFall)
                {
                    fallClip = child.state.motion as AnimationClip;
                    break;
                }
            }

            Assert.IsNotNull(fallClip, "控制器缺少 act_common_fall 剪辑");
            Assert.AreEqual(
                expectedPath,
                AssetDatabase.GetAssetPath(fallClip),
                "act_common_fall 应指向自制同骨架 anim_common_fall.fbx（请在 Unity 执行菜单 DSH/美术/9. 导入并接入通用自由下落动画）");
            Assert.IsTrue(fallClip.isLooping, "act_common_fall 必须为循环剪辑");
            Assert.That(fallClip.length, Is.InRange(0.95f, 1.05f), "act_common_fall 循环周期应约 1.0s");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab");
            GameObject fighter = Object.Instantiate(prefab);
            try
            {
                fighter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                fighter.transform.localScale = Vector3.one;
                Animator animator = fighter.GetComponentInChildren<Animator>();
                animator.Rebind();
                int state = Animator.StringToHash("Base Layer." + FighterAnimatorBridge.ClipFall);
                Assert.IsTrue(animator.HasState(0, state));
                animator.Play(state, 0, 0.25f);
                animator.Update(0f);

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Assert.IsNotNull(hips);
                float hipsY = hips.position.y - animator.transform.position.y;
                Assert.That(hipsY, Is.InRange(0.65f, 1.25f),
                    "act_common_fall 髋高不得悬浮错位（缺少蒙皮 _anim_carrier 时曾飘到 2.29m）");
            }
            finally
            {
                Object.DestroyImmediate(fighter);
            }
        }
    }
}
#endif
