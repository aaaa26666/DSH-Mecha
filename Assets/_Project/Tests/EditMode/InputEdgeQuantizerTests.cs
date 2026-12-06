using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 输入边沿：按住 ≠ 每帧按下。
    ///
    /// 这条曾经写错过（`pressed |= 上一帧按下 & 本帧按住`），后果是
    /// 按住 Boost 每帧都算按下 → BD 每帧重新起手 → 气槽 6 帧扣光 → 冲不动；
    /// 同一错误还会让按住跳跃无限上升、按住射击永远卡在第 0 帧。
    /// 所以这里同时锁住"按住只触发一次"与"组合键按住的边沿"。
    /// </summary>
    public class InputEdgeQuantizerTests
    {
        [Test]
        public void HeldButtonReportsPressedOnlyOnTheFirstFrame()
        {
            var q = new InputEdgeQuantizer();

            InputFrame first = q.Build(0, InputButtons.Boost, false, 0, 0);
            Assert.IsTrue(first.WasPressed(InputButtons.Boost), "按下那一帧必须是 Pressed");

            for (int t = 1; t < 10; t++)
            {
                InputFrame held = q.Build(t, InputButtons.Boost, false, 0, 0);
                Assert.IsTrue(held.Has(InputButtons.Boost), "按住期间 Held 保持");
                Assert.IsFalse(held.WasPressed(InputButtons.Boost), "按住不等于又按了一次（第 " + t + " 帧）");
            }
        }

        [Test]
        public void ReleaseIsReportedOnceThenNothing()
        {
            var q = new InputEdgeQuantizer();
            q.Build(0, InputButtons.Boost, false, 0, 0);

            InputFrame released = q.Build(1, InputButtons.None, false, 0, 0);
            Assert.IsTrue(released.WasReleased(InputButtons.Boost), "松开那一帧报 Released");
            Assert.IsFalse(released.Has(InputButtons.Boost));

            InputFrame idle = q.Build(2, InputButtons.None, false, 0, 0);
            Assert.IsFalse(idle.WasReleased(InputButtons.Boost), "之后不再重复报松开");
        }

        [Test]
        public void PressingAgainAfterReleaseIsANewPress()
        {
            var q = new InputEdgeQuantizer();
            q.Build(0, InputButtons.Boost, false, 0, 0);
            q.Build(1, InputButtons.None, false, 0, 0);

            InputFrame again = q.Build(2, InputButtons.Boost, false, 0, 0);
            Assert.IsTrue(again.WasPressed(InputButtons.Boost), "松开后再按算新的一次按下（BD 追加要靠它）");
        }

        [Test]
        public void TwoButtonsAtOnceDoNotEatEachOther()
        {
            var q = new InputEdgeQuantizer();

            InputFrame f = q.Build(0, InputButtons.Shoot | InputButtons.Melee, false, 0, 0);

            Assert.IsTrue(f.WasPressed(InputButtons.Shoot));
            Assert.IsTrue(f.WasPressed(InputButtons.Melee), "同帧两键各有自己的边沿，不需要靠'上一帧按下'兜底");
        }

        [Test]
        public void ComboKeyFiresOnceOnRisingEdge()
        {
            var q = new InputEdgeQuantizer();

            InputFrame comboOn = q.Build(0, InputButtons.Boost, true, 0, 0);
            Assert.IsTrue(comboOn.WasPressed(InputButtons.Awaken), "组合键成立那一帧补一枚 Awaken");
            Assert.IsTrue(comboOn.WasPressed(InputButtons.Boost), "组合键不影响同帧其它键的边沿");

            InputFrame comboHeld = q.Build(1, InputButtons.Boost, true, 0, 0);
            Assert.IsFalse(comboHeld.WasPressed(InputButtons.Awaken), "按住组合键不重复触发觉醒");
        }

        [Test]
        public void MoveAxesArePassedThroughUnchanged()
        {
            var q = new InputEdgeQuantizer();
            InputFrame f = q.Build(7, InputButtons.None, false, -1, 1);

            Assert.AreEqual(-1, f.MoveX);
            Assert.AreEqual(1, f.MoveY);
            Assert.AreEqual(7, f.Tick);
        }

        [Test]
        public void ResetClearsEdges()
        {
            var q = new InputEdgeQuantizer();
            q.Build(0, InputButtons.Boost, false, 0, 0);

            q.Reset();
            InputFrame f = q.Build(1, InputButtons.Boost, false, 0, 0);

            Assert.IsTrue(f.WasPressed(InputButtons.Boost), "Reset 后同一按键重新算新按下");
        }
    }
}
