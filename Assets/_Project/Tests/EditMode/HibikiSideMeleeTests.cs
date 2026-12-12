using System;
using System.IO;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 立花响横格斗（踢技三连：hibiki_s1 旋身低扫 → hibiki_s2 腾空二连踢 → hibiki_s3 旋风脚）模拟层专项验收测试：
    ///   1. 帧数据规格对齐（50 + 60 + 75 = 185 伤，10F 发生，25.5m/s 突进 8.2m / 2.5m 刹停 / 42° 绕枪，三段 whiff_lock，末段强制倒地）；
    ///   2. 方向格斗路由：左/右推杆出横格（SideSign = -1 / +1），无横向输入（中立/前/后）出 N 格；BD 取消与主射取消进横格同样生效；
    ///   3. 左右对称弧线突进：7.2–8.2m 距离起手切出明显横向圆弧（峰值横移 1.8–2.1m），左右轨迹严格镜像对称，刹停正对目标踢中；
    ///   4. 实战绕枪验证：面对 8m 对手提前 6 帧迎面发射主射音击波，直线 N 格撞弹被打断，而横格弧线绕过正面弹道并反手踢中对手；
    ///   5. 三连派生与 SideSign 继承：打满 S1 → S2 → S3 造成 185 伤害与强制倒地，松开摇杆派生仍保留起手绕枪方向符号；
    ///   6. 空挥锁定与命中取消、三维俯冲绕切、运镜偏角左右镜像及确定性哈希对拍。
    /// </summary>
    public class HibikiSideMeleeTests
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

        [Test]
        public void HibikiSideMeleeMovesCsvMatchesAgreedSpec()
        {
            MoveSet set = HibikiMoves();
            Assert.IsTrue(set.TryGet("hibiki_s1", out MoveRow s1));
            Assert.IsTrue(set.TryGet("hibiki_s2", out MoveRow s2));
            Assert.IsTrue(set.TryGet("hibiki_s3", out MoveRow s3));

            Assert.AreEqual(10, s1.Startup, "横格 1 段应为 10F 快速发生");
            Assert.AreEqual(50 + 60 + 75, s1.Damage + s2.Damage + s3.Damage, "横格三连总伤害应为 185");

            Assert.AreEqual(25.5f, s1.RushSpeed, 1e-4f);
            Assert.AreEqual(8.2f, s1.RushRange, 1e-4f);
            Assert.AreEqual(2.5f, s1.RushStop, 1e-4f);
            Assert.AreEqual(42.0f, s1.RushCurveDeg, 1e-4f);
            Assert.IsTrue(s1.HasMeleeRush);
            Assert.IsTrue(s1.HasRushCurve);
            Assert.IsFalse(s2.HasRushCurve);
            Assert.IsFalse(s3.HasRushCurve);

            Assert.IsTrue(s1.WhiffLock);
            Assert.IsTrue(s2.WhiffLock);
            Assert.IsTrue(s3.WhiffLock);

            Assert.AreEqual(0, s1.Down);
            Assert.AreEqual(0, s2.Down);
            Assert.AreEqual(42, s3.Down, "3 段旋风脚必须强制倒地");
            Assert.AreEqual(10.5f, s3.Knockback);
            Assert.IsFalse(s2.HasMeleeRush || s3.HasMeleeRush);
            AssertKick(s1, 10, 4, 26, 16, 2.7f, 1f, 1.1f, 50, 5, 32, 1.4f);
            AssertKick(s2, 12, 5, 29, 20, 2.8f, 0.95f, 1.3f, 60, 6, 36, 1.6f);
            AssertKick(s3, 15, 5, 32, 24, 3.1f, 1.05f, 1.2f, 75, 8, 0, 10.5f);
        }

        private static void AssertKick(MoveRow row, int startup, int active, int recovery, int cancel,
            float reach, float radius, float height, int damage, int stop, int stun, float knockback)
        {
            Assert.AreEqual((startup, active, recovery, cancel), (row.Startup, row.Active, row.Recovery, row.CancelFrom));
            Assert.AreEqual((startup, startup + active - 1), (row.HitboxFrom, row.HitboxTo));
            Assert.AreEqual((reach, radius, height), (row.HitboxReach, row.HitboxRadius, row.HitboxHeight));
            Assert.AreEqual((damage, stop, stun, knockback), (row.Damage, row.Hitstop, row.Stun, row.Knockback));
        }

        [Test]
        public void DirectionalInputRoutesLeftAndRightToSideMeleeAndNeutralToN1()
        {
            MoveSet moves = HibikiMoves();

            // 1. 中立 / 纯前 / 纯后 → N 格 (hibiki_n1)
            foreach (sbyte moveY in new sbyte[] { 0, 1, -1 })
            {
                var w = new SimWorld(TestMovesets.Config());
                FighterSim f = w.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
                w.AddFighter(moves, 2000, new Vec2(6.0f, 0f), MechMath.Pi, 1);
                w.EnableLockOn();

                w.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: 0, moveY: moveY), InputFrame.Empty(0) });
                Assert.AreEqual("hibiki_n1", f.Move.Row.Id, $"moveY={moveY} 无横向输入应触发 N 格");
                Assert.AreEqual(0, f.Move.SideSign);
            }

            // 2. 推左 (-1) / 推右 (+1) → 横格 (hibiki_s1) 并记录对应 SideSign
            foreach (sbyte moveX in new sbyte[] { -1, 1 })
            foreach (sbyte vertical in new sbyte[] { -1, 0, 1 })
            {
                var w = new SimWorld(TestMovesets.Config());
                FighterSim f = w.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
                w.AddFighter(moves, 2000, new Vec2(6.0f, 0f), MechMath.Pi, 1);
                w.EnableLockOn();

                w.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: moveX, moveY: vertical), InputFrame.Empty(0) });
                Assert.AreEqual("hibiki_s1", f.Move.Row.Id);
                Assert.AreEqual((int)moveX, f.Move.SideSign);
            }

            // 3. 主射 hibiki_main 后摇中按左 + 格斗取消 → 直接路由进左横格 hibiki_s1
            var wMain = new SimWorld(TestMovesets.Config());
            FighterSim fMain = wMain.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wMain.AddFighter(moves, 2000, new Vec2(7.0f, 0f), MechMath.Pi, 1);
            wMain.EnableLockOn();

            wMain.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });
            for (int t = 1; t <= 20 && !fMain.CancelWindowOpen; t++)
                wMain.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
            Assert.IsTrue(fMain.CancelWindowOpen);

            wMain.Step(new[]
            {
                TestMovesets.Frame(wMain.Tick, pressed: InputButtons.Melee, moveX: -1),
                InputFrame.Empty(wMain.Tick)
            });
            Assert.AreEqual("hibiki_s1", fMain.Move.Row.Id, "主射后推左按格斗应直接取消进左横格");
            Assert.AreEqual(-1, fMain.Move.SideSign);
        }

        [Test]
        public void NoCurvedOpenerFallsBackToStandardMelee()
        {
            var moves = TestMovesets.Standard();
            Assert.IsTrue(moves.TryGetFirst(MoveType.Melee, out var expected));
            var world = new SimWorld(TestMovesets.Config());
            var f = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: 1) });
            Assert.AreEqual(expected.Id, f.Move.Row.Id);
            Assert.AreEqual(0, f.Move.SideSign);
        }

        [Test]
        public void HoldingSideDuringNeutralChainDoesNotSwitchToSideKicks()
        {
            var moves = HibikiMoves();
            var world = new SimWorld(TestMovesets.Config());
            var f = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            world.AddFighter(moves, 2000, new Vec2(2f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();
            for (int t = 0; t < 100; t++)
            {
                bool press = t == 0 || f.CancelWindowOpen;
                world.Step(new[] { TestMovesets.Frame(t, pressed: press ? InputButtons.Melee : InputButtons.None,
                    moveX: t == 0 ? (sbyte)0 : (sbyte)1), InputFrame.Empty(t) });
                Assert.AreEqual(0, f.Move.SideSign);
                if (f.HitsLanded != 3) continue;
                Assert.AreEqual(210, f.DamageDealt);
                Assert.AreEqual(74, t);
                return;
            }
            Assert.Fail("N 格派生中断");
        }

        [TestCase(7.2f)]
        [TestCase(8.0f)]
        [TestCase(8.2f)]
        public void LeftAndRightCurvedRushProduceSymmetricLateralArcAndHitTarget(float distance)
        {
            MoveSet moves = HibikiMoves();

            var wLeft = new SimWorld(TestMovesets.Config());
            FighterSim hLeft = wLeft.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wLeft.AddFighter(moves, 2000, new Vec2(distance, 0f), MechMath.Pi, 1);
            wLeft.EnableLockOn();

            var wRight = new SimWorld(TestMovesets.Config());
            FighterSim hRight = wRight.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wRight.AddFighter(moves, 2000, new Vec2(distance, 0f), MechMath.Pi, 1);
            wRight.EnableLockOn();

            wLeft.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: -1), InputFrame.Empty(0) });
            wRight.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: 1), InputFrame.Empty(0) });

            Assert.AreEqual(MechMath.DegreesToRadians(42f), MechMath.Atan2(hLeft.Velocity.Y, hLeft.Velocity.X), 1e-4f);
            float maxLeftY = 0f;
            float minRightY = 0f;

            for (int t = 1; t <= 55; t++)
            {
                wLeft.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                wRight.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

                if (hLeft.Position.Y > maxLeftY) maxLeftY = hLeft.Position.Y;
                if (hRight.Position.Y < minRightY) minRightY = hRight.Position.Y;

                // 左右轨迹在 X 上同进退、在 Y 上严格反号对称
                Assert.AreEqual(hLeft.Position.X, hRight.Position.X, 1e-4f, $"tick={t} X 坐标应对称一致");
                Assert.AreEqual(hLeft.Position.Y, -hRight.Position.Y, 1e-4f, $"tick={t} Y 坐标应严格镜像");
            }

            Assert.That(maxLeftY, Is.InRange(1.8f, 2.1f));
            Assert.AreEqual(-maxLeftY, minRightY, 1e-4f);
            Assert.AreEqual(1, hLeft.HitsLanded, "左横格弧线收敛后应稳定踢中目标");
            Assert.AreEqual(1, hRight.HitsLanded, "右横格弧线收敛后应稳定踢中目标");
            Assert.AreEqual(50, hLeft.DamageDealt);
            Assert.AreEqual(50, hRight.DamageDealt);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void CurvedSideMeleeRushEvadesHeadOnSonicWaveWhileStraightN1GetsHit(int side)
        {
            MoveSet moves = HibikiMoves();

            // 真实立回场景：8.0m 距离对手先抬手开主射音击波（tick=0 起手，tick=11 出弹），
            // 响在 tick=6 看到抬手后反击：
            //   - 对照组 A（按直线 N 格直冲）：半途在弹道正中央迎头撞上音击波吃 60 伤被打断；
            //   - 实验组 B（推左右横格 42° 弧线绕枪）：在外弧顶点与飞来的音击波擦肩交错而过，切入枪手收招硬直反手踢中 50 伤！
            var wStraight = new SimWorld(TestMovesets.Config());
            FighterSim hStraight = wStraight.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim shooterA = wStraight.AddFighter(moves, 2000, new Vec2(8.0f, 0f), MechMath.Pi, 1);
            wStraight.EnableLockOn();

            for (int t = 0; t <= 55; t++)
            {
                InputFrame p0 = t == 6 ? TestMovesets.Frame(t, pressed: InputButtons.Melee, moveX: 0) : InputFrame.Empty(t);
                InputFrame p1 = t == 0 ? TestMovesets.Frame(t, pressed: InputButtons.Shoot) : InputFrame.Empty(t);
                wStraight.Step(new[] { p0, p1 });
            }

            Assert.AreEqual(60, shooterA.DamageDealt, "对照组：直线 N 格迎面冲向主射应当半途撞弹吃 60 伤");
            Assert.AreEqual(0, hStraight.DamageDealt, "对照组：直线 N 格在出拳前已被音击波打断");

            var wCurved = new SimWorld(TestMovesets.Config());
            FighterSim hCurved = wCurved.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim shooterB = wCurved.AddFighter(moves, 2000, new Vec2(8.0f, 0f), MechMath.Pi, 1);
            wCurved.EnableLockOn();

            for (int t = 0; t <= 55; t++)
            {
                InputFrame p0 = t == 6 ? TestMovesets.Frame(t, pressed: InputButtons.Melee, moveX: (sbyte)side) : InputFrame.Empty(t);
                InputFrame p1 = t == 0 ? TestMovesets.Frame(t, pressed: InputButtons.Shoot) : InputFrame.Empty(t);
                wCurved.Step(new[] { p0, p1 });
            }

            Assert.AreEqual(0, shooterB.DamageDealt, "实验组：横格 42° 弧线突进应在外弧绕开迎面飞来的音击波");
            Assert.AreEqual(50, hCurved.DamageDealt, "实验组：绕过弹丸后切入怀里反手踢中收招中的枪手造成 50 伤");
        }

        [TestCase(6.8f)]
        [TestCase(2f)]
        public void FullSideMeleeComboChainsS1S2S3For185DamageAndInheritsSideSign(float distance)
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(distance, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            // 起手推左出左横格 S1，后续派生故意松开摇杆（moveX=0），检验 S2 / S3 是否保留 SideSign = -1
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: -1), InputFrame.Empty(0) });
            Assert.AreEqual("hibiki_s1", hibiki.Move.Row.Id);
            Assert.AreEqual(-1, hibiki.Move.SideSign);

            bool sawS2 = false;
            bool sawS3 = false;
            bool sawDownAfterS3 = false;

            for (int t = 1; t <= 150; t++)
            {
                InputButtons press = InputButtons.None;
                if (hibiki.CancelWindowOpen && hibiki.Move != null &&
                    (hibiki.Move.Row.Id == "hibiki_s1" || hibiki.Move.Row.Id == "hibiki_s2"))
                {
                    press = InputButtons.Melee;
                }

                world.Step(new[] { TestMovesets.Frame(t, pressed: press, moveX: 0), InputFrame.Empty(t) });

                if (hibiki.Move != null && hibiki.Move.Row.Id == "hibiki_s2")
                {
                    sawS2 = true;
                    Assert.AreEqual(-1, hibiki.Move.SideSign, "S2 应继承起手段的左绕枪 SideSign");
                    Assert.AreNotEqual(FighterState.Down, dummy.State);
                }
                if (hibiki.Move != null && hibiki.Move.Row.Id == "hibiki_s3")
                {
                    sawS3 = true;
                    Assert.AreEqual(-1, hibiki.Move.SideSign, "S3 应继承起手段的左绕枪 SideSign");
                }
                if (sawS3 && dummy.State == FighterState.Down)
                {
                    if (!sawDownAfterS3 && distance <= 2f)
                        Assert.AreEqual(64, t, "贴身起手 t=0，含顿帧及派生切换");
                    sawDownAfterS3 = true;
                }
            }

            Assert.IsTrue(sawS2, "S1 命中后应成功派生 S2 腾空二连踢");
            Assert.IsTrue(sawS3, "S2 命中后应成功派生 S3 旋风脚");
            Assert.AreEqual(3, hibiki.HitsLanded);
            Assert.AreEqual(185, hibiki.DamageDealt, "横格三连打满总伤害 50+60+75 = 185");
            Assert.IsTrue(sawDownAfterS3, "S3 旋风脚命中后必须将目标踢入强制倒地");
        }

        [Test]
        public void WhiffedSideMeleeLocksOutCancelsAndHitSupportsBoostAndStepCancel()
        {
            MoveSet moves = HibikiMoves();

            // 1. 空挥锁死
            var wWhiff = new SimWorld(TestMovesets.Config());
            FighterSim hWhiff = wWhiff.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wWhiff.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: 1) });
            Assert.AreEqual("hibiki_s1", hWhiff.Move.Row.Id);

            for (int t = 1; t <= 18; t++)
                wWhiff.Step(new[] { InputFrame.Empty(t) });
            Assert.IsFalse(hWhiff.CancelWindowOpen, "空挥 S1 禁止开放取消窗口");

            wWhiff.Step(new[] { TestMovesets.Frame(wWhiff.Tick, pressed: InputButtons.Boost) });
            Assert.AreEqual(FighterState.Attack, hWhiff.State, "空挥 S1 禁止 BD 取消");
            wWhiff.Step(new[] { TestMovesets.Frame(wWhiff.Tick, pressed: InputButtons.Melee) });
            Assert.AreEqual("hibiki_s1", hWhiff.Move.Row.Id, "空挥 S1 禁止派生 S2");

            // 2. 贴身命中后支持虹 Step 与 BD 取消，禁止取消进主射
            var wHit = new SimWorld(TestMovesets.Config());
            FighterSim hHit = wHit.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wHit.AddFighter(moves, 2000, new Vec2(2.0f, 0f), MechMath.Pi, 1);
            wHit.EnableLockOn();

            wHit.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee, moveX: 1), InputFrame.Empty(0) });
            for (int t = 1; t <= 22 && !hHit.CancelWindowOpen; t++)
                wHit.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
            Assert.IsTrue(hHit.CancelWindowOpen);

            wHit.Step(new[] { TestMovesets.Frame(wHit.Tick, pressed: InputButtons.Shoot), InputFrame.Empty(wHit.Tick) });
            Assert.AreEqual("hibiki_s1", hHit.Move.Row.Id, "横格命中严禁取消进主射");

            wHit.Step(new[] { TestMovesets.Frame(wHit.Tick, moveX: -1), InputFrame.Empty(wHit.Tick) });
            wHit.Step(new[] { InputFrame.Empty(wHit.Tick), InputFrame.Empty(wHit.Tick) });
            wHit.Step(new[] { TestMovesets.Frame(wHit.Tick, moveX: -1), InputFrame.Empty(wHit.Tick) });
            Assert.AreEqual(FighterState.Step, hHit.State, "横格命中后支持虹 Step 取消");
        }

        [Test]
        public void AirborneSideMeleeDivesIn3DArcAndHitsGroundedTarget()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = new SimWorld(cfg);
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(6.5f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            // 先连跳抬高到空中 ~3m+
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Jump, held: InputButtons.Jump), InputFrame.Empty(0) });
            for (int t = 1; t <= 22; t++)
                world.Step(new[] { TestMovesets.Frame(t, held: InputButtons.Jump), InputFrame.Empty(t) });
            Assert.Greater(hibiki.Height, 2.5f);

            // 空中发动右横格俯冲绕切地面靶机
            world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: InputButtons.Melee, moveX: 1), InputFrame.Empty(world.Tick) });
            Assert.AreEqual("hibiki_s1", hibiki.Move.Row.Id);
            Assert.IsTrue(hibiki.Move.InRush);

            for (int t = 0; t < 55; t++)
                world.Step(new[] { InputFrame.Empty(world.Tick), InputFrame.Empty(world.Tick) });

            Assert.AreEqual(1, hibiki.HitsLanded, "空中横格三维俯冲绕切后应稳定踢中地面目标");
            Assert.AreEqual(50, hibiki.DamageDealt);
        }

        [Test]
        public void SideMeleeCameraMirrorsYawBySideSignAndComboHashIsDeterministic()
        {
            SimConfig cfg = TestMovesets.Config();
            MoveSet moves = HibikiMoves();

            var wLeft = new SimWorld(cfg);
            FighterSim pLeft = wLeft.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim tLeft = wLeft.AddFighter(moves, 2000, new Vec2(6.5f, 0f), MechMath.Pi, 1);
            wLeft.EnableLockOn();

            var wLeftClone = new SimWorld(cfg);
            wLeftClone.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wLeftClone.AddFighter(moves, 2000, new Vec2(6.5f, 0f), MechMath.Pi, 1);
            wLeftClone.EnableLockOn();

            var wRight = new SimWorld(cfg);
            FighterSim pRight = wRight.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim tRight = wRight.AddFighter(moves, 2000, new Vec2(6.5f, 0f), MechMath.Pi, 1);
            wRight.EnableLockOn();

            bool sawMirroredRush = false;
            bool sawMirroredS1Hit = false;
            bool sawS3Charge = false;
            bool sawS3Impact = false;

            for (int tick = 0; tick < 150; tick++)
            {
                InputButtons pressL = tick == 0 ? InputButtons.Melee : InputButtons.None;
                InputButtons pressR = tick == 0 ? InputButtons.Melee : InputButtons.None;
                sbyte mxL = tick == 0 ? (sbyte)-1 : (sbyte)0;
                sbyte mxR = tick == 0 ? (sbyte)1 : (sbyte)0;

                if (tick > 0 && pLeft.CancelWindowOpen && pLeft.Move != null &&
                    (pLeft.Move.Row.Id == "hibiki_s1" || pLeft.Move.Row.Id == "hibiki_s2"))
                {
                    pressL = InputButtons.Melee;
                }
                if (tick > 0 && pRight.CancelWindowOpen && pRight.Move != null &&
                    (pRight.Move.Row.Id == "hibiki_s1" || pRight.Move.Row.Id == "hibiki_s2"))
                {
                    pressR = InputButtons.Melee;
                }

                InputFrame[] leftFrames = { TestMovesets.Frame(tick, pressed: pressL, moveX: mxL), InputFrame.Empty(tick) };
                InputFrame[] rightFrames = { TestMovesets.Frame(tick, pressed: pressR, moveX: mxR), InputFrame.Empty(tick) };

                wLeft.Step(leftFrames);
                wLeftClone.Step(leftFrames);
                wRight.Step(rightFrames);

                Assert.AreEqual(wLeft.StateHash(), wLeftClone.StateHash(), $"tick={tick} 横格三连状态哈希必须完全确定");

                bool chained = pLeft.Move != null && (pLeft.Move.Row.Id == "hibiki_s2" || pLeft.Move.Row.Id == "hibiki_s3");
                MoveCameraPlan planL = MoveCameraSolver.Evaluate(
                    true, pLeft, Vec3.FromPlanar(pLeft.Position, pLeft.Height), pLeft.Facing,
                    Vec3.FromPlanar(tLeft.Position, tLeft.Height), chained, cfg);
                MoveCameraPlan planR = MoveCameraSolver.Evaluate(
                    true, pRight, Vec3.FromPlanar(pRight.Position, pRight.Height), pRight.Facing,
                    Vec3.FromPlanar(tRight.Position, tRight.Height), chained, cfg);

                if (planL.Active)
                {
                    Assert.LessOrEqual(Math.Abs(planL.YawOffsetDeg), MoveCameraSolver.MaxRestrainedYawDeg);
                    Assert.GreaterOrEqual(planL.Distance, MoveCameraSolver.HardMinDistance);
                    Assert.GreaterOrEqual(planL.Position.Z, MoveCameraSolver.MinFloorClearance);
                    Assert.AreEqual(planL.Stage, planR.Stage);
                    Assert.AreEqual(planL.RollDeg, -planR.RollDeg, 1e-4f);
                    Assert.AreEqual(planL.Position.X, planR.Position.X, 1e-4f);
                    Assert.AreEqual(planL.Position.Y, -planR.Position.Y, 1e-4f);
                    Assert.AreEqual(planL.Position.Z, planR.Position.Z, 1e-4f);
                    Assert.AreEqual(planL.FovDeltaDeg, planR.FovDeltaDeg, 1e-4f);
                    Assert.AreEqual(planL.YawOffsetDeg, -planR.YawOffsetDeg, 1e-4f, "左右横格运镜水平偏角必须严格镜像反号");

                    if (planL.Stage == MoveCameraStage.Rush) sawMirroredRush = true;
                    if (planL.Stage == MoveCameraStage.Active && pLeft.Move.Row.Id == "hibiki_s1") sawMirroredS1Hit = true;
                    if (planL.Stage == MoveCameraStage.Charge && pLeft.Move.Row.Id == "hibiki_s3") sawS3Charge = true;
                    if (planL.Stage == MoveCameraStage.Impact) sawS3Impact = true;
                }
            }

            Assert.IsTrue(sawMirroredRush, "应触发横格突进运镜镜像");
            Assert.IsTrue(sawMirroredS1Hit, "应触发 S1 命中运镜镜像");
            Assert.IsTrue(sawS3Charge, "应触发 S3 派生蓄势近景运镜");
            Assert.IsTrue(sawS3Impact, "应触发 S3 旋风脚命中爆发拉远运镜");
        }
        private static SimWorld Duel(float gap, out FighterSim player, out FighterSim enemy)
        {
            var world = new SimWorld(TestMovesets.Config());
            var moves = HibikiMoves();
            player = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            enemy = world.AddFighter(moves, 2000, new Vec2(gap, 0f), MechMath.Pi, 1);
            world.EnableLockOn();
            return world;
        }

        private static void Input(SimWorld world, int x = 0, InputButtons button = InputButtons.None,
            InputButtons enemy = InputButtons.None, int y = 0)
        {
            world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: button, moveX: (sbyte)x, moveY: (sbyte)y),
                TestMovesets.Frame(world.Tick, pressed: enemy) });
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void RainbowRepressCancelsRushAndBuffersFreshOppositeSide(int side)
        {
            var world = Duel(8f, out var p, out _);
            float fuel = p.Boost.Current;
            Input(world, side, InputButtons.Melee);
            Input(world);
            Input(world, side);
            Assert.IsTrue(p.IsRainbowStep);
            Assert.IsNull(p.Move);
            Assert.IsFalse(p.Invulnerable);
            Assert.AreEqual(fuel - p.Boost.StepCost, p.Boost.Current, 0.001f);
            Input(world, -side, InputButtons.Melee);
            Input(world);
            Assert.IsTrue(p.IsRainbowStep);
            Input(world);
            Assert.AreEqual("hibiki_s1", p.Move.Row.Id);
            Assert.AreEqual(-side, p.Move.SideSign);
            Input(world);
            Input(world, -side);
            Assert.AreEqual(2, p.RainbowCount);
            Assert.AreEqual(fuel - 2f * p.Boost.StepCost, p.Boost.Current, 0.001f);
        }

        [Test]
        public void RainbowDuringHitstopWaitsForThawAndRestartsNeutralChain()
        {
            var world = Duel(2f, out var p, out _);
            Input(world, 0, InputButtons.Melee);
            for (int i = 0; i < 16 && p.HitstopFrames == 0; i++) Input(world);
            Assert.Greater(p.HitstopFrames, 3);
            Input(world, 1);
            Input(world);
            Input(world, 1);
            Assert.IsFalse(p.IsRainbowStep);
            while (p.HitstopFrames > 0) Input(world);
            Input(world);
            Assert.IsTrue(p.IsRainbowStep);
            Assert.AreEqual(1, p.HitToStepCancels);
            Input(world, 0, InputButtons.Melee);
            Input(world);
            Input(world);
            Assert.AreEqual("hibiki_n1", p.Move.Row.Id);
            for (int i = 0; i < 20 && p.HitsLanded < 2; i++) Input(world);
            Assert.AreEqual(110, p.DamageDealt);
        }

        [Test]
        public void RainbowCutsIncomingRushOnceAndDoesNotTurnIntoInvulnerability()
        {
            var world = Duel(8f, out var p, out var enemy);
            Input(world, 1, InputButtons.Melee, InputButtons.Melee);
            Input(world);
            Input(world, 1);
            Assert.IsTrue(enemy.Move.TrackingCut);
            Assert.IsFalse(p.Invulnerable);
            for (int i = 0; i < 32; i++) Input(world);
            Assert.AreEqual(0, enemy.HitsLanded);
            Assert.AreEqual(0, p.HitsLanded);
        }

        [Test]
        public void RainbowCannotBeTriggeredByHoldAloneOrWithEmptyTank()
        {
            var world = Duel(8f, out var p, out _);
            Input(world, 1, InputButtons.Melee);
            for (int i = 0; i < 12; i++) Input(world, 1);
            Assert.AreEqual(0, p.RainbowCount);
            Assert.IsTrue(p.Boost.TrySpend(p.Boost.Current));
            Input(world);
            Input(world, 1);
            Assert.AreEqual(FighterState.Attack, p.State);
            Assert.AreEqual(0, p.RainbowCount);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void VerticalDoubleTapDuringStartupIsDeterministic(int y)
        {
            var a = Duel(2f, out var p, out _);
            var b = Duel(2f, out _, out _);
            for (int i = 0; i < 20; i++)
            {
                foreach (var w in new[] { a, b })
                    Input(w, button: i == 0 ? InputButtons.Melee : InputButtons.None, y: i == 1 || i == 3 ? y : 0);
                Assert.AreEqual(a.StateHash(), b.StateHash());
                if (i == 3) Assert.Greater(p.Velocity.X * y, 0f);
            }
            Assert.AreEqual(1, p.RainbowCount);
        }
        [Test]
        public void AirRainbowKeepsHeightAndLongHoldCountsAsFirstTap()
        {
            var world = Duel(8f, out var p, out var target);
            p.PlaceAt(Vec2.Zero, 4f, 0f);
            target.PlaceAt(target.Position, 4f, MechMath.Pi);
            Input(world, -1, InputButtons.Melee);
            for (int i = 0; i < 11; i++) Input(world, -1);
            Input(world);
            float height = p.Height;
            Input(world, -1);
            Assert.IsTrue(p.IsRainbowStep);
            Assert.Greater(height, 0f);
            Assert.AreEqual(height, p.Height, 0.0001f);
            Assert.AreEqual(0f, p.VerticalSpeed);
        }

        [Test]
        public void RainbowCutsShotInStartupButNewShotCanTrack()
        {
            foreach (bool old in new[] { true, false })
            {
                var w = Duel(8f, out _, out _);
                Input(w, 1, InputButtons.Melee, old ? InputButtons.Shoot : InputButtons.None);
                Input(w);
                Input(w, 1);
                Input(w, enemy: old ? InputButtons.None : InputButtons.Shoot);
                for (int i = 0; i < 14 && w.Projectiles.Count == 0; i++) Input(w);
                Assert.AreEqual(1, w.Projectiles.Count);
                Assert.AreEqual(old, w.Projectiles[0].HomingCut);
            }
        }

        [Test]
        public void OrdinaryStepAndShootingDoNotStartRainbow()
        {
            var w = Duel(8f, out var p, out _);
            Input(w, -1);
            Input(w);
            Input(w, -1);
            Assert.AreEqual(FighterState.Step, p.State);
            Assert.IsFalse(p.IsRainbowStep);
            Assert.IsTrue(p.Invulnerable);
            w = Duel(8f, out p, out _);
            Input(w, 1, InputButtons.Shoot);
            Input(w);
            Input(w, 1);
            Assert.AreEqual("hibiki_main", p.Move.Row.Id);
            Assert.AreEqual(0, p.RainbowCount);
        }
        [Test]
        public void FollowUpBufferedDuringHitstopCanReverseDirection()
        {
            var w = Duel(2f, out var p, out _);
            Input(w, 0, InputButtons.Melee);
            for (int i = 0; i < 16 && p.HitstopFrames == 0; i++) Input(w);
            Input(w, -1);
            Input(w);
            Input(w, -1);
            Input(w, 1, InputButtons.Melee);
            for (int i = 0; i < 12 && p.RainbowCount == 0; i++) Input(w);
            Assert.IsTrue(p.IsRainbowStep);
            Input(w);
            Input(w);
            Input(w);
            Assert.AreEqual("hibiki_s1", p.Move.Row.Id);
            Assert.AreEqual(1, p.Move.SideSign);
        }

        [Test]
        public void ExpiredTapCannotCancelAndWhiffRecoveryRemainsLocked()
        {
            var w = Duel(8f, out var p, out _);
            Input(w, -1, InputButtons.Melee);
            for (int i = 0; i < TestMovesets.Config().DoubleTapWindowFrames; i++) Input(w);
            Input(w, -1);
            Assert.AreEqual(0, p.RainbowCount);
            w = new SimWorld(TestMovesets.Config());
            p = w.AddFighter(HibikiMoves(), 2000, Vec2.Zero, 0f, 0);
            Input(w, 1, InputButtons.Melee);
            for (int i = 0; i < 18; i++) Input(w);
            Assert.AreEqual(MovePhase.Recovery, p.Move.Phase);
            Assert.IsFalse(p.Move.AllowsRainbow);
            Input(w, 1);
            Input(w);
            Input(w, 1);
            Assert.AreEqual(FighterState.Attack, p.State);
            Assert.AreEqual(0, p.RainbowCount);
        }

        [TestCase(6.5f)]
        [TestCase(8.2f)]
        public void SideCameraSweepsContinuouslyThroughDoubleKickAndPullsBackDuringHitstop(float gap)
        {
            var w = Duel(gap, out var p, out var target);
            var cfg = TestMovesets.Config();
            MoveCameraPlan prev = MoveCameraPlan.Inactive;
            float sweep = 0f, reverse = 0f, closest = 10f, farthest = 0f;
            float maxTurn = 0f, maxStep = 0f;
            for (int tick = 0; tick < 130; tick++)
            {
                bool press = tick == 0 || (p.CancelWindowOpen && p.Move.Row.Id != "hibiki_s3");
                Input(w, tick == 0 ? 1 : 0, press ? InputButtons.Melee : InputButtons.None);
                Vec3 foot = Vec3.FromPlanar(p.Position, p.Height);
                Vec3 enemy = Vec3.FromPlanar(target.Position, target.Height);
                var plan = MoveCameraSolver.Evaluate(true, p, foot, p.Facing, enemy, p.HitsLanded > 0, cfg);
                Assert.IsTrue(plan.Active, $"横格连续运镜中断 tick={tick}");
                Assert.LessOrEqual(Math.Abs(plan.RollDeg), 5.01f);
                Assert.GreaterOrEqual(plan.Position.Z, MoveCameraSolver.MinFloorClearance);
                if (prev.Active)
                {
                    maxTurn = Math.Max(maxTurn, Math.Abs(plan.YawOffsetDeg - prev.YawOffsetDeg));
                    maxStep = Math.Max(maxStep, (plan.Position - prev.Position).Length);
                }
                if (p.Move.Row.Id == "hibiki_s1") sweep = Math.Max(sweep, plan.YawOffsetDeg);
                if (p.Move.Row.Id == "hibiki_s2") reverse = Math.Min(reverse, plan.YawOffsetDeg);
                if (p.Move.Row.Id == "hibiki_s3")
                {
                    if (plan.Stage == MoveCameraStage.Charge) closest = Math.Min(closest, plan.Distance);
                    if (plan.Stage == MoveCameraStage.Impact)
                    {
                        farthest = Math.Max(farthest, plan.Distance);
                        Assert.Greater(plan.FovDeltaDeg, 0f);
                        if (p.HitstopFrames == 0) break;
                    }
                }
                prev = plan;
            }
            TestContext.Out.WriteLine($"gap={gap}, yaw={sweep}/{reverse}, turn={maxTurn}, step={maxStep}, distance={closest}/{farthest}");
            Assert.Greater(sweep, 40f);
            Assert.Less(reverse, -40f);
            Assert.Greater(farthest - closest, 2.4f);
            Assert.Less(maxTurn, 9f);
            Assert.Less(maxStep, cfg.LockCameraMaxStepPerFrame);
        }

        [Test]
        public void RainbowReleasesSideOrbitAndCloseWhiffDoesNotHijackCamera()
        {
            var cfg = TestMovesets.Config();
            var w = Duel(8f, out var p, out var target);
            MoveCameraPlan Shot(bool enabled) => MoveCameraSolver.Evaluate(enabled, p,
                Vec3.FromPlanar(p.Position, p.Height), p.Facing, Vec3.FromPlanar(target.Position, target.Height), false, cfg);
            Input(w, 1, InputButtons.Melee);
            Assert.IsTrue(Shot(true).Active);
            Assert.IsFalse(Shot(false).Active);
            Input(w);
            Input(w, 1);
            Assert.IsTrue(p.IsRainbowStep);
            Assert.IsFalse(Shot(true).Active);
            w = Duel(2f, out p, out target);
            Input(w, 1, InputButtons.Melee);
            target.PlaceAt(new Vec2(15f, 0f), 0f, MechMath.Pi);
            for (int i = 0; i < 30; i++)
            {
                Assert.IsFalse(Shot(true).Active);
                Input(w);
            }
            Assert.AreEqual(0, p.HitsLanded);
        }
    }
}
