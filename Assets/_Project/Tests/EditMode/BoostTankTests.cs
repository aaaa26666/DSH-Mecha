using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 对应 S5.2 / S6 的气槽锚点与 G2-9 的"气槽次数符合填写值"。
    /// 这些断言只锁**关系**（÷6、÷7、×1.2、258F 过热），不锁最终手感数值——
    /// 数值由人工在阶段 2 手感验收后填进 S6。
    /// </summary>
    public class BoostTankTests
    {
        private static SimConfig Cfg => TestMovesets.Config();

        [Test]
        public void CostTierMatchesAnchor()
        {
            var cfg = Cfg;

            Assert.AreEqual(12.5f, cfg.BaseBoostDashCost(3000), 1e-4f, "Cost 3000：100 ÷ 8");
            Assert.AreEqual(100f / 7f, cfg.BaseBoostDashCost(2500), 1e-4f, "Cost 2500：100 ÷ 7");
            Assert.AreEqual(100f / 6f, cfg.BaseBoostDashCost(2000), 1e-4f, "Cost 2000：100 ÷ 6");
            Assert.AreEqual(100f / 6f, cfg.BaseBoostDashCost(1500), 1e-4f, "Cost 1500：100 ÷ 6");
        }

        [Test]
        public void FullBoostAllowsExactlySixBoostDashesForCost2000()
        {
            var tank = new BoostTank(Cfg, 2000);
            int count = 0;
            while (tank.TrySpend(tank.BoostDashCost)) count++;

            Assert.AreEqual(6, count, "S5.2：100 ÷ 6 = 满槽 6 次 BD");
            Assert.IsTrue(tank.Overheated, "打满 6 次后应当进气槽过热");
        }

        [Test]
        public void StepCostIsBdTimesOnePointTwo_AndGivesFiveUses()
        {
            var tank = new BoostTank(Cfg, 2000);
            Assert.AreEqual(tank.BoostDashCost * 1.2f, tank.StepCost, 1e-4f, "S5.2：Step ≈ BD × 1.2");

            int count = 0;
            while (tank.TrySpend(tank.StepCost)) count++;
            Assert.AreEqual(5, count, "S5.2：满槽约 5 次 Step");
        }

        [Test]
        public void OverheatBlocksSpendUntilRefilled()
        {
            var tank = new BoostTank(Cfg, 2000);
            while (tank.TrySpend(tank.BoostDashCost)) { }

            Assert.IsTrue(tank.Overheated);
            Assert.IsFalse(tank.TrySpend(tank.BoostDashCost), "过热期间不能再付 BD");
            Assert.IsFalse(tank.CanAfford(tank.BoostDashCost));
            Assert.IsTrue(tank.CanAfford(0f), "成本为 0 的动作不受过热影响");

            for (int i = 0; i < 400 && tank.Overheated; i++)
                tank.RecoverPerSecond(Cfg.OverheatRecoverPerSecond);

            Assert.IsFalse(tank.Overheated, "回满后解除过热");
            Assert.IsTrue(tank.TrySpend(tank.BoostDashCost));
        }

        [Test]
        public void HoldingBoostReachesOverheatAfterTheReverseEngineeredWindow()
        {
            // 本家口径：起手先扣 bdCost → 起手后 12F 不收巡航费 → 剩下的按速率烧完。
            // 三段加起来 = 4.3 秒 = 258F（本家实测 258）。
            var cfg = Cfg;
            var tank = new BoostTank(cfg, 2000);
            Assert.IsTrue(tank.TrySpend(tank.BoostDashCost), "先付起手成本");

            int cruising = 0;
            while (!tank.Overheated && cruising < 400)
            {
                tank.DrainPerSecond(tank.BoostDashSustainPerSecond);
                cruising++;
            }

            Assert.AreEqual(246, cruising, 2,
                "起手之后还要烧 246F 才过热；加 12F 不收费的起手段 = 258F（4.3s）");
            Assert.AreEqual(258, cruising + cfg.BoostDashMinFrames, 2, "总时长对齐本家的 258F");
        }

        [Test]
        public void SustainDurationIsTheSameAcrossCostTiers()
        {
            // 全机共通的不是"每秒速率"，而是"按住到过热的总时长"。
            // 起手成本大的机体（3000 扣 12.5）剩得多，所以速率略快，但总时长一样。
            var cfg = Cfg;
            foreach (int cost in new[] { 1500, 2000, 2500, 3000 })
            {
                var tank = new BoostTank(cfg, cost);
                tank.TrySpend(tank.BoostDashCost);

                int frames = 0;
                while (!tank.Overheated && frames < 400)
                {
                    tank.DrainPerSecond(tank.BoostDashSustainPerSecond);
                    frames++;
                }

                Assert.That(frames, Is.InRange(244, 248),
                    "Cost " + cost + " 的巡航段也应 ≈246F（总时长一致，不是速率一致）");
            }
        }

        [Test]
        public void JumpThenHoldReachesOverheatInTwoPointFiveSeconds()
        {
            // 起跳先扣 4，剩下的 96 按 (96 ÷ 2.5s) 烧 → 正好 150F（本家实测 150）。
            var cfg = Cfg;
            var tank = new BoostTank(cfg, 2000);

            Assert.IsTrue(tank.TrySpend(cfg.JumpCost), "起跳先扣 4");
            Assert.AreEqual(96f, tank.Current, 1e-3f);

            int frames = 0;
            while (!tank.Overheated && frames < 400)
            {
                tank.DrainPerSecond(cfg.JumpHoldDrainPerSecond);
                frames++;
            }

            Assert.AreEqual(150, frames, 2, "扣除起跳成本后，长按 150F（2.5s）到过热");
        }

        [Test]
        public void LandingRefillIsInstantAndClearsOverheat()
        {
            var tank = new BoostTank(Cfg, 2000);
            while (tank.TrySpend(tank.BoostDashCost)) { }

            tank.RefillOnLand();

            Assert.IsTrue(tank.IsFull, "S5.2：着地瞬间全满（不是硬直结束才回）");
            Assert.IsFalse(tank.Overheated);
        }

        [Test]
        public void LandingStunCurveMatchesEveryAnchor()
        {
            var cfg = Cfg;

            // 本家复刻规格的逐档实测锚点（二次函数，半槽以上恒定最短）：
            //   100% → 20 ｜ 50% → 20 ｜ 40% → 21 ｜ 30% → 24 ｜ 25% → 26 ｜ 20% → 28 ｜ 10% → 34 ｜ 5% → 38 ｜ 0% → 42
            Assert.AreEqual(20, cfg.LandingStunFrames(100f, false), "满槽 → 20F（青着地，最短）");
            Assert.AreEqual(20, cfg.LandingStunFrames(50f, false), "正好半槽 → 仍是 20F");
            Assert.AreEqual(21, cfg.LandingStunFrames(40f, false), "40% → 21F");
            Assert.AreEqual(24, cfg.LandingStunFrames(30f, false), "30% → 24F");
            Assert.AreEqual(26, cfg.LandingStunFrames(25f, false), "25% → 26F（橙着地）");
            Assert.AreEqual(28, cfg.LandingStunFrames(20f, false), "20% → 28F（赤着地）");
            Assert.AreEqual(34, cfg.LandingStunFrames(10f, false), "10% → 34F");
            Assert.AreEqual(38, cfg.LandingStunFrames(5f, false), "5% → 38F");
            Assert.AreEqual(42, cfg.LandingStunFrames(0f, false), "0% → 42F（与过热同口径）");
            Assert.AreEqual(42, cfg.LandingStunFrames(100f, true), "过热 → 一律 42F");
        }

        [Test]
        public void LandingStunIsMonotonicInRemainingBoost()
        {
            var cfg = Cfg;

            // 从 1% 起算：0% 是本家的特判（与过热同口径 42F），比 1%（41F）大一点，
            // 那一帧的跳变是规则本身，不是曲线错误。
            int previous = int.MaxValue;
            for (float boost = 1f; boost <= 100f; boost += 1f)
            {
                int frames = cfg.LandingStunFrames(boost, false);
                Assert.LessOrEqual(frames, previous, "残量越多硬直不能更长（" + boost + "%）");
                Assert.That(frames, Is.InRange(20, 42));
                previous = frames;
            }

            Assert.AreEqual(42, cfg.LandingStunFrames(0f, false), "0% 直接按过热口径封顶");
        }
    }
}
