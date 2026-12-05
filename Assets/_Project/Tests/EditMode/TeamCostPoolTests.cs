using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 对应 C6（Cost 单一刻度）与 G3-1/G3-3（结算可复现、边界情形）。
    /// </summary>
    public class TeamCostPoolTests
    {
        [Test]
        public void SingleScaleSixPointsIsSixThousandMilli()
        {
            var pool = new TeamCostPool();
            Assert.AreEqual(6000, pool.Total);
            Assert.AreEqual(6000, pool.Remaining);
            Assert.IsFalse(pool.IsEmpty);
        }

        [Test]
        public void SpendSubtractsAndClamps()
        {
            var pool = new TeamCostPool();
            Assert.AreEqual(2500, pool.Spend(2500));
            Assert.AreEqual(3500, pool.Remaining);

            Assert.AreEqual(3500, pool.Spend(9999), "超出余量时只扣到 0");
            Assert.AreEqual(0, pool.Remaining);
            Assert.IsTrue(pool.IsEmpty);
        }

        [Test]
        public void FullHealthWhenPoolCoversCharacterCost()
        {
            var pool = new TeamCostPool();
            pool.Spend(1000); // 余 5000
            Assert.AreEqual(1000, pool.ReviveHealth(1000, 2500));
        }

        [Test]
        public void CostOverScalesHealthAndRoundsUp()
        {
            var pool = new TeamCostPool();
            pool.Spend(5000); // 余 1000，低于角色 Cost 2500

            int hp = pool.ReviveHealth(1000, 2500);
            Assert.AreEqual(400, hp, "1000 × 1000 ÷ 2500 = 400");

            // 向上取整验证：1000 × 1001 ÷ 2500 = 400.4 → 401
            var pool2 = new TeamCostPool();
            pool2.Spend(4999); // 余 1001
            Assert.AreEqual(401, pool2.ReviveHealth(1000, 2500));
        }

        [Test]
        public void EmptyPoolCannotRevive()
        {
            var pool = new TeamCostPool();
            pool.Spend(6000);
            Assert.AreEqual(0, pool.ReviveHealth(1000, 2000));
        }

        [Test]
        public void ReviveHealthNeverDropsBelowOneWhenPoolIsNotZero()
        {
            var pool = new TeamCostPool();
            pool.Spend(5999); // 余 1

            int hp = pool.ReviveHealth(1000, 3000);
            Assert.GreaterOrEqual(hp, 1, "余量大于 0 时必须至少复活 1 HP");
        }
    }
}
