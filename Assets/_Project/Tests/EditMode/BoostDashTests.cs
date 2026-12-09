using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 各向 BD 与取消路线（本批按标定重建，
    /// 锚点与置信度见 项目私有标定文档（不入库））。
    ///
    /// 覆盖四件事：
    ///   1. 8 向量化与 9 个方向组的映射（正负号是**算出来的**，错了只会静默打偏）；
    ///   2. BD 位移方向由摇杆决定，锁定期不被瞄准轴吃掉（侧移 BD 的根本）；
    ///   3. 后向 BD 的两重惩罚（速度 ×0.90、连续次数 ×8/7 递增）；
    ///   4. 取消表（BD→射击 35% / BD→格斗 50% / Step→BD 立刻 / DashEnd 窗口）。
    ///
    /// 这里验的全是**逻辑行为**；"取消接起来顺不顺手"必须上机 + 干净运行判断（`G2-3` 主观部分）。
    /// </summary>
    public class BoostDashTests
    {
        private static FighterSim NewFighter(out SimConfig cfg, int cost = 2000, float height = 0f)
        {
            cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), cost);
            f.PlaceAt(Vec2.Zero, height, 0f);
            return f;
        }

        private static InputFrame Hold(int tick, InputButtons button) =>
            TestMovesets.Frame(tick, InputButtons.None, button);

        private static InputFrame HoldWithStick(int tick, InputButtons button, sbyte x, sbyte y) =>
            TestMovesets.Frame(tick, InputButtons.None, button, x, y);

        private static InputFrame PressWithStick(int tick, InputButtons button, sbyte x, sbyte y) =>
            TestMovesets.Frame(tick, button, button, x, y);

        private static InputFrame PressWhileHolding(int tick, InputButtons pressed, InputButtons held) =>
            TestMovesets.Frame(tick, pressed, held);

        private static void Idle(FighterSim f) => f.Tick(TestMovesets.Idle(f.ElapsedFrames));

        /// <summary>
        /// 按住 Boost 走完**起手段**（`BoostDashStartFrames`）。
        ///
        /// 现在短按不会立刻结束 BD（起手 20F 是"喷出去"的主体，见 `IsBoostDashOver`），
        /// 所以任何要测"松手之后"的用例，都得先过完这一段再松手。
        /// </summary>
        private static void HoldThroughDashStartup(FighterSim f, SimConfig cfg)
        {
            for (int i = 0; i < cfg.BoostDashStartFrames + 1; i++)
            {
                if (f.State != FighterState.BoostDash) return;
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            }
        }

        // ============================================================ 方向量化

        [Test]
        public void GroundSlideStopsFeedingFallOffsetToCameraAtTouchdown()
        {
            FighterSim fighter = NewFighter(out SimConfig cfg);
            fighter.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            HoldThroughDashStartup(fighter, cfg);
            Idle(fighter);
            int landedFrames = 0;
            float offset = 0f;
            for (int i = 0; i <= cfg.BoostDashEndFrames; i++)
            {
                float desired = CameraFeel.VerticalOffsetFor(fighter.VerticalSpeed, 1f, cfg);
                float next = CameraFeel.DampTowards(offset, desired, MechMath.SecondsPerFrame, cfg.CameraRiseOffsetSmoothTime);
                if (fighter.State == FighterState.Land && fighter.Height == 0f)
                {
                    landedFrames++;
                    Assert.AreEqual(0f, fighter.VerticalSpeed, "Ground contact must stop the fall at touchdown.");
                    Assert.LessOrEqual(next, offset, "The camera lift must decay from first contact.");
                }
                offset = next;
                Idle(fighter);
            }
            Assert.Greater(landedFrames, 1);
            Assert.IsTrue(fighter.State == FighterState.Land || fighter.State == FighterState.Idle);
        }

        private static void AssertDir(Vec2 stick, float reference, StepDir expected)
        {
            StepDir got = BoostDashQuantizer.Quantize(stick, reference, out _, out _);
            Assert.AreEqual(expected, got, "摇杆 " + stick + " 相对基轴 " + reference + " 应归到 " + expected);
        }

        [Test]
        public void QuantizerMapsStickToEightDirectionsAroundTheReferenceAxis()
        {
            // 本坐标系的符号来自 `WorldDirection`（right = (fwd.Y, −fwd.X)）：
            // 相对瞄准轴 **+90° 是左**。写成断言，改错了立刻红。
            AssertDir(new Vec2(0f, 1f), 0f, StepDir.Forward);
            AssertDir(new Vec2(-1f, 1f), 0f, StepDir.ForwardLeft);
            AssertDir(new Vec2(-1f, 0f), 0f, StepDir.Left);
            AssertDir(new Vec2(-1f, -1f), 0f, StepDir.BackLeft);
            AssertDir(new Vec2(0f, -1f), 0f, StepDir.Back);
            AssertDir(new Vec2(1f, -1f), 0f, StepDir.BackRight);
            AssertDir(new Vec2(1f, 0f), 0f, StepDir.Right);
            AssertDir(new Vec2(1f, 1f), 0f, StepDir.ForwardRight);
        }

        [Test]
        public void QuantizerRotatesWithTheReferenceAxis()
        {
            // 基轴转向 +90°（瞄准轴朝 +Y）后，"推前"必须跟着转，"推右"变成世界 +X
            const float halfPi = 1.5707964f;
            AssertDir(new Vec2(0f, 1f), halfPi, StepDir.Forward);
            AssertDir(new Vec2(1f, 0f), halfPi, StepDir.Right);

            // 无输入 = 沿基轴（本家「未输入方向时朝当前面向冲刺」）
            StepDir none = BoostDashQuantizer.Quantize(Vec2.Zero, halfPi, out float angle, out _);
            Assert.AreEqual(StepDir.Forward, none);
            Assert.AreEqual(halfPi, angle, 1e-4f);
        }

        [Test]
        public void OnlyTheBackSectorCountsAsBackward()
        {
            Assert.IsTrue(BoostDashQuantizer.IsBackward(StepDir.Back));
            Assert.IsFalse(BoostDashQuantizer.IsBackward(StepDir.BackLeft));
            Assert.IsFalse(BoostDashQuantizer.IsBackward(StepDir.BackRight));
            Assert.IsFalse(BoostDashQuantizer.IsBackward(StepDir.Forward));
        }

        [Test]
        public void ResolveGroupCoversAllNineAnimationGroups()
        {
            // 9 组一一对应（本家 P1 / P1L / P1R / P2S / P2SL / P2SR / P3SD / P3SDL / PNW）
            Assert.AreEqual(DashGroup.Ground, BoostDashQuantizer.ResolveGroup(true, false, false, StepDir.Forward));
            Assert.AreEqual(DashGroup.GroundLeft, BoostDashQuantizer.ResolveGroup(true, false, true, StepDir.Left));
            Assert.AreEqual(DashGroup.GroundRight, BoostDashQuantizer.ResolveGroup(true, false, true, StepDir.Right));

            Assert.AreEqual(DashGroup.Air, BoostDashQuantizer.ResolveGroup(false, false, false, StepDir.Forward));
            Assert.AreEqual(DashGroup.AirLeft, BoostDashQuantizer.ResolveGroup(false, false, true, StepDir.ForwardLeft));
            Assert.AreEqual(DashGroup.AirRight, BoostDashQuantizer.ResolveGroup(false, false, true, StepDir.ForwardRight));

            Assert.AreEqual(DashGroup.Dash, BoostDashQuantizer.ResolveGroup(true, true, true, StepDir.Forward));
            Assert.AreEqual(DashGroup.DashLeft, BoostDashQuantizer.ResolveGroup(true, true, true, StepDir.BackLeft));
            Assert.AreEqual(DashGroup.NoInput, BoostDashQuantizer.ResolveGroup(true, true, false, StepDir.Forward));
        }

        // ============================================================ 各向 BD

        [Test]
        public void DashFlowsAlongTheStickNotTowardTheLockTarget()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = new SimWorld(cfg);
            FighterSim me = world.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f);
            world.AddFighter(TestMovesets.Standard(), 2000, new Vec2(0f, 12f), 1.5707964f);
            world.EnableLockOn();

            // 一帧让锁定把瞄准轴写进来：目标在 +Y → 瞄准轴 90°
            world.Step(new[] { InputFrame.Empty(0), InputFrame.Empty(0) });
            Assert.IsTrue(me.HasLockTarget);
            Assert.AreEqual(1.5707964f, me.LockFacing, 0.01f);

            me.PlaceAt(Vec2.Zero, 20f, 0f); // 放空中，免得测到一半落地进硬直

            // 摇杆推「右」（相对瞄准轴）→ 世界方向 +X；机体朝向仍被锁定收向 +Y
            world.Step(new[]
            {
                new InputFrame(1, InputButtons.Boost, InputButtons.Boost, InputButtons.None, 1, 0),
                InputFrame.Empty(1),
            });

            Assert.AreEqual(FighterState.BoostDash, me.State);
            Assert.AreEqual(0f, me.DashFacing, 0.01f, "位移方向 = 摇杆方向（世界 +X），不是瞄准轴 +Y");
            Assert.Greater(me.Velocity.X, 15f, "确实往 +X 飞");
            Assert.AreEqual(0f, me.Velocity.Y, 0.5f, "锁定不该把 BD 拉向目标 —— 否则侧移 BD 做不出来");
            Assert.AreEqual(StepDir.Right, me.DashDirection);
            Assert.AreEqual(DashGroup.Dash, me.CurrentDashGroup);
        }

        [Test]
        public void StandingDashWithoutStickGoesAlongTheFacingDirection()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 0));

            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(0f, f.DashFacing, 1e-4f, "无方向输入 → 沿当前朝向直冲");
            Assert.Greater(f.Velocity.X, 15f);
            Assert.AreEqual(0f, f.Velocity.Y, 1e-3f);
            Assert.AreEqual(DashGroup.NoInput, f.CurrentDashGroup);
        }

        // ============================================================ 后向惩罚

        [Test]
        public void BackwardDashRunsSlowerThanForwardDash()
        {
            FighterSim fwd = NewFighter(out SimConfig cfg);
            fwd.PlaceAt(Vec2.Zero, 20f, 0f);
            fwd.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            float forwardSpeed = fwd.Velocity.Length;

            FighterSim back = NewFighter(out _);
            back.PlaceAt(Vec2.Zero, 20f, 0f);
            back.Tick(PressWithStick(0, InputButtons.Boost, 0, -1));
            float backSpeed = back.Velocity.Length;

            Assert.AreEqual(cfg.BoostSpeed, forwardSpeed, 0.05f);
            Assert.AreEqual(cfg.BoostSpeed * cfg.BackBoostSpeedScale, backSpeed, 0.05f,
                "S5.2：后 BD 速度 ×0.90");
            Assert.Less(backSpeed, forwardSpeed);
            Assert.AreEqual(StepDir.Back, back.DashDirection);
        }

        [Test]
        public void RepeatedBackwardDashesCostMoreEachTime()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.PlaceAt(Vec2.Zero, 20f, 0f);
            float full = f.Boost.Current;

            f.Tick(PressWithStick(0, InputButtons.Boost, 0, -1)); // 第 1 次后 BD
            Assert.AreEqual(1, f.BackDashStreak, "第一次后 BD 记一次");

            HoldThroughDashStartup(f, cfg);
            Idle(f); // 松手 → DashEnd
            Assert.AreEqual(FighterState.DashEnd, f.State);

            f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, 0, -1)); // 第 2 次后 BD
            Assert.AreEqual(FighterState.BoostDash, f.State, "DashEnd 里能立刻再喷（变向/续后）");
            Assert.AreEqual(2, f.BackDashStreak);

            float spent = full - f.Boost.Current;
            float twoBase = 2f * f.Boost.BoostDashCost;
            Assert.Greater(spent, twoBase + 1f,
                "第二次后 BD 的成本按 ×8/7 递增（本家：满槽 8 回变 7 回）");
        }

        [Test]
        public void ForwardDashResetsTheBackStreak()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.PlaceAt(Vec2.Zero, 20f, 0f);

            f.Tick(PressWithStick(0, InputButtons.Boost, 0, -1));
            Assert.AreEqual(1, f.BackDashStreak);

            HoldThroughDashStartup(f, cfg);
            Idle(f);
            f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, 0, 1)); // 转前向
            Assert.AreEqual(0, f.BackDashStreak, "非后向 BD 清零累计惩罚");
        }

        // ============================================================ DashEnd 收尾段

        [Test]
        public void ReleasingBoostEntersTheDashEndSegmentAndDecelerates()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            float dashSpeed = f.Velocity.Length;

            HoldThroughDashStartup(f, cfg);
            Idle(f); // 松手
            Assert.AreEqual(FighterState.DashEnd, f.State, "松手进收尾滑行段（标定 dash_end = 0.8s）");

            float first = f.Velocity.Length;
            Assert.Less(first, dashSpeed, "收尾段起点是 base 速（×4/6），不是上限");

            float previous = first;
            int frames = 0;
            while (f.State == FighterState.DashEnd && frames < 200)
            {
                Idle(f);
                frames++;
                if (f.State != FighterState.DashEnd) break;
                Assert.LessOrEqual(f.Velocity.Length, previous + 1e-3f, "收尾段速度单调不增");
                previous = f.Velocity.Length;
            }

            Assert.GreaterOrEqual(frames, cfg.BoostDashEndFrames - 2, "收尾段长度 ≈ BoostDashEndFrames（48F = 0.8s）");
            Assert.LessOrEqual(frames, cfg.BoostDashEndFrames + 1);
            Assert.AreEqual(FighterState.Fall, f.State, "空中收尾走完 → 交给重力");
        }

        [Test]
        public void GroundDashEndLandsImmediatelyOnTouchdown()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 0));

            int guard = 0;
            while (f.State != FighterState.DashEnd && guard++ < 400) Idle(f);
            Assert.AreEqual(FighterState.DashEnd, f.State);

            int frames = 0;
            while (f.State == FighterState.DashEnd && frames < 200) { Idle(f); frames++; }

            Assert.AreEqual(FighterState.Land, f.State, "低空 DashEnd 触地瞬间立刻转入着地硬直，不在地面拖完 48F 滑行");
            Assert.Greater(frames, 0, "松手后仍有短暂下坠减速过渡（约 8F），不是 0 帧瞬停");
            Assert.Less(frames, 16, "0.35m 悬浮高度下坠触地应远短于空中 48F 收尾段");

            int stun = 0;
            while (f.State == FighterState.Land && stun < 200) { Idle(f); stun++; }
            Assert.GreaterOrEqual(stun, cfg.LandingStunMinFrames - 2, "着地硬直从 20F（青着地）起");
            Assert.IsTrue(f.Boost.IsFull, "着地瞬间回满");
        }

        [Test]
        public void DashEndCanBeCancelledIntoAnotherDashWithANewDirection()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1)); // 前向
            HoldThroughDashStartup(f, cfg);
            Idle(f);
            Assert.AreEqual(FighterState.DashEnd, f.State);

            float before = f.Boost.Current;
            f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, -1, 0)); // 转左

            Assert.AreEqual(FighterState.BoostDash, f.State, "收尾段能再喷 BD 变向");
            Assert.AreEqual(StepDir.Left, f.DashDirection);
            Assert.Less(f.Boost.Current, before - 1f, "变向要付一次起手成本");
        }

        [Test]
        public void DashEndCanCutIntoAMoveImmediately()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            HoldThroughDashStartup(f, cfg);
            Idle(f);
            Assert.AreEqual(FighterState.DashEnd, f.State);

            f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.Shoot, InputButtons.None));

            Assert.AreEqual(FighterState.Attack, f.State, "收尾段 openAt 0：能立刻接招");
            Assert.AreEqual("br", f.Move.Row.Id);
        }

        // ============================================================ 取消表

        [Test]
        public void BoostDashToShootOpensEarlyForZunda()
        {
            // EXVS Zunda（BR↔BD 连射）：openAt 0.05（按段长 60F = 起手 3 帧内拦住，过 3 帧即可出枪）
            FighterSim early = NewFighter(out _, height: 20f);
            early.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            early.Tick(Hold(1, InputButtons.Boost)); // StateFrame = 1 (< 3F)
            Assert.AreEqual(FighterState.BoostDash, early.State);
            early.Tick(PressWhileHolding(early.ElapsedFrames, InputButtons.Shoot,
                InputButtons.Boost | InputButtons.Shoot));
            Assert.AreEqual(FighterState.BoostDash, early.State, "起手 3 帧内仍拦截，防第 0 帧误取消");

            FighterSim ready = NewFighter(out _, height: 20f);
            ready.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            while (ready.StateFrame < 4) ready.Tick(Hold(ready.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(FighterState.BoostDash, ready.State);
            ready.Tick(PressWhileHolding(ready.ElapsedFrames, InputButtons.Shoot,
                InputButtons.Boost | InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, ready.State, "过 3 帧后 BD 取消主射立刻成立（Zunda 节奏）");
        }

        [Test]
        public void AerialMainShotPreservesInertiaAndHoversDuringStartupAndActive()
        {
            FighterSim f = NewFighter(out _, height: 10f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 1, 0));
            while (f.StateFrame < 4) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            float heightBeforeShot = f.Height;

            f.Tick(PressWhileHolding(f.ElapsedFrames, InputButtons.Shoot, InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, f.State);
            Assert.Greater(f.Velocity.Length, 10f, "空中 BD 接主射必须保留水平惯性，不能一帧归零");

            // 前摇 + 持续帧内应悬停不直坠
            for (int i = 0; i < 9; i++) f.Tick(TestMovesets.Frame(f.ElapsedFrames));
            Assert.AreEqual(heightBeforeShot, f.Height, 1e-3f, "主射前摇与持续帧内不直坠");
        }

        [Test]
        public void ZundaRapidFireCyclesShootAndBoostDashRepeatedly()
        {
            FighterSim f = NewFighter(out _, height: 8f);
            int shotsFired = 0;

            for (int cycle = 0; cycle < 3; cycle++)
            {
                // 起手主射
                f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.Shoot, InputButtons.Shoot));
                Assert.AreEqual(FighterState.Attack, f.State, $"第 {cycle + 1} 枪应成功出枪");
                shotsFired++;

                // 等到 cancel_from (11F) 立刻 BD 取消
                while (f.State == FighterState.Attack && !f.CancelWindowOpen)
                    f.Tick(TestMovesets.Frame(f.ElapsedFrames));
                f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, 1, 0));
                Assert.AreEqual(FighterState.BoostDash, f.State, $"第 {cycle + 1} 枪后应能立刻 BD 取消");

                // BD 4 帧后即可立刻接下一枪
                while (f.StateFrame < 4) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            }

            Assert.AreEqual(3, shotsFired);
        }

        [Test]
        public void BoostDashToMeleeWaitsForHalfOfTheSegment()
        {
            FighterSim early = NewFighter(out _, height: 20f);
            early.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            while (early.StateFrame < 27) early.Tick(Hold(early.ElapsedFrames, InputButtons.Boost)); // 45%
            Assert.AreEqual(FighterState.BoostDash, early.State);
            early.Tick(PressWhileHolding(early.ElapsedFrames, InputButtons.Melee,
                InputButtons.Boost | InputButtons.Melee));
            Assert.AreEqual(FighterState.BoostDash, early.State, "段内 45% 还不能出格斗（openAt 0.50）");

            FighterSim late = NewFighter(out _, height: 20f);
            late.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            while (late.StateFrame < 33) late.Tick(Hold(late.ElapsedFrames, InputButtons.Boost)); // 55%
            Assert.AreEqual(FighterState.BoostDash, late.State);
            late.Tick(PressWhileHolding(late.ElapsedFrames, InputButtons.Melee,
                InputButtons.Boost | InputButtons.Melee));
            Assert.AreEqual(FighterState.Attack, late.State);
            Assert.AreEqual("bs", late.Move.Row.Id);
        }

        [Test]
        public void StepCanBeCancelledIntoBoostDashImmediately()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(TestMovesets.Frame(0, InputButtons.None, InputButtons.None, 0, 1));
            Idle(f);
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.None, InputButtons.None, 0, 1));
            Assert.AreEqual(FighterState.Step, f.State);

            f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, 0, 1));

            Assert.AreEqual(FighterState.BoostDash, f.State, "Step 立刻能被 BD 取消（Step BD 是主路径）");
        }

        [Test]
        public void BoostDashCanBeCancelledDirectlyIntoStep()
        {
            FighterSim f = NewFighter(out _, height: 10f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            Assert.AreEqual(FighterState.BoostDash, f.State);

            // BD 推进中按住 Boost 同时双击右侧方向 → 直接用 Step 取消 BD
            f.Tick(HoldWithStick(1, InputButtons.Boost, 1, 0));
            f.Tick(HoldWithStick(2, InputButtons.Boost, 0, 0));
            f.Tick(HoldWithStick(3, InputButtons.Boost, 1, 0));

            Assert.AreEqual(FighterState.Step, f.State, "BD 中双击方向必须能直接用 Step 取消");
            Assert.IsTrue(f.Invulnerable, "Step 取消起手应带无敌帧");
        }

        [Test]
        public void CancelTablePinsTheReverseEngineeredOpenings()
        {
            // 表里的百分比就是本家 exitTime 的逻辑等价物（0.0 = 立即可切、0.9 = 末尾才切）。
            // 这几条写死在断言里：改窗口必须改这里，不能偷偷调。
            Assert.AreEqual(0.00f, CancelTable.OpenAtFor(FighterState.BoostDash, CancelTag.BoostDash), 1e-4f);
            Assert.AreEqual(0.05f, CancelTable.OpenAtFor(FighterState.BoostDash, CancelTag.Shoot), 1e-4f);
            Assert.AreEqual(0.50f, CancelTable.OpenAtFor(FighterState.BoostDash, CancelTag.Melee), 1e-4f);
            Assert.AreEqual(0.00f, CancelTable.OpenAtFor(FighterState.BoostDash, CancelTag.Step), 1e-4f);
            Assert.AreEqual(0.00f, CancelTable.OpenAtFor(FighterState.Step, CancelTag.BoostDash), 1e-4f);
            Assert.AreEqual(-1f, CancelTable.OpenAtFor(FighterState.Hitstun, CancelTag.BoostDash), 1e-4f,
                "受击不可取消（本家规则 8：openAt 1.0 等于不开）");
            Assert.Greater(CancelTable.RuleCount, 8);

            // 进度是"只涨不回落"的：过段瞬间窗口不能重新关上
            Assert.IsTrue(CancelTable.CanCancel(FighterState.BoostDash, CancelTag.Shoot, 0.9f));
            Assert.IsFalse(CancelTable.CanCancel(FighterState.BoostDash, CancelTag.Shoot, 0.02f));
        }

        [Test]
        public void DashEndCannotStepWithinTheBoostDashCooldown()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            HoldThroughDashStartup(f, cfg);
            Idle(f);
            Assert.AreEqual(FighterState.DashEnd, f.State);

            // 收尾段第 1 帧双击方向：应被 12F 的「BD 硬直」拦下
            f.Tick(HoldWithStick(f.ElapsedFrames, InputButtons.None, 0, 1));
            Idle(f);
            f.Tick(HoldWithStick(f.ElapsedFrames, InputButtons.None, 0, 1));
            Assert.AreNotEqual(FighterState.Step, f.State, "BD 结束后 12F 内不能 Step");

            for (int i = 0; i < cfg.BoostDashNoStepFrames + 20; i++) Idle(f);
            f.Tick(HoldWithStick(f.ElapsedFrames, InputButtons.None, 0, 1));
            Idle(f);
            f.Tick(HoldWithStick(f.ElapsedFrames, InputButtons.None, 0, 1));
            Assert.AreEqual(FighterState.Step, f.State, "冷却过后 Step 恢复");
        }

        // ============================================================ 悬浮保高

        /// <summary>
        /// 空中 BD 保持高度（2026-12-06 硬规则）。
        ///
        /// 上一版用"轻重力（gravityScale 0.6）+ 起手初速"让 BD 飘着落，
        /// 结果是**一边喷一边缓慢掉高度** —— 玩家看到的是"喷了但没托住"。
        /// 喷射悬浮的语义就是推力抵消重力，抵消不彻底等于没抵消。
        /// 现在 BD 期间垂直方向不积分：从几米起手就停在几米。
        /// </summary>
        [Test]
        public void AirBoostDashHoldsItsAltitude()
        {
            FighterSim f = NewFighter(out _, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));

            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(20f, f.Height, 1e-3f, "起手不许把机体往下拽");

            for (int i = 0; i < 30; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));

            Assert.AreEqual(FighterState.BoostDash, f.State, "30 帧还没到段尾（60F）");
            Assert.AreEqual(20f, f.Height, 1e-3f, "空中 BD 保持高度：垂直方向不积分");
            Assert.AreEqual(0f, f.VerticalSpeed, 1e-5f, "垂直速度恒为 0");
        }

        [Test]
        public void PressingBoostWhileFallingStopsTheDropImmediately()
        {
            FighterSim f = NewFighter(out _, height: 40f);

            // 先自由下落一段，确认真的在掉
            for (int i = 0; i < 20; i++) f.Tick(TestMovesets.Idle(f.ElapsedFrames));
            Assert.Less(f.VerticalSpeed, -1f, "下落中（前提成立才谈得上'止住'）");

            f.Tick(PressWithStick(f.ElapsedFrames, InputButtons.Boost, 0, 1));
            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(0f, f.VerticalSpeed, 1e-5f, "起手瞬间把下落速度清掉");

            float locked = f.Height;
            for (int i = 0; i < 30; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(locked, f.Height, 1e-3f, "喷起来之后高度不再变化");
        }

        [Test]
        public void GroundBoostDashLiftsOffToTheHoverHeight()
        {
            FighterSim f = NewFighter(out SimConfig cfg);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));

            Assert.AreEqual(FighterState.BoostDash, f.State);
            Assert.AreEqual(cfg.BoostDashHoverHeight, f.Height, 1e-3f, "地面 BD 起手离地到悬浮高度");

            for (int i = 0; i < 20; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            Assert.AreEqual(cfg.BoostDashHoverHeight, f.Height, 1e-3f,
                "低空悬浮推进：不会掉回地面变成'贴地蹭'");
        }

        [Test]
        public void AltitudeIsHeldOnlyWhileDashing()
        {
            FighterSim f = NewFighter(out _, height: 30f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            for (int i = 0; i < 10; i++) f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));

            float held = f.Height;
            Assert.AreEqual(30f, held, 1e-3f);

            // 松手 → BD 结束 → DashEnd → 重力接管
            for (int i = 0; i < 60; i++) f.Tick(TestMovesets.Idle(f.ElapsedFrames));
            Assert.Less(f.Height, held - 1f, "松手后开始掉高度（BD 结束不许悬停）");
        }

        // ============================================================ 跳取消继承惯性

        /// <summary>
        /// BD → 跳 时**保留横向冲量**（2026-12-06）。
        ///
        /// 旧实现把水平速度清零，理由是"Jump 态没人改 Velocity，留着会一直横着飘"。
        /// 但清零的代价是 BD→跳 变成"原地拔高"：玩家喷了一下再按跳，机体在水平方向**停住**，
        /// 冲量白给。正确解法不是清零，而是留着 + 衰减（`DampAirInertia`）。
        /// </summary>
        [Test]
        public void JumpCancelFromBoostDashKeepsLateralInertia()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            Assert.AreEqual(FighterState.BoostDash, f.State);

            float dashSpeed = f.Velocity.Length;
            float dashDirX = f.Velocity.Normalized.X;

            f.Tick(PressWithStick(1, InputButtons.Jump, 0, 0));

            Assert.AreEqual(FighterState.Jump, f.State, "BD 中按跳转上升");
            Assert.AreEqual(dashSpeed * cfg.AirBoostDashInheritScale, f.Velocity.Length, 0.5f,
                "BD 的横向速度要带进跳里（不是清零）");
            Assert.AreEqual(dashDirX, f.Velocity.Normalized.X, 1e-3f, "只继承长度，方向不变");
        }

        [Test]
        public void InheritedInertiaDecaysToZero()
        {
            FighterSim f = NewFighter(out SimConfig cfg, height: 20f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            f.Tick(PressWithStick(1, InputButtons.Jump, 0, 0));

            float previous = f.Velocity.Length;
            Assert.Greater(previous, 10f, "前提：确实带着 BD 的速度");

            int framesToStop = 0;
            for (int i = 0; i < 200; i++)
            {
                f.Tick(TestMovesets.Idle(f.ElapsedFrames));
                float now = f.Velocity.Length;
                Assert.LessOrEqual(now, previous + 1e-4f, "惯性只减不增（第 " + i + " 帧）");
                previous = now;
                if (now <= SimConfig.Epsilon) { framesToStop = i + 1; break; }
            }

            // 22 m/s ÷ (AirInertiaDeceleration 20 m/s²) ≈ 1.1 秒 ≈ 66 帧
            Assert.Greater(framesToStop, 0, "惯性最终必须衰减到 0（否则一次 BD = 无限位移）");
            Assert.Greater(framesToStop, 30, "不许在一瞬间就把冲量抹掉");
            Assert.Less(framesToStop, 130, "也不许滑太久（超过 2 秒就是'空中滑翔机'）");
        }

        [Test]
        public void InheritedInertiaActuallyCarriesTheFighter()
        {
            FighterSim f = NewFighter(out _, height: 30f);
            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            f.Tick(PressWithStick(1, InputButtons.Jump, 0, 0));
            float x0 = f.Position.X;

            for (int i = 0; i < 30; i++) f.Tick(TestMovesets.Idle(f.ElapsedFrames));

            Assert.Greater(f.Position.X - x0, 5f,
                "跳取消 BD 之后机体要继续往前飞一段 —— 这才是'继承惯性'，不是原地拔高");
        }

        [Test]
        public void GroundJumpStartsWithNoInertia()
        {
            FighterSim f = NewFighter(out _);
            f.Tick(PressWithStick(0, InputButtons.Jump, 0, 0));

            Assert.AreEqual(FighterState.Jump, f.State);
            Assert.AreEqual(0f, f.Velocity.Length, 1e-3f, "地面起跳是原地拔高，本来就没有横向惯性");
        }

        // ============================================================ BD 距离

        /// <summary>
        /// 把一次 BD 跑到完全停下，返回水平位移（米）。
        /// 起点在空中，避免落地硬直打断测量。
        /// </summary>
        private static float MeasureDashTravel(SimConfig cfg, int holdFrames)
        {
            FighterSim f = NewFighter(out _, height: 100f); // 高空：整段都不会落地
            f.PlaceAt(Vec2.Zero, 100f, 0f);
            float x0 = f.Position.X;

            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));
            for (int i = 0; i < holdFrames; i++)
            {
                if (f.State != FighterState.BoostDash) break;
                f.Tick(Hold(f.ElapsedFrames, InputButtons.Boost));
            }

            int guard = 0;
            while (guard++ < 600)
            {
                if (f.State != FighterState.BoostDash && f.State != FighterState.DashEnd) break;
                f.Tick(TestMovesets.Idle(f.ElapsedFrames));
            }

            return f.Position.X - x0;
        }

        /// <summary>
        /// 点一下 Boost（短按）走多远 —— 本次需求的核心数值。
        ///
        /// 改前：起手只维持 1 帧就跳进收尾段（24F = 0.4s）→ 约 **3.2m**，玩家感受是"喷了一下没动"。
        /// 改后：起手段 20F（0.333s，对齐标定 `dash_start` 10f@30fps）+ 收尾 48F（0.8s）→ 约 **13m**。
        ///
        /// 场地 120m，13m ≈ 11% 场地宽度。本家资料里"一次 boost 用尽"是 6–14 单位，
        /// 按同尺度折算正好落在这个区间 —— 也就是说改前是**短了一半以上**，不是"稍微短一点"。
        /// </summary>
        [Test]
        public void AQuickTapCoversAboutThirteenMeters()
        {
            SimConfig cfg = TestMovesets.Config();
            float travel = MeasureDashTravel(cfg, holdFrames: 0);

            Assert.Greater(travel, 10f,
                "点喷不能只走 3 米（那是'喷了一下没动'）；实测 " + travel.ToString("0.0") + "m");
            Assert.Less(travel, 18f, "也不该一按就飞半个场地；实测 " + travel.ToString("0.0") + "m");
        }

        [Test]
        public void HoldingForOneSecondCoversAboutTwentySevenMeters()
        {
            SimConfig cfg = TestMovesets.Config();
            float travel = MeasureDashTravel(cfg, holdFrames: cfg.BoostDashSegmentFrames); // 60F = 1s

            Assert.Greater(travel, 24f, "按住 1 秒应走约 27m；实测 " + travel.ToString("0.0") + "m");
            Assert.Less(travel, 33f, "实测 " + travel.ToString("0.0") + "m");
        }

        [Test]
        public void AFullTankCarriesAcrossMostOfTheArena()
        {
            SimConfig cfg = TestMovesets.Config();
            float travel = MeasureDashTravel(cfg, holdFrames: 100000); // 一直按住到过热

            // 满槽 100 → 先扣一次起手成本（≈16.7）→ 剩 83.3 ÷ 23.3/s ≈ 3.6s ≈ 214F × 22 m/s ≈ 78m
            Assert.Greater(travel, 70f,
                "满槽按住应能横穿场地的绝大部分（主战区 120m）；实测 " + travel.ToString("0.0") + "m");
            Assert.Less(travel, 95f, "但不该一张地图一趟走完；实测 " + travel.ToString("0.0") + "m");
        }

        [Test]
        public void DashStartupCannotBeCutShort()
        {
            SimConfig cfg = TestMovesets.Config();
            FighterSim f = NewFighter(out _, height: 100f);
            f.PlaceAt(Vec2.Zero, 100f, 0f);

            f.Tick(PressWithStick(0, InputButtons.Boost, 0, 1));

            // 立刻松手：起手段整整 20F 内都不许结束（起手那一帧 + 后面 19 帧）
            for (int i = 0; i < cfg.BoostDashStartFrames - 1; i++)
            {
                f.Tick(TestMovesets.Idle(f.ElapsedFrames));
                Assert.AreEqual(FighterState.BoostDash, f.State,
                    "起手段内（第 " + (i + 1) + " 帧）松手也不结束 —— 这一整段是'喷出去'的主体");
            }

            f.Tick(TestMovesets.Idle(f.ElapsedFrames));
            Assert.AreEqual(FighterState.DashEnd, f.State, "走完起手段才允许进收尾段");
        }
    }
}
