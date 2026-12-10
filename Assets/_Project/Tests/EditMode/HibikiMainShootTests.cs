using System.IO;
using NUnit.Framework;
using DSH.Simulation;
#if UNITY_EDITOR
using UnityEngine.Playables;
#endif

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 立花响主射（hibiki_main · 音击波）模拟层专项验收测试：
    ///   1. 帧数据规格对齐（9/4/12，射程 12m/半径 0.9m，伤害 60/大硬直 26F/低击退 2.0，3 发 90F 常时回弹，足止）；
    ///   2. 常时逐发自动回弹（不满 3 发即倒数，中途再射不重置当前发装填进度，弹空禁射，回弹当帧可用）；
    ///   3. 空中足止 + 短暂悬停（起手刹停水平惯性，前摇+判定共 13F 保高悬停，收招恢复重力下落）；
    ///   4. 取消边界（允许 BD/DashEnd/Step 机动接主射；允许主射接 BD/Step/格斗/特殊机动；严禁其他武装或自身取消进主射）；
    ///   5. 命中结算与双跑确定性哈希。
    /// </summary>
    public class HibikiMainShootTests
    {
        private const string MainId = "hibiki_main";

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

        private static FighterSim NewHibiki(out SimConfig cfg, float height = 0f)
        {
            cfg = TestMovesets.Config();
            var f = new FighterSim(cfg, HibikiMoves(), 2000);
            if (height > 0f) f.PlaceAt(Vec2.Zero, height, 0f);
            return f;
        }

        private static void StepIdle(FighterSim f, int frames = 1)
        {
            for (int i = 0; i < frames; i++)
                f.Tick(TestMovesets.Idle(f.ElapsedFrames));
        }

        [Test]
        public void HibikiMovesCsvMatchesAgreedDesignSpec()
        {
            MoveSet set = HibikiMoves();
            Assert.IsTrue(set.TryGet(MainId, out MoveRow row));

            Assert.AreEqual(MoveType.Ranged, row.Type);
            Assert.AreEqual(11, row.Startup);
            Assert.AreEqual(4, row.Active);
            Assert.AreEqual(27, row.Recovery);
            Assert.AreEqual(42, row.TotalFrames);
            Assert.AreEqual(11, row.HitboxFrom);
            Assert.AreEqual(14, row.HitboxTo);
            Assert.AreEqual(16, row.CancelFrom);

            Assert.AreEqual(12.0f, row.HitboxReach, 1e-4f);
            Assert.AreEqual(0.9f, row.HitboxRadius, 1e-4f);
            Assert.AreEqual(60, row.Damage);
            Assert.AreEqual(26, row.Stun);
            Assert.AreEqual(0, row.Down);
            Assert.AreEqual(2.0f, row.Knockback, 1e-4f);

            Assert.AreEqual(3, row.Ammo);
            Assert.AreEqual(90, row.Reload);
            Assert.IsTrue(row.LockTurn);
            Assert.IsTrue(row.AirStop);
            Assert.AreEqual(36.0f, row.ProjSpeed, 1e-4f);
            Assert.AreEqual(60.0f, row.ProjHoming, 1e-4f);
            Assert.IsTrue(row.IsProjectile);
        }

        [Test]
        public void ContinuousAutoReloadTicksWheneverBelowCapWithoutResettingOnFollowUpShots()
        {
            FighterSim f = NewHibiki(out _);
            Assert.AreEqual(3, f.AmmoOf(MainId));
            Assert.AreEqual(0, f.ReloadProgressOf(MainId));

            // 第 0 帧：打出第 1 发（3 -> 2），当帧末即开始常时回弹倒数（progress = 1）
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(2, f.AmmoOf(MainId));
            Assert.AreEqual(1, f.ReloadProgressOf(MainId), "不满 3 发即刻启动倒数");

            // 推进到取消窗口（Frame 16），BD 取消并在 BD 第 3 帧射出第 2 发
            StepIdle(f, 16);
            Assert.IsTrue(f.CancelWindowOpen);
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Boost, held: InputButtons.Boost, moveY: 1));
            Assert.AreEqual(FighterState.BoostDash, f.State);
            for (int i = 0; i < 3; i++)
                f.Tick(TestMovesets.Frame(f.ElapsedFrames, held: InputButtons.Boost, moveY: 1));

            int progressBeforeSecondShot = f.ReloadProgressOf(MainId);
            Assert.Greater(progressBeforeSecondShot, 18, "前提：第 1 发回弹已累积一段进度");

            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, f.State);
            Assert.AreEqual(1, f.AmmoOf(MainId), "第 2 发扣除弹药");
            Assert.AreEqual(progressBeforeSecondShot + 1, f.ReloadProgressOf(MainId),
                "中途开第 2 枪不得重置当前正在倒数的那 1 发回弹进度");

            // 再次 BD 取消射出第 3 发打空弹夹（1 -> 0）
            StepIdle(f, 16);
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Boost, held: InputButtons.Boost, moveY: 1));
            for (int i = 0; i < 3; i++)
                f.Tick(TestMovesets.Frame(f.ElapsedFrames, held: InputButtons.Boost, moveY: 1));
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(0, f.AmmoOf(MainId), "连打 3 发后弹空");

            // 收招走完后仍未满 90F，此时弹数为 0，按 Shoot 必须打不出
            StepIdle(f, 42);
            Assert.Less(f.ElapsedFrames, 90);
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreNotEqual(FighterState.Attack, f.State, "0 弹期间禁止开火");

            // 推进到 ElapsedFrames == 89：距离回出第 1 发还差 1 帧
            while (f.ElapsedFrames < 89) StepIdle(f);
            Assert.AreEqual(0, f.AmmoOf(MainId));
            Assert.AreEqual(89, f.ReloadProgressOf(MainId));

            // 第 90 个逻辑帧走完（ElapsedFrames == 90）：回出第 1 发，进度归零准备装下一发
            StepIdle(f, 1);
            Assert.AreEqual(90, f.ElapsedFrames);
            Assert.AreEqual(1, f.AmmoOf(MainId), "满 90F 自动回复 1 发");
            Assert.AreEqual(0, f.ReloadProgressOf(MainId));

            // 继续等待至 180F 回第 2 发、270F 回满第 3 发并停止计时
            while (f.ElapsedFrames < 180) StepIdle(f);
            Assert.AreEqual(2, f.AmmoOf(MainId));

            while (f.ElapsedFrames < 270) StepIdle(f);
            Assert.AreEqual(3, f.AmmoOf(MainId), "270F 回满 3 发上限");
            Assert.AreEqual(0, f.ReloadProgressOf(MainId));

            StepIdle(f, 15);
            Assert.AreEqual(3, f.AmmoOf(MainId), "满弹后不再溢出");
            Assert.AreEqual(0, f.ReloadProgressOf(MainId), "满弹后计时器保持静止");
        }

        [Test]
        public void AirMainShootStopsLateralVelocityAndHoversThroughStartupAndActiveThenFalls()
        {
            FighterSim f = NewHibiki(out _, height: 12f);

            // 空中先发起横向 BD，制造高速水平惯性
            f.Tick(TestMovesets.Frame(0, pressed: InputButtons.Boost, held: InputButtons.Boost, moveX: 1));
            for (int i = 0; i < 4; i++)
                f.Tick(TestMovesets.Frame(f.ElapsedFrames, held: InputButtons.Boost, moveX: 1));
            Assert.Greater(f.Velocity.Length, 15f, "前提：空中 BD 带有明显水平速度");

            Vec2 firePos = f.Position;
            float fireHeight = f.Height;

            // BD 中按主射：触发空中足止 + 短暂悬停
            f.Tick(TestMovesets.Frame(f.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, f.State);
            Assert.AreEqual(MainId, f.Move.Row.Id);
            Assert.AreEqual(0f, f.Velocity.Length, 1e-4f, "足止主射起手当帧水平速度清零");
            Assert.AreEqual(firePos.X, f.Position.X, 1e-4f);
            Assert.AreEqual(firePos.Y, f.Position.Y, 1e-4f);
            Assert.AreEqual(fireHeight, f.Height, 1e-4f, "起手当帧悬停不掉高");

            // 对齐 EXVS 足止物理：整个 42F 足止动作期间（Frame 1..41）全程保持水平静止与滞空高度不掉高
            for (int expectedFrame = 1; expectedFrame < 42; expectedFrame++)
            {
                StepIdle(f, 1);
                Assert.AreEqual(FighterState.Attack, f.State);
                Assert.AreEqual(expectedFrame, f.Move.Frame);
                Assert.AreEqual(0f, f.Velocity.Length, 1e-4f);
                Assert.AreEqual(firePos.X, f.Position.X, 1e-4f, "足止滞空期水平位置不动");
                Assert.AreEqual(firePos.Y, f.Position.Y, 1e-4f, "足止滞空期水平位置不动");
                Assert.AreEqual(fireHeight, f.Height, 1e-4f, "整个足止动作期间必须全程滞空（帧 " + expectedFrame + "）");
            }

            // 第 42 帧动作结束切入 Fall，恢复重力下落
            StepIdle(f, 1);
            Assert.AreEqual(FighterState.Fall, f.State);
            Assert.Less(f.VerticalSpeed, 0f, "滞空动作结束后立即恢复重力下落");

            StepIdle(f, 6);
            Assert.Less(f.Height, fireHeight - 0.1f, "切入 Fall 后实际向下掉落");
        }

        [Test]
        public void CancelRulesMatchInputAndOutputBoundaries()
        {
            // 1. 输入侧：Step 位移段结束后允许接主射
            FighterSim fStep = NewHibiki(out SimConfig cfg);
            fStep.Tick(TestMovesets.Frame(0, moveX: 1));
            StepIdle(fStep, 1);
            fStep.Tick(TestMovesets.Frame(fStep.ElapsedFrames, moveX: 1));
            Assert.AreEqual(FighterState.Step, fStep.State);
            StepIdle(fStep, cfg.StepFrames); // 走过 Step 位移前半段（progress >= 0.5）
            fStep.Tick(TestMovesets.Frame(fStep.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(FighterState.Attack, fStep.State, "允许 Step 机动取消接主射");
            Assert.AreEqual(MainId, fStep.Move.Row.Id);

            // 2. 输入侧：其他武装（如格斗 hibiki_n1）命中后进入取消窗口，严禁取消进主射
            var worldMelee = new SimWorld(TestMovesets.Config());
            MoveSet hibikiMoves = HibikiMoves();
            FighterSim fMelee = worldMelee.AddFighter(hibikiMoves, 2000, Vec2.Zero, 0f, 0);
            worldMelee.AddFighter(hibikiMoves, 2000, new Vec2(2.0f, 0f), MechMath.Pi, 1);
            worldMelee.EnableLockOn();
            worldMelee.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            Assert.AreEqual("hibiki_n1", fMelee.Move.Row.Id);
            for (int t = 1; t <= 35 && !fMelee.CancelWindowOpen; t++)
                worldMelee.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
            Assert.IsTrue(fMelee.CancelWindowOpen, "前提：N1 命中后应开放取消窗口");
            worldMelee.Step(new[] { TestMovesets.Frame(worldMelee.Tick, pressed: InputButtons.Shoot), InputFrame.Empty(worldMelee.Tick) });
            Assert.AreEqual("hibiki_n1", fMelee.Move.Row.Id, "严禁其他武装取消进主射");
            Assert.AreEqual(3, fMelee.AmmoOf(MainId), "被拒的取消不得扣主射弹药");

            // 3. 输出侧：主射不能自己取消自己，但可被格斗武装、BD、Step 与特殊机动取消
            FighterSim fMainToMelee = NewHibiki(out _);
            fMainToMelee.Tick(TestMovesets.Frame(0, pressed: InputButtons.Shoot));
            StepIdle(fMainToMelee, 16); // hibiki_main cancel_from = 16
            Assert.IsTrue(fMainToMelee.CancelWindowOpen);

            // 先按 Shoot：不得自我取消重开
            fMainToMelee.Tick(TestMovesets.Frame(fMainToMelee.ElapsedFrames, pressed: InputButtons.Shoot));
            Assert.AreEqual(MainId, fMainToMelee.Move.Row.Id);
            Assert.AreEqual(17, fMainToMelee.Move.Frame, "主射不能直接取消进主射");
            Assert.AreEqual(2, fMainToMelee.AmmoOf(MainId));

            // 再按 Melee：立即取消进格斗武装
            fMainToMelee.Tick(TestMovesets.Frame(fMainToMelee.ElapsedFrames, pressed: InputButtons.Melee));
            Assert.AreEqual(FighterState.Attack, fMainToMelee.State);
            Assert.AreEqual("hibiki_n1", fMainToMelee.Move.Row.Id, "主射后可被格斗武装取消");

            // 4. 输出侧：验证对特殊机动（MoveType.Special）的取消门已打开
            Assert.IsTrue(HibikiMoves().TryGet(MainId, out MoveRow mainRow));
            var runtime = new MoveRuntime(mainRow);
            for (int i = 0; i < 16; i++) runtime.Advance();
            var specialDummy = new MoveRow(
                "hibiki_sp_move", "特殊机动占位", MoveType.Special,
                6, 4, 10, 10, "bd;step", 6, 9, 0f, 0f, 0f, 0, 0, 0, 0, 0f, -1, 0, 0f, 0f, true);
            var subShootDummy = new MoveRow(
                "hibiki_sub", "副射占位", MoveType.Ranged,
                8, 3, 12, 11, "bd;step", 8, 10, 10f, 0.8f, 1.4f, 50, 3, 14, 0, 3f, 2, 0, 0f, 0f, true);
            Assert.IsTrue(runtime.CanCancelToMove(specialDummy), "主射后可被特殊机动（Special）取消");
            Assert.IsFalse(runtime.CanCancelToMove(subShootDummy), "主射不得取消进未授权的远程武装");
        }

        [Test]
        public void MainShootDealsHeavyStunLowKnockbackWithinMidShortRange()
        {
            // 10m 内（有效射程 12.0m 内）独立飞行弹丸经真实飞行时间后命中：60 伤害、26F 大硬直、不倒地、低击退 2.0
            var worldHit = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim attacker = worldHit.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim target = worldHit.AddFighter(moves, 2000, new Vec2(10f, 0f), MechMath.Pi, 1);
            worldHit.EnableLockOn();

            worldHit.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });
            bool sawProjectile = false;
            bool sawHitstun = false;
            int spawnTick = -1;
            int hitTick = -1;
            int maxHitstun = 0;
            float hitKnockbackSpeed = 0f;
            for (int t = 1; t <= 45; t++)
            {
                worldHit.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                if (!sawProjectile && worldHit.Projectiles.Count > 0)
                {
                    sawProjectile = true;
                    spawnTick = t;
                }
                if (attacker.HitsLanded > 0 && hitTick < 0) hitTick = t;
                if (target.State == FighterState.Hitstun)
                {
                    sawHitstun = true;
                    if (target.HitstunFrames > maxHitstun) maxHitstun = target.HitstunFrames;
                    if (target.Velocity.Length > hitKnockbackSpeed) hitKnockbackSpeed = target.Velocity.Length;
                }
            }

            Assert.IsTrue(sawProjectile, "主射应在判定首帧生成独立飞行弹丸");
            Assert.AreEqual(11, spawnTick, "第 11 帧拳锋打穿瞬间生成弹丸");
            Assert.Greater(hitTick, spawnTick + 8, "36 m/s 弹速飞 10m 必须有真实飞行时间（不得当帧瞬移命中）");
            Assert.AreEqual(1, attacker.HitsLanded);
            Assert.AreEqual(60, attacker.DamageDealt);
            Assert.IsTrue(sawHitstun, "打中必须进大硬直而非直接倒地");
            Assert.AreEqual(26, maxHitstun, "受击硬直应为 26F 大硬直");
            Assert.AreEqual(2.0f, hitKnockbackSpeed, 1e-3f, "低击退方便接 BD 追击格斗");
            Assert.AreEqual(0, worldHit.Projectiles.Count, "命中后弹丸立即销毁");

            // 15m 外（超出中短距离射程 12.0m + 判定半径）飞满射程自动消散不命中
            var worldMiss = new SimWorld(TestMovesets.Config());
            FighterSim farAttacker = worldMiss.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            worldMiss.AddFighter(moves, 2000, new Vec2(15f, 0f), MechMath.Pi, 1);
            worldMiss.EnableLockOn();

            worldMiss.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });
            bool sawExpired = false;
            for (int t = 1; t <= 45; t++)
            {
                worldMiss.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                for (int e = 0; e < worldMiss.LastProjectileEvents.Count; e++)
                {
                    if (worldMiss.LastProjectileEvents[e].Kind == ProjectileEventKind.Expired) sawExpired = true;
                }
            }

            Assert.AreEqual(0, farAttacker.HitsLanded, "超出中短射程不应命中");
            Assert.IsTrue(sawExpired, "飞满 12m 最大射程后应触发消散事件");
            Assert.AreEqual(0, worldMiss.Projectiles.Count);
        }

        [Test]
        public void ProjectileSurvivesBoostDashCancelAndTracksUntilStepCutsHoming()
        {
            // 1. 攻方第 13 帧立刻 BD 取消后，已发射的音击波继续独立飞行并追踪横向移动目标
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = HibikiMoves();
            FighterSim shooter = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            FighterSim target = world.AddFighter(moves, 2000, new Vec2(10f, 0f), MechMath.Pi, 1);
            world.EnableLockOn();

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });
            float initialDirY = 0f;
            float steeredDirY = 0f;
            bool shooterCancelledToBd = false;
            bool homingCutTriggered = false;

            for (int t = 1; t <= 40; t++)
            {
                InputFrame p0 = InputFrame.Empty(t);
                InputFrame p1 = InputFrame.Empty(t);

                // 第 16 帧攻方立刻 BD 后撤取消主射（cancel_from = 16，第 17 帧切入 BD）
                if (t == 16) p0 = TestMovesets.Frame(t, pressed: InputButtons.Boost, held: InputButtons.Boost, moveY: -1);
                else if (t > 16 && t <= 22) p0 = TestMovesets.Frame(t, held: InputButtons.Boost, moveY: -1);

                // 靶机从第 11 帧起向左侧走路移动制造横向位移，测试诱导转向
                if (t >= 11 && t <= 18) p1 = TestMovesets.Frame(t, moveX: 1);
                // 第 19/21 帧靶机双击左方向执行 Step，测试 Step 切诱导！
                if (t == 19 || t == 21) p1 = TestMovesets.Frame(t, moveX: -1);

                world.Step(new[] { p0, p1 });

                if (t == 11 && world.Projectiles.Count == 1)
                    initialDirY = world.Projectiles[0].Direction.Y;

                if (t == 17 && shooter.State == FighterState.BoostDash)
                    shooterCancelledToBd = true;

                if (t == 17 && world.Projectiles.Count == 1)
                    steeredDirY = world.Projectiles[0].Direction.Y;

                if (world.Projectiles.Count == 1 && world.Projectiles[0].HomingCut)
                    homingCutTriggered = true;
            }

            Assert.IsTrue(shooterCancelledToBd, "攻方第 13 帧成功 BD 取消");
            Assert.Greater(MechMath.Abs(steeredDirY - initialDirY), 0.01f,
                "目标横向移动期间，独立飞行弹丸必须真实向目标偏转（诱导生效）");
            Assert.IsTrue(homingCutTriggered, "目标执行 Step 后，弹丸必须立即切断诱导（HomingCut = true）");
        }

        [Test]
        public void DeterminismHoldsAcrossAirStopAndAutoReloadSequence()
        {
            SimWorld BuildWorld(out FighterSim p)
            {
                var w = new SimWorld(TestMovesets.Config());
                MoveSet moves = HibikiMoves();
                p = w.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
                w.AddFighter(moves, 2000, new Vec2(11f, 0f), MechMath.Pi, 1);
                p.PlaceAt(Vec2.Zero, 8f, 0f);
                w.EnableLockOn();
                return w;
            }

            SimWorld a = BuildWorld(out FighterSim pa);
            SimWorld b = BuildWorld(out FighterSim pb);

            for (int t = 0; t < 220; t++)
            {
                InputButtons pressed = InputButtons.None;
                InputButtons held = InputButtons.None;
                sbyte mx = 0;
                if (t == 0 || t == 20) { pressed = InputButtons.Boost; held = InputButtons.Boost; mx = 1; }
                else if (t < 4 || (t > 20 && t < 24)) { held = InputButtons.Boost; mx = 1; }
                else if (t == 4 || t == 24 || t == 100) { pressed = InputButtons.Shoot; }

                var frames = new[]
                {
                    new InputFrame(t, held, pressed, InputButtons.None, mx, 0),
                    InputFrame.Empty(t),
                };
                a.Step(frames);
                b.Step(frames);
                Assert.AreEqual(a.StateHash(), b.StateHash(), "第 " + t + " 帧确定性哈希不一致");
            }

            Assert.AreEqual(pa.AmmoOf(MainId), pb.AmmoOf(MainId));
            Assert.AreEqual(pa.ReloadProgressOf(MainId), pb.ReloadProgressOf(MainId));
        }

