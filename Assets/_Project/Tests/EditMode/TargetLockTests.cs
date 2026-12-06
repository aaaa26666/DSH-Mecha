using System;
using System.Collections.Generic;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 锁定系统（`S7` / `G2-8` 的**断言部分**）。
    ///
    /// `G2-8` 的原文是「锁定切换 2 目标无卡顿无丢失；目标死亡自动平滑切换」——
    /// 这里能验的是"有没有丢、切没切对、切了几次"；"卡不卡、平滑不平滑"只能上机 + 录屏。
    ///
    /// 刻意不验的东西：切换过程的视觉观感、指示框位置、手柄手感（`G2-12`）。
    /// </summary>
    public class TargetLockTests
    {
        private static SimWorld World(SimConfig cfg, float playerFacing, params Vec2[] others)
        {
            var world = new SimWorld(cfg);
            world.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, playerFacing);
            for (int i = 0; i < others.Length; i++)
                world.AddFighter(TestMovesets.Standard(), 2000, others[i], 0f);
            world.EnableLockOn();
            return world;
        }

        private static SimWorld World(params Vec2[] others) => World(TestMovesets.Config(), 0f, others);

        /// <summary>玩家输入 + 其余机体空输入。</summary>
        private static InputFrame[] Inputs(InputFrame player, int fighterCount)
        {
            var frames = new InputFrame[fighterCount];
            for (int i = 0; i < fighterCount; i++) frames[i] = InputFrame.Empty(player.Tick);
            frames[0] = player;
            return frames;
        }

        private static InputFrame Press(int tick, InputButtons button) =>
            TestMovesets.Frame(tick, button, button);

        private static InputFrame Empty(int tick) => InputFrame.Empty(tick);

        // ---------------------------------------------------------------- 强制锁定

        [Test]
        public void LockIsForcedOnTheVeryFirstFrame()
        {
            SimWorld w = World(new Vec2(12f, 0f), new Vec2(20f, 20f));

            w.Step(Inputs(Empty(0), 3));

            Assert.IsTrue(w.LockOf(0).HasTarget, "只要有可选目标就必须有锁定目标（强制锁定）");
            Assert.AreEqual(1, w.LockOf(0).TargetIndex, "正前 12m 的目标优先于斜后 28m 的目标");
            Assert.IsTrue(w.Fighters[0].HasLockTarget);
        }

        [Test]
        public void AloneInTheWorldHasNoTarget()
        {
            var w = new SimWorld(TestMovesets.Config());
            w.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f);
            w.EnableLockOn();

            w.Step(Inputs(Empty(0), 1));

            Assert.IsFalse(w.LockOf(0).HasTarget);
            Assert.IsFalse(w.Fighters[0].HasLockTarget, "没目标时机体回到「朝向随移动」");
        }

        [Test]
        public void LockStateIsNotPresentUntilEnabled()
        {
            var w = new SimWorld(TestMovesets.Config());
            w.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f);
            w.AddFighter(TestMovesets.Standard(), 2000, new Vec2(12f, 0f), 0f);

            Assert.IsFalse(w.LockEnabled);
            Assert.IsNull(w.LockOf(0), "没接线就没有锁定状态（显式接线，不是自动开）");
        }

        [Test]
        public void TeammatesAreNotLockable()
        {
            var w = new SimWorld(TestMovesets.Config());
            w.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f, team: 0);
            w.AddFighter(TestMovesets.Standard(), 2000, new Vec2(5f, 0f), 0f, team: 0);   // 队友，更近
            w.AddFighter(TestMovesets.Standard(), 2000, new Vec2(-20f, 0f), 0f, team: 1); // 敌人，更远
            w.EnableLockOn();

            w.Step(Inputs(Empty(0), 3));

            Assert.AreEqual(2, w.LockOf(0).TargetIndex, "队友不可锁，哪怕更近更正（2v2 预留）");
        }

        // ---------------------------------------------------------------- 切换

        [Test]
        public void SwitchCyclesBetweenTwoTargetsWithoutEmptying()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));
            w.Step(Inputs(Empty(0), 3));

            int first = w.LockOf(0).TargetIndex;
            Assert.AreEqual(1, first);
            Assert.IsTrue(w.LockOf(0).HasTarget);

            w.Step(Inputs(Press(1, InputButtons.LockSwitch), 3));
            int second = w.LockOf(0).TargetIndex;
            Assert.AreEqual(2, second, "无方向输入时切到「下一个」");
            Assert.IsTrue(w.LockOf(0).HasTarget, "切换过程中不许出现空锁");

            // 冷却内再按一次不该生效
            w.Step(Inputs(Press(2, InputButtons.LockSwitch), 3));
            Assert.AreEqual(second, w.LockOf(0).TargetIndex, "切回延迟内忽略再次切换（防连按切花）");

            for (int i = 0; i <= cfg.LockSwitchCooldownFrames; i++) w.Step(Inputs(Empty(10 + i), 3));
            w.Step(Inputs(Press(40, InputButtons.LockSwitch), 3));

            Assert.AreEqual(first, w.LockOf(0).TargetIndex, "冷却结束后能切回第一个目标");
            Assert.AreEqual(2, w.LockOf(0).SwitchCount, "只计玩家主动切换两次");
            Assert.AreEqual(0, w.LockOf(0).LossCount, "全程没有丢失");
        }

        [Test]
        public void RepeatedSwitchPressesDoNotFlood()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));
            w.Step(Inputs(Empty(0), 3));

            for (int i = 0; i < 30; i++) w.Step(Inputs(Press(1 + i, InputButtons.LockSwitch), 3));

            int expected = 1 + 30 / (cfg.LockSwitchCooldownFrames + 1);
            Assert.LessOrEqual(w.LockOf(0).SwitchCount, expected,
                "每 " + (cfg.LockSwitchCooldownFrames + 1) + " 帧最多切一次");
            Assert.IsTrue(w.LockOf(0).HasTarget);
        }

        [Test]
        public void DirectionalSwitchPicksTheTargetInThatDirection()
        {
            SimWorld w = World(TestMovesets.Config(), 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));
            w.Step(Inputs(Empty(0), 3));
            Assert.AreEqual(1, w.LockOf(0).TargetIndex);

            // 瞄准轴朝 +X，推"后"（moveY = -1）→ 世界方向 -X → 该锥内只有身后的目标
            w.Step(Inputs(TestMovesets.Frame(1, InputButtons.LockSwitch, InputButtons.LockSwitch, 0, -1), 3));

            Assert.AreEqual(2, w.LockOf(0).TargetIndex, "方向型切换：按键 + 方向直接指向那一侧的目标");
        }

        // ---------------------------------------------------------------- 丢失

        [Test]
        public void DeadTargetIsReplacedImmediately()
        {
            SimWorld w = World(TestMovesets.Config(), 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));
            w.Step(Inputs(Empty(0), 3));
            Assert.AreEqual(1, w.LockOf(0).TargetIndex);

            w.Fighters[1].MarkDefeated();
            w.Step(Inputs(Empty(1), 3));

            Assert.AreEqual(2, w.LockOf(0).TargetIndex, "目标死亡立刻切到下一个活目标");
            Assert.AreEqual(1, w.LockOf(0).LossCount);
            Assert.IsTrue(w.LockOf(0).HasTarget, "切换不许出现空锁");
        }

        [Test]
        public void LosingTheOnlyTargetClearsTheLock()
        {
            SimWorld w = World(new Vec2(12f, 0f));
            w.Step(Inputs(Empty(0), 2));
            Assert.IsTrue(w.LockOf(0).HasTarget);

            w.Fighters[1].MarkDefeated();
            w.Step(Inputs(Empty(1), 2));

            Assert.IsFalse(w.LockOf(0).HasTarget, "场上没有活目标了，锁定为空");
            Assert.IsFalse(w.Fighters[0].HasLockTarget);

            // 复活后应能重新上锁
            w.Fighters[1].Revive(new Vec2(12f, 0f), 3.14159265f);
            w.Step(Inputs(Empty(2), 2));
            Assert.IsTrue(w.LockOf(0).HasTarget, "目标回来了要能重新锁上（不是永久失效）");
        }

        [Test]
        public void FullyOccludedTargetIsDroppedOnlyAfterGrace()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));

            // 柱子立在自己与目标之间，相机在身后 —— §5.4 的「完全遮挡」
            var probe = new BoxOcclusionProbe(new[]
            {
                LockObstacleBox.FromCenterSize(6f, 0f, 2f, 2f, 1.2f, 2.4f),
            });
            var ctx = new LockContext(new Vec3(-10f, 0f, 1.2f), probe);

            w.Step(Inputs(Empty(0), 3), ctx);
            Assert.AreEqual(1, w.LockOf(0).TargetIndex);

            for (int i = 0; i < cfg.LockOcclusionGraceFrames; i++)
            {
                w.Step(Inputs(Empty(1 + i), 3), ctx);
                Assert.AreEqual(1, w.LockOf(0).TargetIndex,
                    "宽限期内仍锁着（第 " + (i + 1) + " 帧）—— 走过柱子就换锁会变成疯切");
            }

            w.Step(Inputs(Empty(50), 3), ctx);
            Assert.AreEqual(2, w.LockOf(0).TargetIndex, "超过宽限帧数 → 判丢失 → 切下一目标（§5.4）");
            Assert.AreEqual(1, w.LockOf(0).LossCount);
        }

        [Test]
        public void PartialOcclusionDoesNotDropTheTarget()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));

            // 柱子偏在一边：射线没命中 → 不算完全遮挡（§5.4「射线未命中的部分遮挡不丢」）
            var probe = new BoxOcclusionProbe(new[]
            {
                LockObstacleBox.FromCenterSize(6f, 10f, 2f, 2f, 1.2f, 2.4f),
            });
            var ctx = new LockContext(new Vec3(-10f, 0f, 1.2f), probe);

            w.Step(Inputs(Empty(0), 3), ctx);
            for (int i = 0; i < cfg.LockOcclusionGraceFrames * 3; i++) w.Step(Inputs(Empty(1 + i), 3), ctx);

            Assert.AreEqual(1, w.LockOf(0).TargetIndex, "只看得到一半也照样锁，不切");
            Assert.AreEqual(0, w.LockOf(0).OccludedStreak);
            Assert.AreEqual(0, w.LockOf(0).LossCount);
        }

        [Test]
        public void NoProbeMeansNoOcclusionJudgement()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 0f, new Vec2(12f, 0f), new Vec2(-12f, 0f));

            w.Step(Inputs(Empty(0), 3));
            for (int i = 0; i < cfg.LockOcclusionGraceFrames * 3; i++) w.Step(Inputs(Empty(1 + i), 3));

            Assert.AreEqual(1, w.LockOf(0).TargetIndex, "没有遮挡探针就不做遮挡判定（单测/无柱场地）");
        }

        // ---------------------------------------------------------------- 朝向 / 移动坐标系

        [Test]
        public void LockedFighterTurnsToTheTargetEvenWhenIdle()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 3.14159265f, new Vec2(12f, 0f)); // 玩家初始背对目标

            w.Step(Inputs(Empty(0), 2));
            for (int i = 0; i < 10; i++) w.Step(Inputs(Empty(1 + i), 2));

            FighterSim player = w.Fighters[0];
            Assert.Less(Math.Abs(MechMath.DeltaAngle(player.Facing, 0f)), 1e-3f,
                "锁定期间站着不动也要把身体收到瞄准轴上（不是瞬转，30°/帧 收过来的）");
        }

        [Test]
        public void LockTurnFieldSnapsTheBodyOnMoveStartup()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 3.14159265f, new Vec2(12f, 0f));

            w.Step(Inputs(Empty(0), 2));                       // 上锁，朝向只收了一帧
            Assert.Greater(Math.Abs(w.Fighters[0].Facing), 1f, "起手前还没转过来");

            w.Step(Inputs(Press(1, InputButtons.Melee), 2));   // bs 的 lock_turn = 1

            Assert.AreEqual(FighterState.Attack, w.Fighters[0].State);
            Assert.Less(Math.Abs(MechMath.DeltaAngle(w.Fighters[0].Facing, 0f)), 1e-4f,
                "lock_turn = 1：起手瞬间对向目标（「起手追尾」）—— 这一列从「读入不生效」变为生效");
        }

        [Test]
        public void MovementBecomesRelativeToTheAimAxisWhenLocked()
        {
            SimConfig cfg = TestMovesets.Config();
            SimWorld w = World(cfg, 3.14159265f, new Vec2(12f, 0f)); // 背对目标，锁定后瞄准轴 = 0

            w.Step(Inputs(Empty(0), 2));

            // 推"后"（moveY = -1）→ 相对瞄准轴就是"远离对手"，世界方向 -X
            for (int i = 0; i < 12; i++)
                w.Step(Inputs(TestMovesets.Frame(1 + i, InputButtons.None, InputButtons.None, 0, -1), 2));

            Assert.Less(w.Fighters[0].Position.X, -0.5f,
                "锁定时摇杆是相对瞄准轴的：推后 = 朝远离对手的方向退（本家的后退射击依赖这条）");
        }

        // ---------------------------------------------------------------- 确定性

        [Test]
        public void LockedDuelStaysBitIdenticalAcrossRuns()
        {
            SimConfig cfg = TestMovesets.Config();

            SimWorld Build()
            {
                SimWorld world = World(cfg, 0.5f, new Vec2(12f, 0f), new Vec2(-12f, 4f));
                return world;
            }

            SimWorld a = Build();
            SimWorld b = Build();

            for (int t = 0; t < 180; t++)
            {
                InputButtons pressed = InputButtons.None;
                int phase = t % 29;
                if (phase == 0) pressed |= InputButtons.LockSwitch;
                if (phase == 7) pressed |= InputButtons.Boost;
                if (phase == 15) pressed |= InputButtons.Shoot;

                sbyte y = (sbyte)((t / 40) % 3 - 1);
                InputFrame[] frames = Inputs(TestMovesets.Frame(t, pressed, pressed, 0, y), 3);

                a.Step(frames);
                b.Step(frames);

                Assert.AreEqual(a.StateHash(), b.StateHash(), "锁定参与后第 " + t + " 帧哈希不一致（G2-1）");
                Assert.AreEqual(a.LockOf(0).TargetIndex, b.LockOf(0).TargetIndex);
            }
        }

        // ---------------------------------------------------------------- 未接线的世界不受影响

        [Test]
        public void DisabledLockLeavesFacingAlone()
        {
            SimConfig cfg = TestMovesets.Config();
            var w = new SimWorld(cfg);
            FighterSim player = w.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 3.14159265f);
            w.AddFighter(TestMovesets.Standard(), 2000, new Vec2(12f, 0f), 0f);

            for (int i = 0; i < 30; i++) w.Step(null);

            Assert.IsFalse(player.HasLockTarget);
            Assert.AreEqual(3.14159265f, player.Facing, 1e-4f, "没接线锁定就不许动朝向（既有 91 项的前提）");
        }
    }
}
