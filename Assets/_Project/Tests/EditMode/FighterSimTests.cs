using System.Collections.Generic;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 状态机 + 移动气槽 + 输入缓冲补发。
    /// 覆盖 G2-7（缓冲三条边界）、G2-3 的取消路线（BD 取消 / Step 取消）与 S5.2 的移动锚点。
    ///
    /// 这里的断言只验**逻辑行为**；手感（`G2-2` / `G2-3` / `G2-6` 的主观部分）必须上机 + 干净运行 + 录屏。
    /// </summary>
    public class FighterSimTests
    {
        private static FighterSim NewFighter(out SimConfig cfg, int cost = 2000)
        {
            cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), cost);
            f.PlaceAt(Vec2.Zero, 0f, 0f);
            return f;
        }

        private static InputFrame Press(int tick, InputButtons button) =>
            TestMovesets.Frame(tick, button, button);

        private static InputFrame Hold(int tick, InputButtons button) =>
            new InputFrame(tick, button, InputButtons.None, InputButtons.None, 0, 0);

        private static InputFrame Dir(int tick, sbyte x, sbyte y) =>
            new InputFrame(tick, InputButtons.None, InputButtons.None, InputButtons.None, x, y);

        private static void Idle(FighterSim f) => f.Tick(TestMovesets.Idle(f.ElapsedFrames));

        [Test]
        public void JumpSteersImmediatelyAndDiagonalsRespectCruiseSpeed()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(new InputFrame(0, InputButtons.Jump, InputButtons.Jump, InputButtons.None, 1, 1));
            Assert.Greater(f.Position.X, 0f);
            Assert.AreEqual(-f.Position.X, f.Position.Y, 1e-5f);
            Assert.AreEqual(MechMath.PerFrame(cfg.AirSteerAcceleration), f.Velocity.Length, 1e-5f);
            for (int i = 1; i < 15; i++) f.Tick(Dir(i, 1, 1));
            Assert.AreEqual(FighterState.Jump, f.State);
            Assert.AreEqual(cfg.AirSteerSpeed, f.Velocity.Length, 1e-4f);
            Assert.AreEqual(cfg.MaxBoost - cfg.JumpCost, f.Boost.Current, 1e-4f);
            Idle(f);
            Assert.AreEqual(0f, f.AirSteerDirection.SqrLength);
            Assert.AreEqual(cfg.AirSteerSpeed - MechMath.PerFrame(cfg.AirInertiaDeceleration),
                f.Velocity.Length, 1e-4f);
        }

        [Test]
        public void FallCanReverseWithoutChangingAltitudeOrLandingFrame()
        {
            FighterSim f = NewFighter(out _);
            FighterSim baseline = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Jump));
            baseline.Tick(Press(0, InputButtons.Jump));
            bool reversed = false;
            for (int i = 1; i < 90 && baseline.State != FighterState.Land; i++)
            {
                f.Tick(Dir(i, 0, (sbyte)(i < 9 ? 1 : -1)));
                Idle(baseline);
                Assert.AreEqual(baseline.State, f.State);
                Assert.AreEqual(baseline.Height, f.Height);
                Assert.AreEqual(baseline.VerticalSpeed, f.VerticalSpeed);
                if (f.State == FighterState.Fall && f.Velocity.X < 0f) reversed = true;
            }
            Assert.IsTrue(reversed);
            Assert.AreEqual(FighterState.Land, f.State);
            Assert.AreEqual(0f, f.Velocity.SqrLength);
            Assert.AreEqual(0f, f.AirSteerDirection.SqrLength);
        }

        [Test]
        public void AirSteeringUsesLockAxisAndTurnsDuringDescent()
        {
            var world = new SimWorld(TestMovesets.Config());
            var f = world.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f);
            world.AddFighter(TestMovesets.Standard(), 2000, new Vec2(0f, 20f), 0f);
            world.EnableLockOn();
            world.Step(new[] { Press(0, InputButtons.Jump), InputFrame.Empty(0) });
            for (int i = 1; i < 25; i++)
                world.Step(new[] { InputFrame.Empty(i), InputFrame.Empty(i) });
            Assert.AreEqual(FighterState.Fall, f.State);
            world.Step(new[] { Dir(25, 1, 0), InputFrame.Empty(25) });
            Assert.IsTrue(f.HasLockTarget);
            Assert.AreEqual(1f, f.AirSteerDirection.X, 1e-4f);
            Assert.Greater(f.Velocity.X, 0f);
            Assert.AreEqual(0f, f.Velocity.Y, 1e-4f);
        }

        [Test]
        public void AirSteeringBendsInheritedDashWithoutSustainingDashSpeed()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Boost));
            f.Tick(Press(1, InputButtons.Jump));
            Assert.AreEqual(FighterState.Jump, f.State);
            float inherited = f.Velocity.Length;
            Assert.Greater(inherited, cfg.AirSteerSpeed);
            f.Tick(Dir(2, 1, 0));
            Assert.Greater(f.Velocity.X, 0f);
            Assert.Less(f.Velocity.Y, 0f);
            Assert.AreEqual(inherited - MechMath.PerFrame(cfg.AirInertiaDeceleration),
                f.Velocity.Length, 1e-4f);
        }

        // ---------------------------------------------------------------- BD

        [Test]
        public void BoostDashSpendsOneBdCostAndEntersDash()
        {
            FighterSim f = NewFighter(out _);
            float before = f.Boost.Current;

            f.Tick(Press(0, InputButtons.Boost));

            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(before - f.Boost.BoostDashCost, f.Boost.Current, 1e-4f,
                "按下 Boost 立即扣一次 BD 成本（S5.2：100 ÷ 6）");
        }

        [Test]
        public void BoostDashEndsWhenBoostIsReleased()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Boost));
            Assert.AreEqual(FighterState.BoostDash, f.State);

            // 起手段（20F）内松手不会结束：那是"喷出去"的主体，短按也要走完
            for (int i = 0; i < cfg.BoostDashStartFrames; i++)
            {
                if (f.State != FighterState.BoostDash) break;
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            }

            Idle(f); // 松手
            Assert.AreNotEqual(FighterState.BoostDash, f.State, "起手段走完之后松开 Boost 即结束");

            int guard = 0;
            while (f.State != FighterState.Idle && guard++ < 300) Idle(f);

            Assert.AreEqual(FighterState.Idle, f.State);
            Assert.IsTrue(f.Grounded);
        }

        [Test]
        public void HoldingBoostSpraysUntilOverheat()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Boost));

            int ticks = 0;
            while (f.State == FighterState.BoostDash && ticks < 600)
            {
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
                ticks++;
            }

            Assert.IsTrue(f.Boost.Overheated, "按住 BD 应一直喷到气槽见底");
            Assert.Greater(ticks, 100, "持续喷射远长于一次起手（不是固定 24 帧就停）");

            bool sawLand = false;
            int landTicks = 0;
            for (int i = 0; i < 240; i++)
            {
                Idle(f);
                if (f.State == FighterState.Land) { sawLand = true; landTicks++; }
            }

            Assert.IsTrue(sawLand, "过热掉回地面 → 着地硬直");
            Assert.GreaterOrEqual(landTicks, 40, "过热着地 → 42F 硬直（本家实测）");
            Assert.IsTrue(f.Boost.IsFull, "落地回满并解除过热");
        }

        [Test]
        public void StepIsLockedForTwelveFramesAfterBoostDashEnds()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.PlaceAt(Vec2.Zero, 20f, 0f); // 放到空中，避免测到一半就落地进硬直

            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost)); // 空中 BD
            Assert.AreEqual(FighterState.BoostDash, f.State);

            // 起手段走完再松手（短按不会提前结束）
            for (int i = 0; i < cfg.BoostDashStartFrames; i++)
            {
                if (f.State != FighterState.BoostDash) break;
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            }

            Idle(f); // 松开 → BD 结束
            Assert.AreNotEqual(FighterState.BoostDash, f.State);
            Assert.IsFalse(f.Grounded, "还在空中，所以接下来测的是 BD 硬直而不是着地硬直");

            // 立刻双击方向：BD 硬直内应被拒（本家约 12F）
            f.Tick(Dir(f.ElapsedFrames, 0, 1));
            Idle(f);
            f.Tick(Dir(f.ElapsedFrames, 0, 1));
            Assert.AreNotEqual(FighterState.Step, f.State, "BD 结束后 12F 内不能 Step");

            for (int i = 0; i < cfg.BoostDashNoStepFrames + 2; i++) Idle(f);
            Assert.IsFalse(f.Grounded, "仍在空中");

            f.Tick(Dir(f.ElapsedFrames, 0, 1));
            Idle(f);
            f.Tick(Dir(f.ElapsedFrames, 0, 1));
            Assert.AreEqual(FighterState.Step, f.State, "BD 硬直结束后可以 Step");
        }

        [Test]
        public void OverheatBlocksBoostDash()
        {
            FighterSim f = NewFighter(out _);
            while (f.Boost.TrySpend(f.Boost.BoostDashCost)) { }
            Assert.IsTrue(f.Boost.Overheated);

            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));

            Assert.AreEqual(FighterState.Idle, f.State, "过热时按 Boost 不进入 BD");
        }

        // ---------------------------------------------------------------- 跳跃 / 着地

        [Test]
        public void JumpFallsBackAndLandsWithStunThenRecovers()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Jump));
            Assert.AreEqual(FighterState.Jump, f.State);
            Assert.Greater(f.Height, 0f, "起跳当帧就离地");

            int guard = 0;
            while (f.State != FighterState.Land && guard++ < 300) Idle(f);

            Assert.AreEqual(FighterState.Land, f.State, "落地进入着地硬直");
            Assert.AreEqual(0f, f.Height, 1e-4f);
            Assert.IsTrue(f.Boost.IsFull, "S5.2：着地瞬间回满");

            int stunTicks = 0;
            while (f.State == FighterState.Land && stunTicks < 100)
            {
                Idle(f);
                stunTicks++;
            }

            Assert.AreEqual(FighterState.Idle, f.State);
            Assert.GreaterOrEqual(stunTicks, cfg.LandingStunMinFrames - 2, "满槽落地硬直 20F（青着地）");
            Assert.LessOrEqual(stunTicks, cfg.LandingStunMinFrames + 2);
        }

        [Test]
        public void DoubleTapJumpDoesNotAutoJumpAfterLanding()
        {
            FighterSim f = NewFighter(out _);

            f.Tick(Press(0, InputButtons.Jump)); // 第一下：起跳
            Assert.AreEqual(FighterState.Jump, f.State);
            Idle(f); // 松手，否则长按会一直爬升，落地时机就不可控了

            f.Tick(Press(f.ElapsedFrames, InputButtons.Jump)); // 第二下：人还在空中
            Assert.AreEqual(FighterState.Jump, f.State, "空中蹬踏后仍处于上升态");

            // 走完抛物线 → 着地硬直
            int guard = 0;
            while (f.State != FighterState.Land && guard++ < 300) Idle(f);
            Assert.AreEqual(FighterState.Land, f.State, "落地进入着地硬直");

            guard = 0;
            while (f.State == FighterState.Land && guard++ < 200) Idle(f);
            Assert.AreEqual(FighterState.Idle, f.State, "硬直结束");

            // 回归（`PROCESS.md` §10 v2.4）：空中那一下早就超出 8F 窗口，硬直结束后不该被补发
            for (int i = 0; i < 20; i++)
            {
                Idle(f);
                Assert.AreNotEqual(FighterState.Jump, f.State,
                    "连点两下空格：落地硬直结束后不该自动再跳一次");
            }

            Assert.IsTrue(f.Grounded, "确认全程在地面（不是还在空中）");
            Assert.IsFalse(f.HasBufferedInput, "空中那一下应已过期清空，而不是留在缓冲里");
        }

        // ------------------------------------- 空中蹬踏：有气就能续飞（`PROCESS.md` §10 v2.5）

        [Test]
        public void AirJumpLiftsAgainWhileFalling()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Jump));
            Idle(f); // 松手 → 抛物线走完落入 Fall

            int guard = 0;
            while (f.State != FighterState.Fall && guard++ < 200) Idle(f);
            Assert.AreEqual(FighterState.Fall, f.State, "松开先掉进 Fall");
            Assert.IsFalse(f.Grounded, "还在空中");

            float before = f.Boost.Current;
            f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));

            Assert.AreEqual(FighterState.Jump, f.State, "空中按跳重新进入上升态");
            Assert.Greater(f.VerticalSpeed, 0f, "垂直速度翻正（不是只换个状态名）");
            Assert.AreEqual(before - cfg.AirJumpCost, f.Boost.Current, 1e-3f, "扣一次空中蹬踏成本");
        }

        [Test]
        public void AirJumpWorksWithOnlyDregsLeftInTheTank()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Jump));
            Idle(f);

            // 空中不自动回气：直接把槽按到只剩 3（不足一次 AirJumpCost）
            f.Boost.TrySpend(f.Boost.Current - 3f);
            Assert.AreEqual(3f, f.Boost.Current, 1e-3f);
            Assert.IsFalse(f.Boost.Overheated, "还有余量，没到过热");

            f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));

            Assert.AreEqual(FighterState.Jump, f.State, "只要有气就能蹬，不因为凑不出整份成本而哑火");
            Assert.IsTrue(f.Boost.Overheated, "把最后一点气蹬完 → 过热");
            Assert.AreEqual(0f, f.Boost.Current, 1e-3f);
        }

        [Test]
        public void AirJumpStopsWhenOverheated()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Jump));

            int guard = 0;
            while (!f.Boost.Overheated && guard++ < 400)
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Jump));
            Assert.IsTrue(f.Boost.Overheated, "长按烧到过热");

            guard = 0;
            while (f.State != FighterState.Fall && guard++ < 400) Idle(f);
            Assert.IsFalse(f.Grounded, "过热后还在空中");

            f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));

            Assert.AreEqual(FighterState.Fall, f.State, "过热时空中按跳不生效");
            Assert.LessOrEqual(f.VerticalSpeed, 0f, "垂直速度没被抬起");
        }

        [Test]
        public void JumpDuringBoostDashTurnsLiftIntoAirJump()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.PlaceAt(Vec2.Zero, 20f, 0f); // 放到空中，避免贴地 BD 结束就走落地流程

            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(FighterState.BoostDash, f.State);

            float dashSpeed = f.Velocity.Length;
            f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));

            Assert.AreEqual(FighterState.Jump, f.State, "BD 中按跳直接转上升（空中任何时候都算）");
            Assert.AreEqual(dashSpeed * cfg.AirBoostDashInheritScale, f.Velocity.Length, 0.5f,
                "BD 的横向惯性**保留**（2026-12-06 改）：清零会变成原地拔高，冲量白给");
        }

        [Test]
        public void ChainAirJumpsRunOutOfBoost()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Jump));

            float apex = 0f;
            bool sawOverheat = false;

            // 连点续飞：每 6 帧蹬一次
            for (int i = 0; i < 300; i++)
            {
                if (i % 6 == 0) f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));
                else Idle(f);

                if (f.Height > apex) apex = f.Height;
                if (f.Boost.Overheated) sawOverheat = true;
            }

            Assert.IsTrue(sawOverheat, "能飞多久由气槽决定，连点必然烧到过热");
            Assert.LessOrEqual(apex, cfg.CeilingHeight, "空中上限（S8：60m）不可破");
        }

        [Test]
        public void LongJumpHoldDrainsBoostWhileAscending()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Jump));
            float afterLaunch = f.Boost.Current;

            for (int i = 0; i < 10; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Jump));

            Assert.Less(f.Boost.Current, afterLaunch, "长按跳跃按 S5.2 速率持续烧气");
        }

        // ---------------------------------------------------------------- Step

        [Test]
        public void DoubleTapDirectionTriggersStepWithInvulnerability()
        {
            FighterSim f = NewFighter(out _);

            f.Tick(Dir(0, 0, 1));  // 第一次方向
            Assert.AreEqual(FighterState.Walk, f.State);
            Idle(f);               // 松开
            f.Tick(Dir(0, 0, 1));  // 窗口内第二次同向

            Assert.AreEqual(FighterState.Step, f.State, "窗口内同向双击 → Step");
            Assert.IsTrue(f.Invulnerable, "Step 起手带无敌帧");
            Assert.IsTrue(f.Boost.IsFull, "S5.2：地面 Step 不花气（花硬直）");
        }

        [Test]
        public void StepForcesFacingTowardLockedTargetBeforeMoving()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = new SimWorld(cfg);
            FighterSim f = world.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, -MechMath.Pi * 0.5f);
            world.AddFighter(TestMovesets.Standard(), 2000, new Vec2(0f, 10f), 0f);
            world.EnableLockOn();

            // 先推一帧让锁定写入瞄准轴（目标在 +Y → π/2），再把机体朝向强制设为背对目标（-π/2）
            world.Step(new[] { InputFrame.Empty(0), InputFrame.Empty(0) });
            f.PlaceAt(Vec2.Zero, 0f, -MechMath.Pi * 0.5f);

            // 双击右侧方向触发侧向 Step
            world.Step(new[] { Dir(1, 1, 0), InputFrame.Empty(1) });
            world.Step(new[] { InputFrame.Empty(2), InputFrame.Empty(2) });
            world.Step(new[] { Dir(3, 1, 0), InputFrame.Empty(3) });

            Assert.AreEqual(FighterState.Step, f.State, "双击触发 Step");
            Assert.AreEqual(f.LockFacing, f.Facing, 1e-4f, "Step 起手必须先强制面向当前锁定目标");
            Assert.Greater(f.Velocity.X, 1f, "面向锁定目标后仍按摇杆右侧（+X）执行侧向 Step 位移");
        }

        [Test]
        public void StepEndsIntoRecoveryThenIdle()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Dir(0, 0, 1));
            Idle(f);
            f.Tick(Dir(0, 0, 1));
            Assert.AreEqual(FighterState.Step, f.State);

            int ticks = 0;
            while (f.State == FighterState.Step && ticks < 200)
            {
                Idle(f);
                ticks++;
            }

            Assert.AreEqual(FighterState.Idle, f.State);
            Assert.GreaterOrEqual(ticks, cfg.StepFrames, "至少走完位移段");
            Assert.IsFalse(f.Invulnerable, "Step 结束后无敌帧清除");
            Assert.IsTrue(f.Boost.IsFull, "S5.2：地上 Step 结束立即回满");
        }

        [Test]
        public void AirStepMovesHorizontallyAndHoversDuringRecoveryThenFalls()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.PlaceAt(Vec2.Zero, 10f, 0f);
            // 先下落几帧制造负向垂直速度，验证空中 Step 能立刻刹停下坠
            for (int i = 0; i < 4; i++) Idle(f);
            Assert.Less(f.VerticalSpeed, 0f);

            // 双击方向触发空中 Step
            f.Tick(Dir(f.ElapsedFrames, 0, 1));
            Idle(f);
            float heightBeforeStep = f.Height;
            f.Tick(Dir(f.ElapsedFrames, 0, 1));

            Assert.AreEqual(FighterState.Step, f.State, "空中双击触发 Step");
            Assert.AreEqual(0f, f.VerticalSpeed, 1e-4f, "空中 Step 起手必须清零垂直速度");
            Assert.AreEqual(heightBeforeStep, f.Height, 1e-4f, "空中 Step 起手不掉高度");

            int movingFrames = 0;
            int recoveryFrames = 0;
            int guard = 0;
            while (f.State == FighterState.Step && guard++ < 100)
            {
                Assert.AreEqual(heightBeforeStep, f.Height, 1e-4f, "空中 Step 位移与硬直全程保持滞空不掉高度");
                Assert.AreEqual(0f, f.VerticalSpeed, 1e-4f);
                if (f.Velocity.SqrLength > 0.01f) movingFrames++;
                else recoveryFrames++;
                Idle(f);
            }

            Assert.GreaterOrEqual(movingFrames, cfg.StepFrames - 1, "空中 Step 应有完整水平位移段");
            Assert.GreaterOrEqual(recoveryFrames, cfg.GroundStepRecoveryFrames - 1, "空中 Step 应有滞空硬直段");
            Assert.AreEqual(FighterState.Fall, f.State, "空中 Step 硬直结束后应切入 Fall 自由下落（不是 Idle）");

            float heightAtEnd = f.Height;
            for (int i = 0; i < 5; i++) Idle(f);
            Assert.Less(f.Height, heightAtEnd, "切入 Fall 后重力恢复接管");
        }

        [Test]
        public void SlowDoubleTapOutsideWindowDoesNotStep()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Dir(0, 0, 1));
            Idle(f);
            for (int i = 0; i <= cfg.DoubleTapWindowFrames; i++) Idle(f); // 拖过窗口
            f.Tick(Dir(0, 0, 1));

            Assert.AreEqual(FighterState.Walk, f.State, "超过双击窗口不算 Step");
        }

        // ---------------------------------------------------------------- 招式 / 取消

        [Test]
        public void AttackStartsAtFrameZeroThenAdvances()
        {
            FighterSim f = NewFighter(out _);

            f.Tick(Press(0, InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, f.State);
            Assert.IsNotNull(f.Move);
            Assert.AreEqual(0, f.Move.Frame, "起手当帧就是第 0 帧");
            Assert.AreEqual(19, f.AmmoOf("br"), "BR 消耗一发");

            Idle(f);
            Assert.AreEqual(1, f.Move.Frame, "下一帧推进到第 1 帧");
        }

        [Test]
        public void BoostCancelFromRecoveryWindowWorks()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Melee)); // bs：cancel_from = 14

            for (int i = 0; i < 14; i++) Idle(f);
            Assert.AreEqual(14, f.Move.Frame);
            Assert.IsTrue(f.CancelWindowOpen);

            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));

            Assert.AreEqual(FighterState.BoostDash, f.State, "取消路线一：後摇 BD 取消");
        }

        [Test]
        public void StepCancelFromRecoveryWindowWorks()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Melee));
            for (int i = 0; i < 14; i++) Idle(f);
            Assert.IsTrue(f.CancelWindowOpen);

            f.Tick(Dir(f.ElapsedFrames, 0, 1)); // 第一次方向：只记 tap（取消窗口内不算 Step）
            Assert.AreEqual(FighterState.Attack, f.State, "单次方向不足以 Step");
            Idle(f);
            f.Tick(Dir(f.ElapsedFrames, 0, 1)); // 窗口内同向第二次 → 双击成立

            Assert.AreEqual(FighterState.Step, f.State, "取消路线二：後摇 Step 取消");
        }

        [Test]
        public void AttackFinishesBackToIdle()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Shoot));

            int guard = 0;
            while (f.State == FighterState.Attack && guard++ < 200) Idle(f);

            Assert.AreEqual(FighterState.Idle, f.State);
            Assert.IsNull(f.Move);
        }

        // ---------------------------------------------------------------- 缓冲补发（G2-7）

        [Test]
        public void InputBufferedDuringHitstunFiresWhenHitstunEnds()
        {
            FighterSim f = NewFighter(out _);
            f.ApplyHitstun(10);

            for (int i = 0; i < 4; i++) Idle(f);
            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost)); // 硬直中按下 —— 不能丢

            bool launched = false;
            for (int i = 0; i < 20 && !launched; i++)
            {
                Idle(f);
                if (f.State == FighterState.BoostDash) launched = true;
            }

            Assert.IsTrue(launched, "硬直结束应立即补发缓冲的输入（G2-7）");
        }

        [Test]
        public void InputBufferedTooLongExpires()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.ApplyHitstun(40);

            Idle(f);
            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost)); // 硬直第 2 帧按下
            for (int i = 0; i < cfg.InputBufferFrames + 1; i++) Idle(f);

            bool launched = false;
            for (int i = 0; i < 60 && !launched; i++)
            {
                Idle(f);
                if (f.State == FighterState.BoostDash) launched = true;
            }

            Assert.IsFalse(launched, "超过缓冲窗口的输入必须过期（G2-7）");
        }

        // ------------------------------------------------- BD 速度曲线（标定数据）

        [Test]
        public void BoostDashSpeedHoldsCeilingThenDropsInTheLastFiveFrames()
        {
            SimConfig cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), 2000);
            f.PlaceAt(Vec2.Zero, 20f, 0f); // 放到空中，避免中途落地进硬直
            var edges = new InputEdgeQuantizer();

            var speeds = new List<float>();
            f.Tick(edges.Build(0, InputButtons.Boost, false, 0, 0));
            speeds.Add(f.Velocity.Length);
            for (int i = 1; i <= 64; i++)
            {
                f.Tick(edges.Build(i, InputButtons.Boost, false, 0, 0));
                speeds.Add(f.Velocity.Length);
            }

            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(cfg.BoostSpeed, speeds[0], 0.01f, "起手瞬间就顶到上限（加速 0 帧）");
            Assert.AreEqual(cfg.BoostSpeed, speeds[10], 0.01f, "段内前段恒定在上限");

            float baseSpeed = cfg.BoostSpeed * cfg.BoostDashBaseSpeedRatio;
            Assert.Less(speeds[57], cfg.BoostSpeed - 0.5f, "段尾开始回落（本家最后 5 帧）");
            Assert.Greater(speeds[57], baseSpeed, "回落但仍在 base 之上");
            Assert.AreEqual(cfg.BoostSpeed, speeds[cfg.BoostDashSegmentFrames], 0.01f,
                "下一段开头回到上限");
        }

        [Test]
        public void BoostDashSpeedIsFlatWhenSegmentIsDisabled()
        {
            SimConfig cfg = TestMovesets.Config();
            cfg.BoostDashSegmentFrames = 0; // 关闭分段 = 全程恒速

            var f = new FighterSim(cfg, TestMovesets.Standard(), 2000);
            f.PlaceAt(Vec2.Zero, 20f, 0f);
            var edges = new InputEdgeQuantizer();

            f.Tick(edges.Build(0, InputButtons.Boost, false, 0, 0));
            for (int i = 1; i <= 64; i++)
            {
                f.Tick(edges.Build(i, InputButtons.Boost, false, 0, 0));
                Assert.AreEqual(cfg.BoostSpeed, f.Velocity.Length, 0.01f, "关掉分段后每帧都是上限");
            }
        }

        // ------------------------------------------------- 气槽回充（S5.2）

        [Test]
        public void GroundBoostDashLiftsOffTheGround()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Boost));

            float apex = 0f;
            for (int i = 0; i < 20; i++)
            {
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
                if (f.Height > apex) apex = f.Height;
            }

            Assert.Greater(apex, 0.2f, "本家地面 BD 会离地一小段（地走机除外，本项目不做地走机）");
            Assert.Less(apex, 2f, "只是抬一下，不是飞起来");
        }

        [Test]
        public void GroundBoostDashEndsInLandingStunThenRefills()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Boost));
            for (int i = 0; i < 12; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(FighterState.BoostDash, f.State);

            int guard = 0;
            while (f.State == FighterState.BoostDash && guard++ < 60) Idle(f); // 松开结束

            bool sawLand = false;
            int landTicks = 0;
            for (int i = 0; i < 180; i++)
            {
                Idle(f);
                if (f.State == FighterState.Land) { sawLand = true; landTicks++; }
            }

            Assert.IsTrue(sawLand, "BD 结束必须接着地硬直（20F / 26F / 28F / 42F）");
            Assert.GreaterOrEqual(landTicks, 18, "余量充足时着地硬直 20F（青着地）");
            Assert.LessOrEqual(landTicks, 22);
            Assert.AreEqual(FighterState.Idle, f.State, "硬直结束后可以行动");
            Assert.IsTrue(f.Boost.IsFull, "S5.2：着地瞬间全满");
        }

        [Test]
        public void InputPressedDuringLandingStunSurvivesTheStun()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Boost));
            for (int i = 0; i < 6; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));

            int guard = 0;
            while (f.State != FighterState.Land && guard++ < 200) Idle(f);
            Assert.AreEqual(FighterState.Land, f.State);

            // 硬直第 1 帧就按下：8F 的缓冲窗口本来撑不到 20F 硬直结束
            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));

            int stunTicks = 0;
            bool dashed = false;
            for (int i = 0; i < 40; i++)
            {
                if (f.State == FighterState.Land) stunTicks++;
                if (f.State == FighterState.BoostDash) { dashed = true; break; }
                Idle(f);
            }

            Assert.GreaterOrEqual(stunTicks, 10, "确实经历了一段硬直");
            Assert.IsTrue(dashed, "S3：着地硬直期的输入不计时，硬直一结束就该补发");
        }

        [Test]
        public void HoldingJumpClimbsContinuously()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Jump));

            for (int i = 0; i < 60; i++)
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Jump));

            Assert.AreEqual(FighterState.Jump, f.State, "长按期间一直处于上升态");
            Assert.Greater(f.Height, 8f,
                "长按 1 秒应爬升 8m 以上；不抬升的实现只会在约 2.2m 的抛物线顶点掉下来");
            Assert.Less(f.Boost.Current, f.Boost.Max, "长按在烧气");
        }

        [Test]
        public void HoldingJumpUntilOverheatThenFalls()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Jump));

            int guard = 0;
            while (!f.Boost.Overheated && guard++ < 400)
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Jump));

            Assert.IsTrue(f.Boost.Overheated, "S5.2：长按约 150F（2.5s）耗尽气槽并过热");
            float apex = f.Height;
            Assert.Greater(apex, 8f, "过热前应已经爬升起来");

            for (int i = 0; i < 400 && !f.Grounded; i++)
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Jump));

            Assert.IsTrue(f.Grounded, "过热后不再抬升，重力把人放回地面");
            Assert.LessOrEqual(f.Height, apex);
            Assert.IsTrue(f.Boost.IsFull, "落地回满并解除过热");
        }

        // ------------------------------------------------- 回归：按住 ≠ 每帧按下

        [Test]
        public void RepeatedBoostPressWhileDashingDoesNotRestartDash()
        {
            FighterSim f = NewFighter(out _);

            // 故意模拟坏输入：按住的同时每帧都报 Pressed（曾经的 InputSampler 就是这样）
            f.Tick(Press(0, InputButtons.Boost));
            int ticks = 0;
            while (f.State == FighterState.BoostDash && ticks < 60)
            {
                f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));
                ticks++;
            }

            Assert.AreEqual(60, ticks, "60 帧内不该被提前结束（气槽还够）也不该被反复重置");
            Assert.AreEqual(FighterState.BoostDash, f.State);

            float before = f.Boost.Current;
            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost));
            float perFrame = before - f.Boost.Current;

            Assert.Less(perFrame, 1f,
                "喷射期间每帧只按速率消耗（约 0.39），不该每帧再扣一次 16.7 的起手成本");
        }

        [Test]
        public void RepeatedJumpPressCannotFlyForever()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(Press(0, InputButtons.Jump));

            float apex = 0f;
            bool sawOverheat = false;

            // 坏输入：每帧都报按下（曾经的 InputSampler 就是这样）。
            // 长按跳跃本来就该持续升空，所以这里要防的不是"上升"，而是"无限上升"。
            for (int i = 0; i < 900; i++)
            {
                f.Tick(Press(f.ElapsedFrames, InputButtons.Jump));
                if (f.Height > apex) apex = f.Height;
                if (f.Boost.Overheated) sawOverheat = true;
            }

            Assert.IsTrue(sawOverheat, "持续上升必然把气槽烧到过热，不会无限飞");
            Assert.LessOrEqual(apex, cfg.CeilingHeight, "空中上限（S8：60m）不可破");
        }

        [Test]
        public void RepeatedShootPressDoesNotResetMoveToFrameZero()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(Press(0, InputButtons.Shoot));
            Assert.AreEqual(0, f.Move.Frame);

            f.Tick(Press(1, InputButtons.Shoot));

            Assert.AreEqual(FighterState.Attack, f.State);
            Assert.AreEqual(1, f.Move.Frame, "招式推进中不该被重复按下重置回第 0 帧");
        }

        [Test]
        public void HoldingBoostThroughRealEdgePathGivesOneContinuousDash()
        {
            SimConfig cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), 2000);
            f.PlaceAt(Vec2.Zero, 0f, 0f);
            var edges = new InputEdgeQuantizer();

            float before = f.Boost.Current;
            Vec2 start = f.Position;

            for (int t = 0; t < 12; t++)
                f.Tick(edges.Build(t, InputButtons.Boost, false, 0, 0));

            Assert.AreEqual(FighterState.BoostDash, f.State, "按住 12 帧仍在滑行");
            Assert.Greater((f.Position - start).Length, 3.5f, "12 帧 BD 应滑出约 4.4m（22 m/s）");
            Assert.Less(before - f.Boost.Current, 40f, "按住不应连扣 BD 成本");
        }

        // ---------------------------------------------------------------- 受击状态

        [Test]
        public void GuardHoldsAltitudeDrainsBoostAndCancelsIntoBdOrWeapon()
        {
            FighterSim f = NewFighter(out _);
            f.PlaceAt(Vec2.Zero, 8f, 0f);

            f.Tick(Press(0, InputButtons.Guard));
            Assert.AreEqual(FighterState.Guard, f.State, "空中按下 Guard 进入防御");

            float boostBefore = f.Boost.Current;
            for (int i = 0; i < 30; i++) Idle(f); // 松开防御键仍保持防御、高度不变、气槽持续消耗

            Assert.AreEqual(FighterState.Guard, f.State, "未被 BD/武装取消且未过热前维持防御");
            Assert.AreEqual(8f, f.Height, 1e-4f, "防御期间维持高度不动");
            Assert.Less(f.Boost.Current, boostBefore - 5f, "防御期间持续消耗气槽");

            // 可被武装（主射）取消
            f.Tick(Press(f.ElapsedFrames, InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, f.State, "防御可被主射取消");

            // 重新开盾后可被 BD 取消
            FighterSim f2 = NewFighter(out _);
            f2.PlaceAt(Vec2.Zero, 8f, 0f);
            f2.Tick(Press(0, InputButtons.Guard));
            Idle(f2);
            f2.Tick(Press(f2.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(FighterState.BoostDash, f2.State, "防御可被 BD 取消");

            // 防御也可被双击方向 Step 取消
            FighterSim f3 = NewFighter(out _);
            f3.PlaceAt(Vec2.Zero, 8f, 0f);
            f3.Tick(Press(0, InputButtons.Guard));
            f3.Tick(TestMovesets.Frame(f3.ElapsedFrames, moveX: 1));
            Idle(f3);
            f3.Tick(TestMovesets.Frame(f3.ElapsedFrames, moveX: 1));
            Assert.AreEqual(FighterState.Step, f3.State, "防御可被双击方向 Step 取消");
        }

        [Test]
        public void GuardOverheatCancelsGuardAndDropsToGround()
        {
            FighterSim f = NewFighter(out _);
            f.PlaceAt(Vec2.Zero, 6f, 0f);
            f.Tick(Press(0, InputButtons.Guard));
            Assert.AreEqual(FighterState.Guard, f.State);

            // 一直维持防御直到过热
            int safety = 400;
            while (f.State == FighterState.Guard && safety-- > 0) Idle(f);

            Assert.IsTrue(f.Boost.Overheated, "防御持续耗气直至过热");
            Assert.AreEqual(FighterState.Fall, f.State, "空中过热立刻取消防御进入下落");

            // 继续推进直至落地
            for (int i = 0; i < 120 && !f.Grounded; i++) Idle(f);
            Assert.IsTrue(f.Grounded, "过热解除防御后落回地面");
            Assert.AreEqual(FighterState.Land, f.State, "落地进入过热着地硬直");
        }

        [Test]
        public void InputDuringHitstopIsBufferedNotLost()
        {
            FighterSim f = NewFighter(out _);
            f.ApplyHitstop(4);

            f.Tick(Press(f.ElapsedFrames, InputButtons.Boost)); // hitstop 中按下
            Assert.AreEqual(FighterState.Idle, f.State, "hitstop 期间不换状态");

            bool launched = false;
            for (int i = 0; i < 12 && !launched; i++)
            {
                Idle(f);
                if (f.State == FighterState.BoostDash) launched = true;
            }

            Assert.IsTrue(launched, "hitstop 仅 4–6 帧，正好落在其中的按键不该丢");
        }

        [Test]
        public void HitstopFreezesStateFrame()
        {
            FighterSim f = NewFighter(out _);
            f.ApplyHitstun(20);
            Idle(f);
            int stateFrame = f.StateFrame;
            int hitstun = f.HitstunFrames;

            f.ApplyHitstop(5);
            Idle(f);
            Idle(f);

            Assert.AreEqual(stateFrame, f.StateFrame, "hitstop 期间状态帧不推进");
            Assert.AreEqual(hitstun, f.HitstunFrames, "hitstop 期间硬直帧不消耗");
        }

        [Test]
        public void DownThenGetUpIsInvulnerableUntilIdle()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.ApplyDown(5);
            Assert.IsTrue(f.Invulnerable, "倒地期间不可被打");

            int guard = 0;
            while (f.State == FighterState.Down && guard++ < 100) Idle(f);
            Assert.AreEqual(FighterState.GetUp, f.State);

            guard = 0;
            while (f.State == FighterState.GetUp && guard++ < 200) Idle(f);

            Assert.AreEqual(FighterState.Idle, f.State);
            Assert.IsFalse(f.Invulnerable);
            Assert.Greater(cfg.GetUpInvulnerableFrames, 0);
        }
    }
}