#if UNITY_EDITOR
        [Test]
        public void HibikiMainAnimationsSamplePunchMotionAndStage2IsWiredToHibikiMoves()
        {
            const string controllerPath = "Assets/_Project/Art/Animations/Common/ac_common_fighter.controller";
            const string hibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";
            const string stage2ScenePath = "Assets/Scenes/Stage2_Blockout.unity";

            var controller = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            Assert.IsNotNull(controller, "缺少共享控制器：" + controllerPath);

            UnityEngine.AnimationClip groundClip = null;
            UnityEngine.AnimationClip airClip = null;
            foreach (var child in controller.layers[0].stateMachine.states)
            {
                if (child.state.name == DSH.Presentation.FighterAnimatorBridge.ClipHibikiMainGround)
                    groundClip = child.state.motion as UnityEngine.AnimationClip;
                else if (child.state.name == DSH.Presentation.FighterAnimatorBridge.ClipHibikiMainAir)
                    airClip = child.state.motion as UnityEngine.AnimationClip;
            }
            Assert.IsNotNull(groundClip, "控制器缺少地面主射剪辑：" + DSH.Presentation.FighterAnimatorBridge.ClipHibikiMainGround);
            Assert.IsNotNull(airClip, "控制器缺少空中主射剪辑：" + DSH.Presentation.FighterAnimatorBridge.ClipHibikiMainAir);

            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(hibikiPrefabPath);
            Assert.IsNotNull(prefab);
            var inst = (UnityEngine.GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                inst.transform.SetPositionAndRotation(UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
                var anim = inst.GetComponentInChildren<UnityEngine.Animator>();
                Assert.IsNotNull(anim);
                var rHand = anim.GetBoneTransform(UnityEngine.HumanBodyBones.RightHand);
                var head = anim.GetBoneTransform(UnityEngine.HumanBodyBones.Head);
                var hips = anim.GetBoneTransform(UnityEngine.HumanBodyBones.Hips);
                Assert.IsNotNull(rHand);

                void VerifyClip(UnityEngine.AnimationClip clip, string label)
                {
                    UnityEngine.Vector3 SampleHand(float t)
                    {
                        var graph = UnityEngine.Playables.PlayableGraph.Create("HibikiMainVerify");
                        try
                        {
                            graph.SetTimeUpdateMode(UnityEngine.Playables.DirectorUpdateMode.Manual);
                            var output = UnityEngine.Animations.AnimationPlayableOutput.Create(graph, "Anim", anim);
                            var playable = UnityEngine.Animations.AnimationClipPlayable.Create(graph, clip);
                            playable.SetTime(t);
                            output.SetSourcePlayable(playable);
                            graph.Evaluate(0f);
                            Assert.Greater(head.position.y - hips.position.y, 0.30f, label + " 脊柱不可塌缩");
                            return rHand.position;
                        }
                        finally
                        {
                            if (graph.IsValid()) graph.Destroy();
                        }
                    }

                    UnityEngine.Vector3 windup = SampleHand(clip.length * 0.20f);
                    UnityEngine.Vector3 impact = SampleHand(clip.length * 0.42f);
                    float punchTravel = UnityEngine.Vector3.Distance(windup, impact);
                    Assert.Greater(punchTravel, 0.30f, label + " 蓄力到出拳爆发的右拳位移必须明显（实际 " + punchTravel + "m）");
                }

                VerifyClip(groundClip, "act_hibiki_main_ground");
                VerifyClip(airClip, "act_hibiki_main_air");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }

            string sceneYaml = File.ReadAllText(stage2ScenePath);
            string hibikiCsvGuid = UnityEditor.AssetDatabase.AssetPathToGUID("Assets/_Project/Data/framedata/hibiki/moves.csv");
            string hibikiAssetGuid = UnityEditor.AssetDatabase.AssetPathToGUID("Assets/_Project/Data/framedata/hibiki/moves.asset");
            StringAssert.Contains("playerMovesCsv: {fileID: 4900000, guid: " + hibikiCsvGuid, sceneYaml,
                "Stage2_Blockout 的 SimulationDriver 必须绑定 hibiki/moves.csv");
            StringAssert.Contains("playerImportedMoves: {fileID: 11400000, guid: " + hibikiAssetGuid, sceneYaml,
                "Stage2_Blockout 的 SimulationDriver 必须绑定 hibiki/moves.asset");
        }
#endif
    }
}
