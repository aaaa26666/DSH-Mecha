using System;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 机体互斥（`G2-4` 的几何前提）与"贴脸自转"的回归。
    ///
    /// 现象：玩家走进敌方机体时两者**重叠**，然后两台机体**一直旋转**。
    /// 两个独立缺陷叠在一起：
    ///   1. 模拟层没有机体间间距 —— 两个方块可以站在同一个点上；
    ///   2. 锁定瞄准轴取 `Atan2(目标 − 自己)`，两者重合时这个方向**未定义**，
    ///      每帧在 0 与 π 之间翻，`FaceTowardsLock` 于是每帧朝反方向转。
    /// 修法见 `SimWorld.SeparateOverlaps` 与 `TargetLock` 的退化保护。
    /// </summary>
    public class BodySeparationTests
    {
        private static SimWorld World(out FighterSim player, out FighterSim enemy, float gap,
            SimConfig cfg = null)
        {
            var world = new SimWorld(cfg ?? TestMovesets.Config());
            MoveSet moves = TestMovesets.Standard();
            player = world.AddFighter(moves, 2000, Vec2.Zero, 0f);
            enemy = world.AddFighter(moves, 2000, new Vec2(gap, 0f), (float)Math.PI);
            world.EnableLockOn();
            return world;
        }

        private static float Distance(FighterSim a, FighterSim b) => (b.Position - a.Position).Length;

        [Test]
        public void FightersStandingOnTheSameSpotArePushedApart()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy, gap: 0.05f, cfg: cfg);

            for (int i = 0; i < 60; i++) world.Step(null);

            Assert.GreaterOrEqual(Distance(player, enemy), cfg.MinFighterSeparation * 0.9f,
                "完全重叠的双方必须被推到最小间距之外");
            Assert.Less(Distance(player, enemy), cfg.MinFighterSeparation * 2f,
                "推挤不能把人甩出去 —— 只到最小间距就停");
        }

        [Test]
        public void OverlappingFightersStopSpinning()
        {
            // 玩家一路推向对手：修复前会重叠，重叠后「目标 − 自己」只剩浮点残差，
            // 方向每帧在 0 与 π 之间翻，`FaceTowardsLock` 于是把机体拖着转（用户看到的现象）。
            var world = World(out FighterSim player, out FighterSim enemy, gap: 3f);

            float previousPlayer = player.Facing;
            float previousEnemy = enemy.Facing;
            float playerTurned = 0f;
            float enemyTurned = 0f;
            for (int i = 0; i < 120; i++)
            {
                world.Step(new[] { TestMovesets.Frame(i, moveY: 1) });
                playerTurned += Math.Abs(MechMath.DeltaAngle(previousPlayer, player.Facing));
                enemyTurned += Math.Abs(MechMath.DeltaAngle(previousEnemy, enemy.Facing));
                previousPlayer = player.Facing;
                previousEnemy = enemy.Facing;
            }

            Assert.Less(playerTurned, Math.PI / 2,
                "贴上去之后瞄准轴不该失去定义，机体不该被拖着一直转（累计转角）");
            Assert.Less(enemyTurned, Math.PI / 2, "靶机侧同理");
            TestContext.Progress.WriteLine(
                "[body] 120 帧累计转角 玩家=" + playerTurned.ToString("0.###")
                + " rad 靶机=" + enemyTurned.ToString("0.###") + " rad（修复前 46.551）");
        }

        [Test]
        public void WalkingIntoTheEnemyNeverOverlaps()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy, gap: 3f, cfg: cfg);

            float worst = float.MaxValue;
            for (int i = 0; i < 120; i++)
            {
                // 锁定下推"前"= 朝瞄准轴走向对手
                world.Step(new[] { TestMovesets.Frame(i, moveY: 1) });
                float distance = Distance(player, enemy);
                if (distance < worst) worst = distance;
            }

            Assert.GreaterOrEqual(worst, cfg.MinFighterSeparation * 0.85f,
                "一路推进去也不能穿过对方机体（最坏距离）");
            TestContext.Progress.WriteLine(
                "[body] 推进 120 帧的最坏间距=" + worst.ToString("0.###")
                + " m（最小间距 " + cfg.MinFighterSeparation + "，修复前 7.15e-07）");
        }

        [Test]
        public void TargetSittingInsideThePlayerDoesNotWreckTheAimAxis()
        {
            // 两人卡在同一个点上：方向在本体上无定义。推挤先给一个确定方向（按下标），
            // 瞄准轴随后必须**稳定**下来 —— 断言的是"不再每帧翻"，不是某个具体角度。
            var world = World(out _, out _, gap: 0f);
            for (int i = 0; i < 30; i++) world.Step(null);
            float settled = world.LockOf(0).LockFacing;
            for (int i = 0; i < 30; i++) world.Step(null);

            Assert.AreEqual(settled, world.LockOf(0).LockFacing, 1e-4f,
                "退化方向（目标重合）时瞄准轴应收敛并保持，而不是每帧重算");
        }

        [Test]
        public void WalkingIntoAStandingEnemyDoesNotShoveThem()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy, gap: 3f, cfg: cfg);
            Vec2 enemyStart = enemy.Position;

            for (int i = 0; i < 120; i++) world.Step(new[] { TestMovesets.Frame(i, moveY: 1) });

            Assert.Less((enemy.Position - enemyStart).Length, 0.35f,
                "顶人不能把站着不动的对手推着满场跑（守方不该变成箱子）");
            Assert.GreaterOrEqual(Distance(player, enemy), cfg.MinFighterSeparation * 0.85f,
                "挡住之后仍不许穿进去");
        }

        [Test]
        public void FightersOnDifferentFloorsDoNotPushEachOther()
        {
            var world = World(out FighterSim player, out FighterSim enemy, gap: 0.3f);
            player.PlaceAt(Vec2.Zero, 0f, 0f);
            enemy.PlaceAt(new Vec2(0.3f, 0f), 12f, (float)Math.PI);

            for (int i = 0; i < 30; i++) world.Step(null);

            Assert.AreEqual(0.3f, Distance(player, enemy), 0.02f,
                "一个在 12m 的台子上、一个在脚下：水平投影重合不是重叠，不该互相推");
        }

        [Test]
        public void PointBlankBoostDashFliesPastInsteadOfOrbiting()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy,
                gap: cfg.MinFighterSeparation, cfg: cfg);
            Vec2 enemyStart = enemy.Position;

            float previousAngle = 0f;
            float swept = 0f;
            float worst = float.MaxValue;
            for (int i = 0; i < 60; i++)
            {
                InputButtons pressed = i == 0 ? InputButtons.Boost : InputButtons.None;
                world.Step(new[] { TestMovesets.Frame(i, pressed, InputButtons.Boost, 0, 1) });

                Vec2 delta = player.Position - enemy.Position;
                float distance = delta.Length;
                if (distance < worst) worst = distance;
                float angle = MechMath.Atan2(delta.Y, delta.X);
                if (i > 0) swept += Math.Abs(MechMath.DeltaAngle(previousAngle, angle));
                previousAngle = angle;
            }

            Assert.Greater(player.Position.X, enemyStart.X + 5f,
                "贴脸 BD 应该贴着敌机飞过去，而不是被它挡住");
            Assert.Less(worst, cfg.MinFighterSeparation, "高速位移不吃互斥：允许从机体上掠过");
            Assert.Less(swept, Math.PI + 0.5f,
                "穿过去时方位角只该翻一次（≈π）；绕着敌机转就是好几圈（修复前 60 帧 51.4 rad）");
        }

        [Test]
        public void DashIntoTheEnemyIsSeparatedAgainOnceItEnds()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy,
                gap: cfg.MinFighterSeparation, cfg: cfg);

            // 只喷 3 帧就松手：机体擦着对手停下，落地后互斥必须重新生效
            for (int i = 0; i < 3; i++)
            {
                InputButtons pressed = i == 0 ? InputButtons.Boost : InputButtons.None;
                world.Step(new[] { TestMovesets.Frame(i, pressed, InputButtons.Boost, 0, 1) });
            }
            for (int i = 3; i < 120; i++) world.Step(null);

            Assert.GreaterOrEqual(Distance(player, enemy), cfg.MinFighterSeparation * 0.9f,
                "高速段允许掠过，停下之后不许保持重叠");
        }

        [Test]
        public void RepeatedBoostPressesDoNotRefreezeTheDashAxis()
        {
            // 某些输入源在按住期间会每帧都报 Pressed，于是起手分支每帧都被调用一次。
            // 若那里无条件刷新方向基准轴，贴脸 BD 会立刻退回"绕着敌机转"。
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy,
                gap: cfg.MinFighterSeparation, cfg: cfg);
            Vec2 enemyStart = enemy.Position;

            float previousAngle = 0f;
            float swept = 0f;
            for (int i = 0; i < 60; i++)
            {
                world.Step(new[] { TestMovesets.Frame(i, InputButtons.Boost, InputButtons.Boost, 0, 1) });
                float angle = MechMath.Atan2((player.Position - enemy.Position).Y,
                    (player.Position - enemy.Position).X);
                if (i > 0) swept += Math.Abs(MechMath.DeltaAngle(previousAngle, angle));
                previousAngle = angle;
            }

            Assert.Greater(player.Position.X, enemyStart.X + 5f, "重复按下不该改变飞行方向");
            Assert.Less(swept, Math.PI + 0.5f, "重复按下不该重新冻结基准轴（会变回绕圈）");
        }

        [Test]
        public void SeparationLeavesFacingAndVelocityAlone()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = World(out FighterSim player, out FighterSim enemy, gap: 0.1f, cfg: cfg);

            world.Step(null);
            float distance = Distance(player, enemy);
            Assert.Greater(distance, 0.1f, "确实被推开了");

            // 推挤是"实体不可重叠"，不是"被撞飞"：不该顺带给速度
            world.Step(new[] { InputFrame.Empty(1) });
            Assert.AreEqual(0f, player.Velocity.Length, 1e-4f, "推挤不产生位移速度");
        }
    }
}
