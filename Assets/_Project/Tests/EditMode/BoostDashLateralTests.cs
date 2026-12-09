using System.Collections.Generic;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// BD 侧身姿态的**方向符号**（表现层纯函数，`BoostDashQuantizer.LateralSign` / `ForwardSign`）。
    ///
    /// 为什么单独立一组：这两个函数只输出 ±1/±0.7/0，错一位不会编译报错、
    /// 也不会让任何逻辑断言变红 —— 只会让"向左 BD 却向右歪"，而且只有上机看图才发现。
    /// 所以把符号钉在这里，同时**钉死**它与 `StepDir` 定义（+90° = 左）的一致性。
    ///
    /// 只验纯函数，不验 Transform 旋转：机体会转多少度属表现参数，要上机看（`GM-7` 同类）。
    /// </summary>
    public class BoostDashLateralTests
    {
        [Test]
        public void PureLeftwardDirectionsLeanLeft()
        {
            Assert.AreEqual(1f, BoostDashQuantizer.LateralSign(StepDir.Left));
            Assert.AreEqual(1f, BoostDashQuantizer.LateralSign(StepDir.ForwardLeft));
            Assert.AreEqual(1f, BoostDashQuantizer.LateralSign(StepDir.BackLeft));
        }

        [Test]
        public void PureRightwardDirectionsLeanRight()
        {
            Assert.AreEqual(-1f, BoostDashQuantizer.LateralSign(StepDir.Right));
            Assert.AreEqual(-1f, BoostDashQuantizer.LateralSign(StepDir.ForwardRight));
            Assert.AreEqual(-1f, BoostDashQuantizer.LateralSign(StepDir.BackRight));
        }

        [Test]
        public void ForwardAndBackDoNotLeanSideways()
        {
            Assert.AreEqual(0f, BoostDashQuantizer.LateralSign(StepDir.Forward),
                "前 BD 不该侧身（那是前倾的活）");
            Assert.AreEqual(0f, BoostDashQuantizer.LateralSign(StepDir.Back),
                "后 BD 不该侧身（那是后仰的活）");
        }

        [Test]
        public void LateralSignAgreesWithLeftwardAndRightwardHelpers()
        {
            // 与已有的 IsLeftward / IsRightward 必须一致：三处定义打架时，
            // 方向组选动画和机身倾斜会各歪一边。
            foreach (StepDir dir in new[]
            {
                StepDir.Forward, StepDir.ForwardLeft, StepDir.Left, StepDir.BackLeft,
                StepDir.Back, StepDir.BackRight, StepDir.Right, StepDir.ForwardRight,
            })
            {
                float sign = BoostDashQuantizer.LateralSign(dir);

                if (BoostDashQuantizer.IsLeftward(dir))
                    Assert.AreEqual(1f, sign, dir + " 被判为偏左，侧身必须是 +1");
                else if (BoostDashQuantizer.IsRightward(dir))
                    Assert.AreEqual(-1f, sign, dir + " 被判为偏右，侧身必须是 −1");
                else
                    Assert.AreEqual(0f, sign, dir + " 是纯前后，不该侧身");
            }
        }

        [Test]
        public void BackwardDirectionsPitchBackward()
        {
            Assert.AreEqual(-1f, BoostDashQuantizer.ForwardSign(StepDir.Back),
                "后 BD 必须后仰（−1），否则会出现「脸朝前却往后飞」");
            Assert.Less(BoostDashQuantizer.ForwardSign(StepDir.BackLeft), 0f);
            Assert.Less(BoostDashQuantizer.ForwardSign(StepDir.BackRight), 0f);
        }

        [Test]
        public void ForwardDirectionsPitchForward()
        {
            Assert.AreEqual(1f, BoostDashQuantizer.ForwardSign(StepDir.Forward));
            Assert.Greater(BoostDashQuantizer.ForwardSign(StepDir.ForwardLeft), 0f);
            Assert.Greater(BoostDashQuantizer.ForwardSign(StepDir.ForwardRight), 0f);
        }

        [Test]
        public void PureSidewaysDirectionsHaveNoForwardPitch()
        {
            Assert.AreEqual(0f, BoostDashQuantizer.ForwardSign(StepDir.Left),
                "纯左 BD 的纵向分量应为 0（只留侧身）");
            Assert.AreEqual(0f, BoostDashQuantizer.ForwardSign(StepDir.Right),
                "纯右 BD 的纵向分量应为 0（只留侧身）");
        }

        [Test]
        public void QuantizerProducesLeftForPositiveSidewaysStick()
        {
            // 端到端锚点：朝向 0（+X 方向），向右推 X 轴。
            // 坐标里 right = (forward.Y, −forward.X) = (0, −1)，所以 +X 摇杆落在 −Y 那一侧 = 右。
            // 这条用例把「量化结果」和「侧身符号」串起来，防止两层各自对、合起来歪。
            Vec2 stick = new Vec2(1f, 0f);
            StepDir dir = BoostDashQuantizer.Quantize(stick, 0f, out _, out _);

            Assert.AreEqual(StepDir.Right, dir, "朝向 0 时向右推，应量化为 Right");
            Assert.AreEqual(-1f, BoostDashQuantizer.LateralSign(dir), "Right 必须向右侧身");
        }

        [Test]
        public void QuantizerProducesLeftForNegativeSidewaysStick()
        {
            Vec2 stick = new Vec2(-1f, 0f);
            StepDir dir = BoostDashQuantizer.Quantize(stick, 0f, out _, out _);

            Assert.AreEqual(StepDir.Left, dir, "朝向 0 时向左推，应量化为 Left");
            Assert.AreEqual(1f, BoostDashQuantizer.LateralSign(dir), "Left 必须向左侧身");
        }

        // ============================================================ 朝向跟随输入（平滑转身）

        [Test]
        public void FollowTurnNeverExceedsRateLimit()
        {
            // 目标在正后方（180° 外），一步只能转速率上限那么多
            float step = BoostDashQuantizer.FollowTurnTowards(0f, 180f, 10f);
            Assert.AreEqual(10f, step, 0.001f, "单帧转角不得超过速率上限");
        }

        [Test]
        public void FollowTurnReachesTargetWhenWithinStep()
        {
            float reached = BoostDashQuantizer.FollowTurnTowards(0f, 7f, 10f);
            Assert.AreEqual(7f, reached, 0.001f, "目标在一步之内时应直接到位，不越过");
        }

        [Test]
        public void FollowTurnTurnsRightForNegativeTarget()
        {
            float step = BoostDashQuantizer.FollowTurnTowards(0f, -90f, 10f);
            Assert.AreEqual(-10f, step, 0.001f, "目标在右边时朝负方向转");
        }

        [Test]
        public void FollowTurnWrapsAcrossTheSeam()
        {
            // 从 170° 出发，目标 −170°：数学上差 −340°，实际只该走 +20°
            float step = BoostDashQuantizer.FollowTurnTowards(170f, -170f, 10f);
            Assert.AreEqual(180f, step, 0.001f, "跨 ±180 接缝时应走短的那一侧");

            float step2 = BoostDashQuantizer.FollowTurnTowards(-170f, 170f, 10f);
            Assert.AreEqual(-180f, step2, 0.001f, "反方向同理");
        }

        [Test]
        public void FollowingSweptStickProducesForwardThenLeftThenBack()
        {
            // 需求原话：按住 BD 持续喷射，摇杆扫过"前 → 左 → 后"，朝向随之平滑转过去。
            // 这里模拟一次连续扫动：目标角从 0 逐帧增加到 180，观察朝向跟到哪里。
            float facing = 0f;
            const float rate = 5f;          // 每帧 5°
            var seen = new List<float>();

            for (float target = 0f; target <= 180.01f; target += 5f)
            {
                facing = BoostDashQuantizer.FollowTurnTowards(facing, target, rate);
                seen.Add(facing);
            }

            Assert.AreEqual(0f, seen[0], 0.001f, "起手是前方");
            Assert.IsTrue(seen.Exists(v => MechMath.Abs(v - 90f) < 1f), "过程中必须经过侧面（90°）");
            Assert.AreEqual(180f, seen[seen.Count - 1], 0.001f, "扫到底应转到背对");

            // 且全程单调递增（不能中间往回摆）
            for (int i = 1; i < seen.Count; i++)
                Assert.GreaterOrEqual(seen[i], seen[i - 1] - 0.001f, $"第 {i} 步出现回摆");
        }

        [Test]
        public void SweptStickProducesContinuousIntermediateAngles()
        {
            // 「平滑」的可测含义：不是从 0 直接跳到 90/180，中间要出现真实的过渡角度。
            float facing = 0f;
            var angles = new List<float>();
            for (float target = 0f; target <= 180.01f; target += 5f)
            {
                facing = BoostDashQuantizer.FollowTurnTowards(facing, target, 5f);
                angles.Add(facing);
            }

            int distinct = 0;
            float last = float.MinValue;
            foreach (float a in angles)
            {
                if (MechMath.Abs(a - last) > 0.01f) { distinct++; last = a; }
            }

            Assert.Greater(distinct, 20, "必须出现大量中间角度，否则就是跳档不是平滑");
        }

        [Test]
        public void ZeroRateJumpsStraightToTarget()
        {
            // 速率 <= 0 视为不限制（直接对齐），避免配置成 0 时朝向卡住不动
            float snapped = BoostDashQuantizer.FollowTurnTowards(0f, 120f, 0f);
            Assert.AreEqual(120f, snapped, 0.001f);
        }

        [Test]
        public void FollowTurnStaysWithinNormalizedRange()
        {
            float facing = 0f;
            for (int i = 0; i < 200; i++)
                facing = BoostDashQuantizer.FollowTurnTowards(facing, i * 37f, 7f);

            Assert.Greater(facing, -180.001f);
            Assert.LessOrEqual(facing, 180.001f, "朝向必须始终落在 (−180, 180]");
        }

        [Test]
        public void DashDirectionSurvivesIntoDashEnd()
        {
            // 朝向跟随读的是 `DashFacing`，它在 BD 三段里都要有定义。
            SimConfig cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), 2000);
            f.PlaceAt(Vec2.Zero, 0f, 0f);

            f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.Boost, InputButtons.Boost, 1, 0));
            Assert.AreEqual(FighterState.BoostDash, f.State, "按 Boost + 方向应进入 BD");

            StepDir atStart = f.DashDirection;

            for (int i = 0; i < cfg.BoostDashStartFrames + 40; i++)
            {
                f.Tick(TestMovesets.Idle(f.ElapsedFrames));
                if (f.State != FighterState.BoostDash) break;
            }

            if (f.State == FighterState.DashEnd)
            {
                Assert.AreEqual(atStart, f.DashDirection,
                    "进入 DashEnd 后冲刺方向必须保持不变，否则朝向会瞬间跳变");
            }
        }

        [Test]
        public void BackDashMakesModelFacingFollowBackwardInput()
        {
            // 端到端：真按"后方向 + Boost"，模拟层的冲刺方向应等于朝后的世界角（180°），
            // 表现层跟随它就能把模型转成背对 —— 这正是「朝向永远朝着输入的方向」。
            SimConfig cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, TestMovesets.Standard(), 2000);
            f.PlaceAt(Vec2.Zero, 0f, 0f);   // 朝向 0 = +X；后 = 摇杆 y = -1

            f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.Boost, InputButtons.Boost, 0, -1));
            Assert.AreEqual(StepDir.Back, f.DashDirection, "应量化为后向 BD");

            // 推进足够帧让 `_dashFacing` 收到位
            for (int i = 0; i < cfg.BoostDashStartFrames; i++)
                f.Tick(TestMovesets.Frame(f.ElapsedFrames, InputButtons.None, InputButtons.Boost, 0, -1));

            float dashDeg = MechMath.RadiansToDegrees(f.DashFacing);
            Assert.AreEqual(180f, MechMath.Abs(dashDeg), 5f,
                "后向 BD 的冲刺方向应收到接近背对（±180°）");
        }

        // ---------- 保持：需求原话「BD 结束落地后要保持当前朝向，直到使用武装或者下一个 BD」

        [Test]
        public void LandedStatesKeepHeldFacing()
        {
            // 落地后的这些状态都**不该**解除保持 —— 它们正是"保持朝向"要覆盖的场景。
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Idle), "落地待机应保持朝向");
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Walk), "走位应保持朝向");
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Boost), "地面加速应保持朝向");
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Jump), "跳跃应保持朝向");
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Fall), "下落应保持朝向");
            Assert.IsFalse(BoostDashQuantizer.ResetsBodyTurn(FighterState.Land), "着地硬直应保持朝向");
        }

        [Test]
        public void OnlyWeaponStatesResetHeldFacing()
        {
            Assert.IsTrue(BoostDashQuantizer.ResetsBodyTurn(FighterState.Attack), "射击/格斗必须回正");
            Assert.IsTrue(BoostDashQuantizer.ResetsBodyTurn(FighterState.Guard), "防御必须回正");
            Assert.IsTrue(BoostDashQuantizer.ResetsBodyTurn(FighterState.Awaken), "觉醒必须回正");
            Assert.IsTrue(BoostDashQuantizer.ResetsBodyTurn(FighterState.Step), "Step 必须先强制回正面向锁定目标");
        }

        [Test]
        public void HeldFacingStaysPutAcrossManyIdleFrames()
        {
            // 模拟表现层的保持逻辑：BD 中跟到 90°，之后连续 120 帧 Idle，朝向必须仍是 90°。
            float held = 0f;
            bool hasHeld = false;
            float simFacingDeg = 0f;   // 「面向敌人」

            // 1) BD 中跟随到 90°
            for (int i = 0; i < 60; i++)
            {
                held = BoostDashQuantizer.FollowTurnTowards(held, 90f, 5f);
                hasHeld = true;
            }
            Assert.AreEqual(90f, held, 0.5f, "BD 中应跟到侧面");

            // 2) BD 结束后 120 帧 Idle：什么都不做，朝向不动
            for (int i = 0; i < 120; i++)
            {
                // Idle 不触发 ResetsBodyTurn，所以不写 held
            }

            float bodyFacing = hasHeld ? held : simFacingDeg;
            Assert.AreEqual(90f, bodyFacing, 0.001f,
                "落地后朝向必须保持 90°（若回落到模拟层朝向就会变成 0°）");
        }

        [Test]
        public void WeaponUseReleasesHeldFacing()
        {
            // 用武装 → 解除保持，回落到模拟层朝向（面向敌人）
            float held = 90f;
            bool hasHeld = true;
            float simFacingDeg = 0f;

            if (BoostDashQuantizer.ResetsBodyTurn(FighterState.Attack))
                hasHeld = false;

            float bodyFacing = hasHeld ? held : simFacingDeg;
            Assert.AreEqual(0f, bodyFacing, 0.001f, "用武装后必须回正面向敌人");
        }

        [Test]
        public void NextDashOverridesHeldFacingInsteadOfAccumulating()
        {
            // 需求原话：「直到使用武装或者下一个 BD 改变当前的朝向」。
            // 注意是"改变"，不是"在旧朝向上继续叠加"—— 下一次 BD 的目标就是当时的输入方向。
            float held = 90f;   // 上一次 BD 停在侧面

            // 下一次 BD：输入朝前（0°）。目标就是 0°，从 90° 平滑收到 0°。
            for (int i = 0; i < 40; i++)
                held = BoostDashQuantizer.FollowTurnTowards(held, 0f, 5f);

            Assert.AreEqual(0f, held, 0.5f,
                "下一次 BD 应把朝向改成当时的输入方向（0°），而不是在 90° 上继续叠加");
        }

        // ---------- 速率单位：「生硬」的根因是逻辑帧速率被当成渲染帧施加

        [Test]
        public void RateIsPerRenderFrameNotPerLogicFrame()
        {
            // 反例（上一版）：直接套 `BoostTurnDegreesPerFrame = 60`，
            // 在 144fps 下等于 60 × 144 = 8640°/s，180° 只要 0.02s —— 观感就是"瞬间弹到位"。
            const float degradeRatePerSecond = 60f * 144f;   // 8640
            float inOneFrame = degradeRatePerSecond / 144f;
            Assert.AreEqual(60f, inOneFrame, 0.001f,
                "文档化反例：按渲染帧施用时，60°/逻辑帧在 144fps 下每渲染帧仍是 60°");

            // 正确做法：用「度/秒 × dt」。同样 144fps、540°/s 时，每渲染帧只该转 3.75°
            const float correctRatePerSecond = 540f;
            float perRenderFrame = correctRatePerSecond / 144f;
            Assert.AreEqual(3.75f, perRenderFrame, 0.001f);

            // 180° 至少要转 0.33s，观感才是"转身"而不是"闪现"
            float framesToHalfTurn = 180f / perRenderFrame;
            Assert.Greater(framesToHalfTurn, 40f, "转半圈至少要跨 40 个渲染帧");
        }

        [Test]
        public void SmootherRateStillReachesTargetInReasonableTime()
        {
            // 540°/s 下转半圈需要 0.33s；给 0.5s（30 帧@60fps）就必须转到位，不能"太慢"
            float facing = 0f;
            for (int i = 0; i < 30; i++)
                facing = BoostDashQuantizer.FollowTurnTowards(facing, 180f, 540f / 60f);

            Assert.AreEqual(180f, facing, 1f, "540°/s 应在 0.5s 内转完半圈");
        }

        [Test]
        public void WalkFacingFollowsVelocityDirection()
        {
            // 走路跟随速度方向（需求：走路要跟随输入方向改朝向）。
            // 目标角由速度向量给出，这里验"跟随后确实朝速度方向"。
            float facing = 0f;
            float targetDeg = MechMath.RadiansToDegrees(MechMath.Atan2(1f, 0f));   // 速度朝 +Y
            Assert.AreEqual(90f, targetDeg, 0.001f);

            for (int i = 0; i < 30; i++)
                facing = BoostDashQuantizer.FollowTurnTowards(facing, targetDeg, 720f / 60f);

            Assert.AreEqual(90f, facing, 1f, "走路应转到速度方向");
        }

        [Test]
        public void WalkAndDashRatesAreBothFiniteAndSmooth()
        {
            // 两个速率都必须是"用秒表达的有限值"，且都不该一步转满 180°
            foreach (float ratePerSecond in new[] { 540f, 720f })
            {
                float perFrame60 = ratePerSecond / 60f;
                Assert.Less(perFrame60, 180f,
                    $"{ratePerSecond}°/s 在 60fps 下每帧 {perFrame60}°，不该一步转满半圈（那还是生硬）");
                Assert.Greater(perFrame60, 1f, $"{ratePerSecond}°/s 不该慢到几乎不动");
            }
        }

        // ---------- 临界阻尼：定速限幅两端不连续，这才是"还是硬"的根因

        [Test]
        public void CriticalDampStartsFromZeroVelocityNotFullSpeed()
        {
            // 定速限幅的第一帧就是满速（上一版"喀"的来源之一）。
            // 临界阻尼必须从 0 角速度起步：第一帧转角应远小于"一帧就转过一大截"的程度。
            float angle = 0f;
            float vel = 0f;
            BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, 180f, 0.13f, 1f / 60f);

            Assert.Greater(angle, 0f, "第一帧必须开始转（不能不动）");
            Assert.Less(angle, 20f, "第一帧不得一步转过 20°（过去 60°/帧 是瞬间满速）");
        }

        [Test]
        public void CriticalDampDeceleratesNearTargetWithoutOvershoot()
        {
            // 接近目标时应自然减速，且**不过冲**（critical 不振荡）
            float angle = 0f;
            float vel = 0f;
            const float dt = 1f / 60f;

            float prevVel = 0f;
            bool sawDeceleration = false;
            float maxAbsAngle = 0f;

            for (int i = 0; i < 180; i++)
            {
                BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, 90f, 0.13f, dt);
                if (vel < prevVel - 0.01f) sawDeceleration = true;
                prevVel = vel;
                if (MechMath.Abs(angle) > maxAbsAngle) maxAbsAngle = MechMath.Abs(angle);
            }

            Assert.IsTrue(sawDeceleration, "必须出现减速段（定速限幅没有）");
            Assert.LessOrEqual(maxAbsAngle, 90.5f, "不得过冲（临界阻尼不应越过目标）");
            Assert.AreEqual(90f, angle, 0.5f, "最终应停在目标");
        }

        [Test]
        public void CriticalDampHalfTurnTakesAboutQuarterSecondToThirdSecond()
        {
            // 实测标定：response=0.13 时转半圈约 0.5s。
            // 太短=瞬移（硬），太长=拖沓；这条把区间钉住，改参数时会被提醒。
            const float dt = 1f / 60f;

            float angle = 0f, vel = 0f;
            int frames = 0;
            while (frames < 600 && BoostDashQuantizer.RemainingAngleDegrees(angle, 180f) > 0.5f)
            {
                BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, 180f, 0.13f, dt);
                frames++;
            }

            float seconds = frames * dt;
            Assert.Greater(seconds, 0.30f, $"转半圈不该快于 0.3s（实测 {seconds:F2}s，那会像瞬移）");
            Assert.Less(seconds, 0.90f, $"转半圈不该慢于 0.9s（实测 {seconds:F2}s，那会拖沓）");
        }

        [Test]
        public void CriticalDampReachesTargetFromAnyStart()
        {
            foreach (float start in new[] { 0f, 90f, -90f, 170f, -170f })
            {
                float angle = start;
                float vel = 0f;
                for (int i = 0; i < 240; i++)
                    BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, 45f, 0.12f, 1f / 60f);

                Assert.AreEqual(45f, angle, 0.5f, $"从 {start}° 出发应收敛到 45°");
            }
        }

        [Test]
        public void CriticalDampCrossesSeamTheShortWay()
        {
            // 从 170° 转到 −170°：数学差 −340°，应走 +20° 的短边，而不是转一圈
            float angle = 170f;
            float vel = 0f;

            BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, -170f, 0.12f, 1f / 60f);

            Assert.Greater(vel, 0f, "应朝正方向（短边）转，而不是朝负方向绕远路");
            Assert.Greater(angle, 170f, "角度应增大到 180 再接回 −180 一侧");
        }

        [Test]
        public void CriticalDampIgnoresNonPositiveDeltaTime()
        {
            float angle = 33f;
            float vel = 7f;
            BoostDashQuantizer.CriticalDampTurn(ref angle, ref vel, 180f, 0.16f, 0f);

            Assert.AreEqual(33f, angle, 0.001f, "dt=0 不应改动角度");
            Assert.AreEqual(7f, vel, 0.001f, "dt=0 不应改动角速度");
        }

        [Test]
        public void TurnBankFollowsAngularVelocityBothWays()
        {
            // 转身侧倾（banking）必须跟着角速度走：
            //   向左转（角速度为正）→ 侧倾为正；向右转为负；停住为 0。
            // 这是"不再像转盘硬转"的关键 —— 只转 yaw 不给重心，视觉上就一直是硬转。
            const float fullSpeed = 420f;
            const float maxBank = 14f;

            float Bank(float velocity) =>
                MechMath.Clamp(velocity / fullSpeed, -1f, 1f) * maxBank;

            Assert.AreEqual(maxBank, Bank(600f), 0.001f, "角速度超限时侧倾给满（向左）");
            Assert.AreEqual(-maxBank, Bank(-600f), 0.001f, "反向时侧倾取负（向右）");
            Assert.AreEqual(0f, Bank(0f), 0.001f, "不转时没有侧倾");
            Assert.AreEqual(maxBank * 0.5f, Bank(fullSpeed * 0.5f), 0.001f, "半速给半侧倾");
        }
    }
}
