using System;
using System.IO;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 招式运镜纯数学解算器（MoveCameraSolver）单测：
    ///   1. N1 / N2 严格遵循“命中才切运镜”：空挥与打防弹开时返回 Inactive；
    ///   2. N1 / N2 命中后激活运镜，水平偏角保持在 EXVS 实战克制上限（±45°）内，距离 ≥ 2.5m，不穿地；
    ///   3. N3 两段式高潮：从 N2 命中派生起手即切入 Charge 近景聚焦，本段命中瞬间切入 Impact 爆发拉远 + 正 FOV；
    ///   4. 格斗锁定突进期触发 Rush 运镜（0° 偏角 + 正 FOV 速度感）；
    ///   5. 主射（hibiki_main）不改机位，仅在弹丸发射瞬间输出衰减 FOV 脉冲；
    ///   6. BD / Step 取消与开关关闭（enabled = false）立刻退出运镜。
    /// </summary>
    public class MoveCameraSolverTests
    {
        private static MoveSet HibikiMoves()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                string path = Path.Combine(dir.FullName, "Assets/_Project/Data/framedata/hibiki/moves.csv");
                if (File.Exists(path))
                {
                    MovesParseResult parsed = MovesCsv.Parse(File.ReadAllText(path));
                    Assert.IsTrue(parsed.Ok, "hibiki/moves.csv 解析失败: " + string.Join(" | ", parsed.Errors));
                    return new MoveSet(parsed.Rows);
                }
                dir = dir.Parent;
            }
            throw new FileNotFoundException("找不到 Assets/_Project/Data/framedata/hibiki/moves.csv");
        }

        private static SimWorld CreatePair(float distance, out FighterSim attacker, out FighterSim defender)
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            attacker = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            defender = world.AddFighter(moves, 2000, new Vec2(distance, 0f), MechMath.Pi, 1);
            world.EnableLockOn();
            return world;
        }

        [Test]
        public void MeleeRush_ActivatesRushStage_WithRestrainedForwardFraming()
        {
            SimWorld world = CreatePair(7.5f, out FighterSim p1, out FighterSim p2);
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });

            Assert.IsNotNull(p1.Move);
            Assert.IsTrue(p1.Move.InRush, "7.5m 起手格斗应处于锁定突进阶段");

            MoveCameraPlan plan = MoveCameraSolver.Evaluate(
                enabled: true,
                player: p1,
                playerFoot: new Vec3(p1.Position.X, p1.Position.Y, p1.Height),
                playerFacing: p1.Facing,
                targetFoot: new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                chainedFromHit: false,
                cfg: world.Config);

            Assert.IsTrue(plan.Active);
            Assert.IsTrue(plan.HasPoseOverride);
            Assert.AreEqual(MoveCameraStage.Rush, plan.Stage);
            Assert.AreEqual(0f, plan.YawOffsetDeg, 1e-4f);
            Assert.Greater(plan.FovDeltaDeg, 0f, "突进期应给正 FOV 增强速度感");
            Assert.GreaterOrEqual(plan.Distance, MoveCameraSolver.HardMinDistance);
            Assert.GreaterOrEqual(plan.Position.Z, MoveCameraSolver.MinFloorClearance);
        }

        [Test]
        public void N1_Whiff_NeverActivatesMoveCamera_AndHitActivatesRestrainedAngle()
        {
            // 1) 15m 空挥（超过 9m 突进上限，原地挥空）：整段出招都不允许切进 N1 运镜
            SimWorld whiffWorld = CreatePair(15f, out FighterSim wp1, out FighterSim wp2);
            whiffWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            bool sawN1ActiveDuringWhiff = false;
            for (int t = 1; t <= 60; t++)
            {
                whiffWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (wp1.Move != null && !wp1.Move.InRush)
                {
                    MoveCameraPlan plan = MoveCameraSolver.Evaluate(
                        true, wp1,
                        new Vec3(wp1.Position.X, wp1.Position.Y, wp1.Height), wp1.Facing,
                        new Vec3(wp2.Position.X, wp2.Position.Y, wp2.Height),
                        false, whiffWorld.Config);
                    if (plan.Active) sawN1ActiveDuringWhiff = true;
                }
            }
            Assert.IsFalse(sawN1ActiveDuringWhiff, "N1 空挥时绝不能切入招式运镜");

            // 2) 2.2m 贴身命中：命中前 Inactive，命中后立刻激活且偏角克制在 ±45° 内
            SimWorld hitWorld = CreatePair(2.2f, out FighterSim hp1, out FighterSim hp2);
            hitWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });

            MoveCameraPlan startupPlan = MoveCameraSolver.Evaluate(
                true, hp1,
                new Vec3(hp1.Position.X, hp1.Position.Y, hp1.Height), hp1.Facing,
                new Vec3(hp2.Position.X, hp2.Position.Y, hp2.Height),
                false, hitWorld.Config);
            Assert.IsFalse(startupPlan.Active, "N1 命中前（前摇）不得提前切运镜");

            bool sawHitCamera = false;
            for (int t = 1; t <= 25; t++)
            {
                hitWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (hp1.Move != null && hp1.Move.HasLandedHit)
                {
                    MoveCameraPlan hitPlan = MoveCameraSolver.Evaluate(
                        true, hp1,
                        new Vec3(hp1.Position.X, hp1.Position.Y, hp1.Height), hp1.Facing,
                        new Vec3(hp2.Position.X, hp2.Position.Y, hp2.Height),
                        false, hitWorld.Config);
                    Assert.IsTrue(hitPlan.Active);
                    Assert.IsTrue(hitPlan.HasPoseOverride);
                    Assert.AreEqual(MoveCameraStage.Active, hitPlan.Stage);
                    Assert.LessOrEqual(Math.Abs(hitPlan.YawOffsetDeg), MoveCameraSolver.MaxRestrainedYawDeg);
                    Assert.GreaterOrEqual(hitPlan.Distance, MoveCameraSolver.HardMinDistance);
                    Assert.GreaterOrEqual(hitPlan.Position.Z, MoveCameraSolver.MinFloorClearance);
                    sawHitCamera = true;
                    break;
                }
            }
            Assert.IsTrue(sawHitCamera, "N1 命中后应立即触发招式运镜");
        }

        [Test]
        public void GuardRecoil_NeverActivatesMoveCamera()
        {
            SimWorld world = CreatePair(2.2f, out FighterSim p1, out FighterSim p2);
            world.Step(new[]
            {
                TestMovesets.Frame(0, pressed: InputButtons.Melee),
                TestMovesets.Frame(0, held: InputButtons.Guard, pressed: InputButtons.Guard)
            });

            bool sawRecoil = false;
            for (int t = 1; t <= 25; t++)
            {
                world.Step(new[]
                {
                    InputFrame.Empty(t),
                    TestMovesets.Frame(t, held: InputButtons.Guard)
                });
                if (p1.InGuardRecoil || (p1.Move != null && p1.Move.HasLandedBlock))
                {
                    sawRecoil = true;
                    MoveCameraPlan plan = MoveCameraSolver.Evaluate(
                        true, p1,
                        new Vec3(p1.Position.X, p1.Position.Y, p1.Height), p1.Facing,
                        new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                        false, world.Config);
                    Assert.IsFalse(plan.Active, "格斗撞盾弹开时严禁切入招式运镜");
                }
            }
            Assert.IsTrue(sawRecoil, "测试用例应实际触发撞盾弹开");
        }

        [Test]
        public void N3_ChainedFromN2Hit_StartsChargeCloseUp_ThenTransitionsToImpact()
        {
            SimWorld world = CreatePair(2.2f, out FighterSim p1, out FighterSim p2);
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });

            bool enteredN2 = false;
            bool enteredN3 = false;
            MoveCameraPlan n3ChargePlan = MoveCameraPlan.Inactive;
            MoveCameraPlan n3ImpactPlan = MoveCameraPlan.Inactive;

            for (int t = 1; t <= 120; t++)
            {
                InputButtons pressed = InputButtons.None;
                if (p1.Move != null && p1.Move.HasLandedHit && p1.Move.CancelWindowOpen)
                {
                    if (p1.Move.Row.Id == "hibiki_n1" || p1.Move.Row.Id == "hibiki_n2")
                        pressed = InputButtons.Melee;
                }

                world.Step(new[] { TestMovesets.Frame(t, pressed: pressed), InputFrame.Empty(t) });

                if (p1.Move == null) continue;
                if (p1.Move.Row.Id == "hibiki_n2") enteredN2 = true;
                if (p1.Move.Row.Id == "hibiki_n3")
                {
                    enteredN3 = true;
                    MoveCameraPlan plan = MoveCameraSolver.Evaluate(
                        enabled: true,
                        player: p1,
                        playerFoot: new Vec3(p1.Position.X, p1.Position.Y, p1.Height),
                        playerFacing: p1.Facing,
                        targetFoot: new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                        chainedFromHit: true,
                        cfg: world.Config);

                    if (!p1.Move.HasLandedHit && !n3ChargePlan.Active)
                    {
                        // 非派生起手且未命中时，N3 不应提前劫持镜头
                        MoveCameraPlan rawPlan = MoveCameraSolver.Evaluate(
                            true, p1,
                            new Vec3(p1.Position.X, p1.Position.Y, p1.Height), p1.Facing,
                            new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                            chainedFromHit: false,
                            cfg: world.Config);
                        Assert.IsFalse(rawPlan.Active, "非派生起手且未命中时 N3 不应提前切运镜");
                        n3ChargePlan = plan;
                    }
                    else if (p1.Move.HasLandedHit && !n3ImpactPlan.Active)
                    {
                        n3ImpactPlan = plan;
                        break;
                    }
                }
            }

            Assert.IsTrue(enteredN2, "应顺利派生进入 N2");
            Assert.IsTrue(enteredN3, "应顺利从 N2 命中派生进入 N3");

            Assert.IsTrue(n3ChargePlan.Active, "N2 命中派生进 N3 起手应立即切入近景聚焦蓄力");
            Assert.AreEqual(MoveCameraStage.Charge, n3ChargePlan.Stage);
            Assert.Less(n3ChargePlan.FovDeltaDeg, 0f, "蓄力期应微缩 FOV 增强聚焦感");
            Assert.LessOrEqual(Math.Abs(n3ChargePlan.YawOffsetDeg), MoveCameraSolver.MaxRestrainedYawDeg);

            Assert.IsTrue(n3ImpactPlan.Active, "N3 命中后应切入爆发段运镜");
            Assert.AreEqual(MoveCameraStage.Impact, n3ImpactPlan.Stage);
            Assert.Greater(n3ImpactPlan.FovDeltaDeg, 0f, "N3 命中瞬间应正向冲出 FOV");
            Assert.Greater(n3ImpactPlan.Distance, n3ChargePlan.Distance, "N3 命中后应适度拉远追吹飞");
            Assert.LessOrEqual(Math.Abs(n3ImpactPlan.YawOffsetDeg), MoveCameraSolver.MaxRestrainedYawDeg);
        }

        [Test]
        public void HibikiMain_OnlyPulsesFov_NeverOverridesCameraPose()
        {
            SimWorld world = CreatePair(10f, out FighterSim p1, out FighterSim p2);
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });

            bool sawPulse = false;
            bool decayedToInactive = false;
            for (int t = 1; t <= 45; t++)
            {
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                MoveCameraPlan plan = MoveCameraSolver.Evaluate(
                    true, p1,
                    new Vec3(p1.Position.X, p1.Position.Y, p1.Height), p1.Facing,
                    new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                    false, world.Config);

                Assert.IsFalse(plan.HasPoseOverride, "主射立回绝不能劫持相机机位");
                if (plan.Active)
                {
                    Assert.AreEqual(MoveCameraStage.FovOnly, plan.Stage);
                    Assert.GreaterOrEqual(plan.FovDeltaDeg, 0f);
                    sawPulse = true;
                }
                else if (sawPulse)
                {
                    decayedToInactive = true;
                    break;
                }
            }

            Assert.IsTrue(sawPulse, "主射出弹瞬间应触发 FOV 脉冲");
            Assert.IsTrue(decayedToInactive, "主射 FOV 脉冲应在 10 帧后自然衰减回 Inactive");
        }

        [Test]
        public void ToggleOff_And_CancelToBoostDash_DeactivateImmediately()
        {
            SimWorld world = CreatePair(2.2f, out FighterSim p1, out FighterSim p2);
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });

            int tick = 1;
            for (; tick <= 25; tick++)
            {
                world.Step(new[] { InputFrame.Empty(tick), InputFrame.Empty(tick) });
                if (p1.Move != null && p1.Move.HasLandedHit && p1.Move.CancelWindowOpen)
                    break;
            }
            Assert.IsNotNull(p1.Move);
            Assert.IsTrue(p1.Move.HasLandedHit);

            // 1) 开关关闭（F5 OFF）立刻返回 Inactive
            MoveCameraPlan offPlan = MoveCameraSolver.Evaluate(
                enabled: false,
                player: p1,
                playerFoot: new Vec3(p1.Position.X, p1.Position.Y, p1.Height),
                playerFacing: p1.Facing,
                targetFoot: new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                chainedFromHit: false,
                cfg: world.Config);
            Assert.IsFalse(offPlan.Active);

            // 2) BD 取消后立刻返回 Inactive
            world.Step(new[]
            {
                TestMovesets.Frame(world.Tick, pressed: InputButtons.Boost),
                InputFrame.Empty(world.Tick)
            });
            Assert.AreEqual(FighterState.BoostDash, p1.State);
            MoveCameraPlan canceledPlan = MoveCameraSolver.Evaluate(
                enabled: true,
                player: p1,
                playerFoot: new Vec3(p1.Position.X, p1.Position.Y, p1.Height),
                playerFacing: p1.Facing,
                targetFoot: new Vec3(p2.Position.X, p2.Position.Y, p2.Height),
                chainedFromHit: false,
                cfg: world.Config);
            Assert.IsFalse(canceledPlan.Active, "BD 取消后应立刻退出招式运镜");
        }
    }
}
