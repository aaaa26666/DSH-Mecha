using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 对应 G2-11 / G2-1：逻辑帧率与渲染帧率解耦，同一段时间跑出的逻辑帧数必须一致。
    /// </summary>
    public class FrameClockTests
    {
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        [TestCase(240)]
        public void TenSecondsIsAlwaysSixHundredTicks(int fps)
        {
            var clock = new FrameClock();
            double dt = 1.0 / fps;
            int renderFrames = fps * 10;

            for (int i = 0; i < renderFrames; i++)
            {
                int steps = clock.Sync(dt);
                for (int k = 0; k < steps; k++) clock.Advance();
            }

            Assert.AreEqual(600, clock.Tick, $"{fps}fps 下 10 秒应恰好 600 逻辑帧");
            Assert.AreEqual(0, clock.DroppedTicks, "正常帧率下不应掉帧");
        }

        [Test]
        public void NoDriftOverSixtySecondsAt144Fps()
        {
            var clock = new FrameClock();
            const double dt = 1.0 / 144.0;

            for (int i = 0; i < 144 * 60; i++)
            {
                int steps = clock.Sync(dt);
                for (int k = 0; k < steps; k++) clock.Advance();
            }

            Assert.AreEqual(3600, clock.Tick, "144fps 跑 60 秒应恰好 3600 逻辑帧，且不累积漂移");
        }

        [Test]
        public void LowFrameRateStillLandsOnSixtyPerSecond()
        {
            // 20fps：每渲染帧应推进 3 帧逻辑
            var clock = new FrameClock();
            const double dt = 1.0 / 20.0;

            for (int i = 0; i < 20 * 5; i++)
            {
                int steps = clock.Sync(dt);
                for (int k = 0; k < steps; k++) clock.Advance();
            }

            Assert.AreEqual(300, clock.Tick, "20fps 跑 5 秒应恰好 300 逻辑帧");
        }

        [Test]
        public void StallIsClampedAndReportedAsDropped()
        {
            var clock = new FrameClock { MaxTicksPerSync = 5 };

            int steps = clock.Sync(2.0); // 卡了 2 秒 = 120 帧

            Assert.AreEqual(5, steps, "单次同步应被钳制到上限");
            Assert.AreEqual(115, clock.DroppedTicks, "被丢弃的 115 帧应被记录");
        }

        [Test]
        public void AlphaStaysWithinUnitInterval()
        {
            var clock = new FrameClock();
            for (int i = 0; i < 300; i++)
            {
                clock.Sync(1.0 / 144.0);
                Assert.That(clock.Alpha, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void SeekToRestoresExactTick()
        {
            var clock = new FrameClock();
            clock.SeekTo(1234);
            Assert.AreEqual(1234, clock.Tick);

            int steps = clock.Sync(1.0 / 60.0);
            Assert.AreEqual(1, steps, "Seek 之后应按帧对齐继续推进");
        }
    }
}
