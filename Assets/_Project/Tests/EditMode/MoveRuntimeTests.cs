using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 帧数据驱动器：発生 / 持続 / 後摇 / 取消窗口 / 判定窗口。
    /// 对应 C4（相位是帧号的纯函数）与 G2-4（判定只在持続帧存在）。
    /// </summary>
    public class MoveRuntimeTests
    {
        // 测试用 br：startup 8 / active 3 / recovery 12 → 总长 23；判定 8..10；cancel_from 11
        private static MoveRuntime Br()
        {
            Assert.IsTrue(TestMovesets.Standard().TryGet("br", out MoveRow row));
            return new MoveRuntime(row);
        }

        private static void AdvanceTo(MoveRuntime move, int frame)
        {
            while (move.Frame < frame) move.Advance();
        }

        [Test]
        public void PhaseBoundariesFollowStartupActiveRecovery()
        {
            MoveRuntime m = Br();

            Assert.AreEqual(MovePhase.Startup, m.Phase, "第 0 帧是発生");
            AdvanceTo(m, 7);
            Assert.AreEqual(MovePhase.Startup, m.Phase, "第 7 帧仍是発生");
            AdvanceTo(m, 8);
            Assert.AreEqual(MovePhase.Active, m.Phase, "第 8 帧进持続");
            AdvanceTo(m, 10);
            Assert.AreEqual(MovePhase.Active, m.Phase, "第 10 帧是持続末帧");
            AdvanceTo(m, 11);
            Assert.AreEqual(MovePhase.Recovery, m.Phase, "第 11 帧进後摇");
            AdvanceTo(m, 22);
            Assert.AreEqual(MovePhase.Recovery, m.Phase);
            AdvanceTo(m, 23);
            Assert.AreEqual(MovePhase.Done, m.Phase, "23 = 三段总长，招已结束");
            Assert.IsTrue(m.IsFinished);
        }

        [Test]
        public void HitboxExistsOnlyInsideActiveFrames()
        {
            MoveRuntime m = Br();

            for (int f = 0; f < m.Row.TotalFrames; f++)
            {
                bool expected = f >= 8 && f <= 10;
                Assert.AreEqual(expected, m.HasHitbox, "帧 " + f + " 的判定存在性");
                if (!expected) Assert.IsTrue(m.Phase != MovePhase.Active, "判定只可能挂在持続帧");
                m.Advance();
            }
        }

        [Test]
        public void CancelWindowOpensAtCancelFrom()
        {
            MoveRuntime m = Br();

            AdvanceTo(m, 10);
            Assert.IsFalse(m.CancelWindowOpen, "持続帧内不能取消（cancel_from 11）");

            AdvanceTo(m, 11);
            Assert.IsTrue(m.CancelWindowOpen, "第 11 帧起可取消");
            Assert.IsTrue(m.CanCancelTo(CancelKind.BoostDash), "cancel_to 里有 bd");
            Assert.IsTrue(m.CanCancelTo(CancelKind.Step), "cancel_to 里有 step");
            Assert.IsFalse(m.CanCancelTo(CancelKind.Guard), "cancel_to 里没有 guard");
            Assert.IsFalse(m.CanCancelTo(CancelKind.Jump), "cancel_to 里没有 jump");
        }

        [Test]
        public void CancelFromMinusOneMeansNeverCancelable()
        {
            var row = new MoveRow(
                "locked", "不可取消", MoveType.Special,
                6, 2, 10,
                -1, "bd;step;jump",
                6, 7,
                1f, 0.5f, 1f,
                10, 3, 10, 0, 0f,
                -1, 0, 0f, 0f, false);

            var m = new MoveRuntime(row);
            AdvanceTo(m, 15);

            Assert.IsFalse(m.CancelWindowOpen, "cancel_from = -1 表示整招不可取消");
            Assert.IsFalse(m.CanCancelTo(CancelKind.BoostDash));
        }

        [Test]
        public void MoveCancelRequiresNamedTargetId()
        {
            Assert.IsTrue(TestMovesets.Standard().TryGet("bs", out MoveRow bs));
            var m = new MoveRuntime(bs);

            AdvanceTo(m, 14); // bs 的 cancel_from
            Assert.IsTrue(m.CancelWindowOpen);
            Assert.IsTrue(m.CanCancelTo(CancelKind.Jump), "bs 的 cancel_to 里有 jump");
            Assert.IsFalse(m.CanCancelToMove("br"), "bs 的 cancel_to 没有点名 br，不能招取消");
        }

        [Test]
        public void CsvParsedCancelListIsCaseInsensitiveAndTrimmed()
        {
            var row = new MoveRow(
                "c", "取消表", MoveType.Melee,
                4, 2, 8,
                6, " BD ; Step ;Jump ",
                4, 5,
                1f, 0.5f, 1f,
                1, 1, 1, 0, 0f,
                -1, 0, 0f, 0f, false);

            var m = new MoveRuntime(row);
            AdvanceTo(m, 6);

            Assert.IsTrue(m.CanCancelTo(CancelKind.BoostDash));
            Assert.IsTrue(m.CanCancelTo(CancelKind.Step));
            Assert.IsTrue(m.CanCancelTo(CancelKind.Jump));
        }
    }
}
