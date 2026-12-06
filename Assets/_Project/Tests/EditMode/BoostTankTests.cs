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
        public void HoldingBoostReachesOverheatAround258Frames()
        {
            var tank = new BoostTank(Cfg, 2000);

            for (int i = 0; i < 257; i++) tank.DrainPerSecond(Cfg.BoostHoldDrainPerSecond);
            Assert.IsFalse(tank.Overheated, "257F（≈4.28s）还没到过热");

            tank.DrainPerSecond(Cfg.BoostHoldDrainPerSecond);
            Assert.IsTrue(tank.Overheated, "258F（≈4.3s）到过热（S5.2 锚点）");
        }

        [Test]
        public void HoldingJumpReachesOverheatAround150Frames()
        {
            var tank = new BoostTank(Cfg, 2000);

            for (int i = 0; i < 149; i++) tank.DrainPerSecond(Cfg.JumpHoldDrainPerSecond);
            Assert.IsFalse(tank.Overheated);

            tank.DrainPerSecond(Cfg.JumpHoldDrainPerSecond);
            Assert.IsTrue(tank.Overheated, "150F（≈2.5s）到过热（S5.2 锚点）");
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
        public void LandingStunCurveMatchesAnchor()
        {
            var cfg = Cfg;

            // 本家实测（项目私有标定文档（不入库） §2）：橙着地 26F / 赤着地 28F / 过热 42F，
            // 残量从半槽掉到空只多约 2 帧，跳变发生在过热那一下。
            Assert.AreEqual(26, cfg.LandingStunFrames(100f, false), "残量满 → 26F");
            Assert.AreEqual(26, cfg.LandingStunFrames(50f, false), "残量正好半槽 → 仍是 26F");
            Assert.AreEqual(27, cfg.LandingStunFrames(25f, false), "半槽到空的中点 → 27F（只多 1 帧）");
            Assert.AreEqual(28, cfg.LandingStunFrames(0f, false), "残量 0 → 28F（赤着地）");
            Assert.AreEqual(42, cfg.LandingStunFrames(100f, true), "过热 → 一律 42F");
        }
    }
}
