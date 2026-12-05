using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 对应 G2-7：硬直中按下不丢、结束即补发、超窗口过期。
    /// </summary>
    public class InputBufferTests
    {
        private static InputFrame Press(int tick, InputButtons button) =>
            new InputFrame(tick, button, button, InputButtons.None, 0, 0);

        [Test]
        public void WithinWindowIsConsumed()
        {
            var buffer = new InputBuffer(8);
            buffer.Push(Press(100, InputButtons.Boost), 100);

            bool ok = buffer.TryConsume(108, out var buttons, out _, out _);

            Assert.IsTrue(ok, "窗口内（8 帧）应可消费");
            Assert.AreEqual(InputButtons.Boost, buttons);
        }

        [Test]
        public void BeyondWindowExpiresAndIsNotConsumed()
        {
            var buffer = new InputBuffer(8);
            buffer.Push(Press(100, InputButtons.Boost), 100);

            bool ok = buffer.TryConsume(109, out _, out _, out _);

            Assert.IsFalse(ok, "超过窗口应过期");
            Assert.IsFalse(buffer.HasPending, "过期后缓冲应被清空");
        }

        [Test]
        public void DirectionIsBufferedToo()
        {
            var buffer = new InputBuffer(8);
            var f = new InputFrame(100, InputButtons.None, InputButtons.None, InputButtons.None, -1, 0);
            buffer.Push(f, 100);

            buffer.TryConsume(103, out _, out sbyte mx, out sbyte my);

            Assert.AreEqual(-1, mx, "方向应一并缓冲（Step 不会退回正面）");
            Assert.AreEqual(0, my);
        }

        [Test]
        public void MultiplePressesMergeIntoSingleConsume()
        {
            var buffer = new InputBuffer(8);
            buffer.Push(Press(100, InputButtons.Shoot), 100);
            buffer.Push(Press(102, InputButtons.Melee), 102);

            bool ok = buffer.TryConsume(105, out var buttons, out _, out _);

            Assert.IsTrue(ok);
            Assert.IsTrue((buttons & InputButtons.Shoot) != 0);
            Assert.IsTrue((buttons & InputButtons.Melee) != 0);
        }

        [Test]
        public void ConsumeClearsBuffer()
        {
            var buffer = new InputBuffer(8);
            buffer.Push(Press(100, InputButtons.Boost), 100);

            buffer.TryConsume(101, out _, out _, out _);
            bool second = buffer.TryConsume(102, out _, out _, out _);

            Assert.IsFalse(second, "同一次按下只能补发一次");
        }
    }
}
