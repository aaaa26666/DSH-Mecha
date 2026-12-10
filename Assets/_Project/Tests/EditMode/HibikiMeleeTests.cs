using System.IO;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 立花响主格斗（N 格拳脚三连：hibiki_n1 → hibiki_n2 → hibiki_n3）模拟层专项验收测试：
    ///   1. 帧数据规格对齐（55 + 65 + 90 = 210 伤，3 段强制倒地，27m/s 突进 9m / 2.6m 刹车，三段全开 whiff_lock）；
    ///   2. 锁定高速突进：8m 距离先高速追尾突进（突进期无 Hitbox），进 2.6m 刹车自动挥出 N1 并由 Hitbox 判定命中；超 9m 则原地挥空；
    ///   3. 完整三段连段派生（N1 → N2 → N3）打出 210 伤害与 3 段强制倒地吹飞；
    ///   4. 空挥惩罚：未命中时整段收招完全不可取消（禁 BD / Step / 派生下一段 / 主射）；
    ///   5. 命中取消：命中后允许 BD 与虹 Step 取消，但严禁取消进主射；
    ///   6. 撞盾弹开：格斗打在对方 Guard 盾上被弹开并进入不可取消特殊硬直（InGuardRecoil）；
    ///   7. 确定性哈希对拍。
    /// </summary>
    public class HibikiMeleeTests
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
        public void HibikiMeleeMovesCsvMatchesAgreedSpec()
        {
            MoveSet set = HibikiMoves();
            Assert.IsTrue(set.TryGet("hibiki_n1", out MoveRow n1));
            Assert.IsTrue(set.TryGet("hibiki_n2", out MoveRow n2));
            Assert.IsTrue(set.TryGet("hibiki_n3", out MoveRow n3));

            Assert.AreEqual(55 + 65 + 90, n1.Damage + n2.Damage + n3.Damage, "三段总伤害应为 210");
            Assert.AreEqual(27.0f, n1.RushSpeed, 1e-4f);
            Assert.AreEqual(9.0f, n1.RushRange, 1e-4f);
            Assert.AreEqual(2.6f, n1.RushStop, 1e-4f);
            Assert.IsTrue(n1.HasMeleeRush);

            Assert.IsTrue(n1.WhiffLock);
            Assert.IsTrue(n2.WhiffLock);
            Assert.IsTrue(n3.WhiffLock);

            Assert.AreEqual(0, n1.Down);
            Assert.AreEqual(0, n2.Down);
            Assert.Greater(n3.Down, 0, "3 段必须强制倒地");
            Assert.Greater(n3.Knockback, 8f, "3 段必须强吹飞");
        }

        [Test]
        public void MeleeRushClosesDistanceThenSwingsN1AndHitsStrictlyByHitbox()
        {
            // 8m 距离（在 9m 最大突进距离内）：先高速突进、进 2.6m 刹车挥出 N1 并靠 Hitbox 命中
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(8.0f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            Assert.AreEqual(FighterState.Attack, hibiki.State);
            Assert.AreEqual("hibiki_n1", hibiki.Move.Row.Id);
            Assert.IsTrue(hibiki.Move.InRush, "8m 距离起手应先进入锁定高速突进");
            Assert.IsFalse(hibiki.Move.HasHitbox, "突进途中不得提前出 Hitbox");

            int rushFrames = 0;
            bool sawSwingStart = false;
            for (int t = 1; t <= 60; t++)
            {
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (hibiki.Move != null && hibiki.Move.InRush)
                {
                    rushFrames++;
                    Assert.AreEqual(0, hibiki.HitsLanded, "突进期间不得造成命中");
                }
                else if (hibiki.Move != null && !sawSwingStart)
                {
                    sawSwingStart = true;
                    float dist = (dummy.Position - hibiki.Position).Length;
                    Assert.LessOrEqual(dist, 2.7f, "刹车转出拳时必须已贴近至近身判定圈内");
                }
            }

            Assert.Greater(rushFrames, 5, "确实经历了多帧高速突进");
            Assert.IsTrue(sawSwingStart, "贴近后自动转入 N1 出拳");
            Assert.AreEqual(1, hibiki.HitsLanded, "仅靠 Hitbox 命中 1 次");
            Assert.AreEqual(55, hibiki.DamageDealt);

            // 14m 远处（超过 9m 最大突进距离）：跑满 9m 后原地挥空，不得命中
            var farWorld = new SimWorld(TestMovesets.Config());
            FighterSim farHibiki = farWorld.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            farWorld.AddFighter(moves, 2000, new Vec2(14.0f, 0f), MechMath.Pi, 1);
            farWorld.EnableLockOn();

            farWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 70; t++)
                farWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(0, farHibiki.HitsLanded, "超出最大突进距离+判定半径时应原地挥空不命中");
            Assert.Greater(farHibiki.Position.X, 8.5f, "确实跑满了接近 9m 突进距离");
            Assert.Less(farHibiki.Position.X, 10.0f, "突进不得突破 9m 上限");
        }

        [Test]
        public void FullThreeHitComboChainsN1N2N3For210DamageAndForcesDown()
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(2.2f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            Assert.AreEqual("hibiki_n1", hibiki.Move.Row.Id);

            bool sawN2 = false;
            bool sawN3 = false;
            bool sawDownAfterN3 = false;

            for (int t = 1; t <= 140; t++)
            {
                InputButtons press = InputButtons.None;
                // 当 N1 或 N2 命中并进入取消窗口时按 Melee 派生下一段
                if (hibiki.CancelWindowOpen && hibiki.Move != null &&
                    (hibiki.Move.Row.Id == "hibiki_n1" || hibiki.Move.Row.Id == "hibiki_n2"))
                {
                    press = InputButtons.Melee;
                }

                world.Step(new[] { TestMovesets.Frame(t, pressed: press), InputFrame.Empty(t) });

                if (hibiki.Move != null && hibiki.Move.Row.Id == "hibiki_n2")
                {
                    sawN2 = true;
                    Assert.AreNotEqual(FighterState.Down, dummy.State, "1 段命中不得倒地");
                }
                if (hibiki.Move != null && hibiki.Move.Row.Id == "hibiki_n3")
                {
                    sawN3 = true;
                }
                if (sawN3 && dummy.State == FighterState.Down)
                {
                    sawDownAfterN3 = true;
                }
            }

            Assert.IsTrue(sawN2, "N1 命中后应成功派生 N2 回旋踢");
            Assert.IsTrue(sawN3, "N2 命中后应成功派生 N3 冈格尼尔重拳");
            Assert.AreEqual(3, hibiki.HitsLanded);
            Assert.AreEqual(210, hibiki.DamageDealt, "三段打满总伤害 55+65+90 = 210");
            Assert.IsTrue(sawDownAfterN3, "3 段命中后必须打入强制倒地");
        }

        [Test]
        public void WhiffedMeleeLocksOutAllCancelsAndFollowUpsUntilRecoveryCompletes()
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            // 场上无敌机：原地挥出 N1 必定彻底空挥
            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee) });
            Assert.AreEqual("hibiki_n1", hibiki.Move.Row.Id);
            Assert.IsFalse(hibiki.Move.InRush);

            // 推进到 cancel_from (11F) 之后，空挥期间 CancelWindowOpen 必须始终关闭
            for (int t = 1; t <= 12; t++)
                world.Step(new[] { InputFrame.Empty(t) });
            Assert.IsFalse(hibiki.CancelWindowOpen, "空挥 N1 不得打开取消窗口");

            // 依次尝试 BD 取消、Melee 派生 N2、Shoot 取消、双击方向 Step 取消 —— 全部必须被拒
            world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: InputButtons.Boost) });
            Assert.AreEqual(FighterState.Attack, hibiki.State, "空挥禁止 BD 取消");

            world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: InputButtons.Melee) });
            Assert.AreEqual("hibiki_n1", hibiki.Move.Row.Id, "空挥禁止派生 N2");

            world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: InputButtons.Shoot) });
            Assert.AreEqual("hibiki_n1", hibiki.Move.Row.Id, "空挥禁止取消进主射");

            world.Step(new[] { TestMovesets.Frame(world.Tick, moveX: 1) });
            world.Step(new[] { InputFrame.Empty(world.Tick) });
            world.Step(new[] { TestMovesets.Frame(world.Tick, moveX: 1) });
            Assert.AreEqual(FighterState.Attack, hibiki.State, "空挥禁止 Step 取消");

            // 完整走完 33F 才回到 Idle
            int guard = 0;
            while (hibiki.State == FighterState.Attack && guard++ < 40)
                world.Step(new[] { InputFrame.Empty(world.Tick) });
            Assert.AreEqual(FighterState.Idle, hibiki.State);
        }

        [Test]
        public void HitMeleeSupportsBoostAndRainbowStepCancel()
        {
            // 1. 命中 N1 后虹 Step 取消
            var wStep = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim hStep = wStep.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wStep.AddFighter(moves, 2000, new Vec2(2.0f, 0f), MechMath.Pi, 1);
            wStep.EnableLockOn();

            wStep.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 25 && !hStep.CancelWindowOpen; t++)
                wStep.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
            Assert.IsTrue(hStep.CancelWindowOpen, "N1 命中后应开放取消窗口");

            wStep.Step(new[] { TestMovesets.Frame(wStep.Tick, moveX: 1), InputFrame.Empty(wStep.Tick) });
            wStep.Step(new[] { InputFrame.Empty(wStep.Tick), InputFrame.Empty(wStep.Tick) });
            wStep.Step(new[] { TestMovesets.Frame(wStep.Tick, moveX: 1), InputFrame.Empty(wStep.Tick) });
            Assert.AreEqual(FighterState.Step, hStep.State, "N1 命中后支持虹 Step 取消");
            Assert.AreEqual(1, hStep.HitToStepCancels);

            // 2. 命中 N1 后 BD 取消
            var wBd = new SimWorld(TestMovesets.Config());
            FighterSim hBd = wBd.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            wBd.AddFighter(moves, 2000, new Vec2(2.0f, 0f), MechMath.Pi, 1);
            wBd.EnableLockOn();

            wBd.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 25 && !hBd.CancelWindowOpen; t++)
                wBd.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
            wBd.Step(new[] { TestMovesets.Frame(wBd.Tick, pressed: InputButtons.Boost), InputFrame.Empty(wBd.Tick) });
            Assert.AreEqual(FighterState.BoostDash, hBd.State, "N1 命中后支持 BD 取消");
            Assert.AreEqual(1, hBd.HitToBoostCancels);
        }

        [Test]
        public void MeleeBlockedByGuardBouncesAttackerIntoUncancelableGuardRecoil()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = new SimWorld(cfg);
            MoveSet moves = HibikiMoves();
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim blocker = world.AddFighter(moves, 2000, new Vec2(2.0f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            // 第 0 帧：守方开盾防御，响贴脸打 N1
            world.Step(new[]
            {
                TestMovesets.Frame(0, pressed: InputButtons.Melee),
                TestMovesets.Frame(0, pressed: InputButtons.Guard, held: InputButtons.Guard),
            });

            bool sawRecoil = false;
            float xAtBlock = 0f;
            for (int t = 1; t <= 20; t++)
            {
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (hibiki.InGuardRecoil)
                {
                    sawRecoil = true;
                    xAtBlock = hibiki.Position.X;
                    break;
                }
            }

            Assert.IsTrue(sawRecoil, "格斗打在对方 Guard 上必须进入撞盾弹开特殊硬直（InGuardRecoil）");
            Assert.AreEqual(1, blocker.Blocks);
            Assert.AreEqual(0, hibiki.DamageDealt, "防御成功不得扣血");
            Assert.AreEqual(FighterState.Hitstun, hibiki.State);
            Assert.IsNull(hibiki.Move, "撞盾立即中断格斗招式");
            Assert.Less(hibiki.Velocity.X, -1f, "攻方必须被向后弹开（-X 方向）");

            // 过完 5F Hitstop 后进入弹开硬直期间：尝试 BD / Step / Melee 全部不可取消！
            for (int i = 0; i < 10; i++)
            {
                InputButtons tryCancel = (i == 6) ? InputButtons.Boost : (i == 8 ? InputButtons.Melee : InputButtons.None);
                world.Step(new[] { TestMovesets.Frame(world.Tick, pressed: tryCancel), InputFrame.Empty(world.Tick) });
            }

            Assert.AreEqual(FighterState.Hitstun, hibiki.State, "撞盾弹开特殊硬直期间严禁 BD/格斗取消");
            Assert.IsTrue(hibiki.InGuardRecoil);
            Assert.Less(hibiki.Position.X, xAtBlock - 0.3f, "攻方确实被盾向后弹退了一段距离");

            // 走完 24F 硬直后恢复 Idle 并清除 InGuardRecoil
            int safety = 40;
            while (hibiki.State == FighterState.Hitstun && safety-- > 0)
                world.Step(new[] { InputFrame.Empty(world.Tick), InputFrame.Empty(world.Tick) });
            Assert.AreEqual(FighterState.Idle, hibiki.State);
            Assert.IsFalse(hibiki.InGuardRecoil);
        }

        [Test]
        public void DeterminismHoldsAcrossRushComboAndGuardRecoil()
        {
            SimWorld Build(out FighterSim p)
            {
                var w = new SimWorld(TestMovesets.Config());
                MoveSet moves = HibikiMoves();
                p = w.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
                w.AddFighter(moves, 2000, new Vec2(7.5f, 0f), MechMath.Pi, 1);
                w.EnableLockOn();
                return w;
            }

            SimWorld a = Build(out FighterSim pa);
            SimWorld b = Build(out FighterSim pb);

            for (int t = 0; t < 100; t++)
            {
                InputButtons p0 = (t == 0 || t == 25 || t == 42) ? InputButtons.Melee : InputButtons.None;
                var frames = new[] { TestMovesets.Frame(t, pressed: p0), InputFrame.Empty(t) };
                a.Step(frames);
                b.Step(frames);
                Assert.AreEqual(a.StateHash(), b.StateHash(), "第 " + t + " 帧确定性哈希不一致");
            }

            Assert.AreEqual(pa.DamageDealt, pb.DamageDealt);
            Assert.Greater(pa.HitsLanded, 0);
        }

        [Test]
        public void AirMeleeRushFromAboveHitsGroundedTargetAndRespectsMaxRange()
        {
            MoveSet moves = HibikiMoves();

            // 1. 空中 5m 高、水平 4m 俯冲主格：三维突进到 rush_stop 刹车后，3D 判定轴应稳稳命中地上目标
            var world = new SimWorld(TestMovesets.Config());
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(4.0f, 0f), MechMath.Pi, 1);
            hibiki.PlaceAt(Vec2.Zero, 5.0f, 0f);
            world.EnableLockOn();

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            Assert.IsTrue(hibiki.Move.InRush, "空中 6.4m 三维距离应触发俯冲突进");

            for (int t = 1; t <= 70; t++)
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(1, hibiki.HitsLanded, "空中俯冲主格 N1 应命中地上目标，不得因纯水平射线从头顶挥空");
            Assert.AreEqual(55, hibiki.DamageDealt);

            // 2. 空中斜上方近距（高度 2.2m，水平 1.2m，3D 距离 2.5m <= rush_stop）：不走突进直接挥拳也应命中地上目标
            var closeWorld = new SimWorld(TestMovesets.Config());
            FighterSim closeHibiki = closeWorld.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            closeWorld.AddFighter(moves, 2000, new Vec2(1.2f, 0f), MechMath.Pi, 1);
            closeHibiki.PlaceAt(Vec2.Zero, 2.2f, 0f);
            closeWorld.EnableLockOn();

            closeWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 45; t++)
                closeWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(1, closeHibiki.HitsLanded, "空中斜上方近距直接主格应命中地上目标");

            // 3. 空中 14m 超距：跑满 9m 突进后仍超距，不得隔空吸人命中
            var farWorld = new SimWorld(TestMovesets.Config());
            FighterSim farHibiki = farWorld.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            farWorld.AddFighter(moves, 2000, new Vec2(4.0f, 0f), MechMath.Pi, 1);
            farHibiki.PlaceAt(Vec2.Zero, 14.0f, 0f);
            farWorld.EnableLockOn();

            farWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 70; t++)
                farWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(0, farHibiki.HitsLanded, "空中超距主格仍应挥空");
        }

        [Test]
        public void MeleeHitAlignsHeightFacingAndDistanceBetweenAttackerAndTarget()
        {
            SimConfig cfg = TestMovesets.Config();
            MoveSet moves = HibikiMoves();

            // 1. 空中斜上方近距（高度 1.8m）直接主格打地面（0m）目标：命中瞬间双方拉齐至地面、正对朝向、贴合基准间距
            var world = new SimWorld(cfg);
            FighterSim hibiki = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim dummy = world.AddFighter(moves, 2000, new Vec2(1.9f, 0.4f), 0.5f, 1);
            hibiki.PlaceAt(Vec2.Zero, 1.8f, 0f);
            world.EnableLockOn();

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            bool checkedOnHit = false;
            for (int t = 1; t <= 30; t++)
            {
                int prevHits = hibiki.HitsLanded;
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (hibiki.HitsLanded > prevHits)
                {
                    checkedOnHit = true;
                    Assert.AreEqual(0f, hibiki.Height, 1e-4f, "地面受击时攻方应拉齐至地面高度");
                    Assert.AreEqual(0f, dummy.Height, 1e-4f, "受击方应保持地面高度");
                    float dist = (dummy.Position - hibiki.Position).Length;
                    Assert.AreEqual(cfg.MeleeAlignDistance, dist, 1e-3f, "命中瞬间水平间距应拉齐至 MeleeAlignDistance");
                    float facingDot = Vec2.Dot(Vec2.FromAngle(hibiki.Facing), Vec2.FromAngle(dummy.Facing));
                    Assert.Less(facingDot, -0.99f, "命中瞬间攻防双方必须严格正对");
                    break;
                }
            }
            Assert.IsTrue(checkedOnHit, "应触发近战命中拉齐检查");

            // 2. 双方都在空中（攻方 5.0m vs 目标 4.1m）：命中瞬间双方拉齐至同一空中高度
            var airWorld = new SimWorld(cfg);
            FighterSim airHibiki = airWorld.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim airDummy = airWorld.AddFighter(moves, 2000, new Vec2(2.0f, 0f), 0.3f, 1);
            airHibiki.PlaceAt(Vec2.Zero, 5.0f, 0f);
            airDummy.PlaceAt(new Vec2(2.0f, 0f), 4.1f, 0.3f);
            airWorld.EnableLockOn();

            airWorld.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            bool checkedAirHit = false;
            for (int t = 1; t <= 30; t++)
            {
                int prevHits = airHibiki.HitsLanded;
                airWorld.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (airHibiki.HitsLanded > prevHits)
                {
                    checkedAirHit = true;
                    Assert.AreEqual(airHibiki.Height, airDummy.Height, 1e-4f, "空中对空中近战命中时双方高度必须严格拉齐");
                    Assert.Greater(airHibiki.Height, 1.0f, "空中连段拉齐仍保持在空中");
                    break;
                }
            }
            Assert.IsTrue(checkedAirHit, "应触发空中对空中近战命中拉齐检查");
        }
    }
}
