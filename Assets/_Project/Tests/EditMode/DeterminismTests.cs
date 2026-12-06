using System.Collections.Generic;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 确定性：同一逻辑帧序列必须给出逐位相同的状态（`G2-1` 的核心，也是 `G2-16` 回放的前提）。
    ///
    /// 这里验的是**逻辑层**确定性：同一批 InputFrame 喂进去，状态哈希逐帧相等。
    /// 跨渲染帧率（30/60/144/240fps）的逐位一致还要叠 FrameClock（`G2-11` 已验）；
    /// 完整 `G2-1` 要在表现层驱动下录屏 + 深比较，属上机项。
    /// </summary>
    public class DeterminismTests
    {
        /// <summary>一段覆盖 BD / 跳跃 / 射击 / 方向切换的 600 帧脚本。</summary>
        private static List<InputFrame> BuildScript(int frames = 600)
        {
            var script = new List<InputFrame>(frames);
            for (int t = 0; t < frames; t++)
            {
                InputButtons pressed = InputButtons.None;
                InputButtons held = InputButtons.None;
                sbyte x = 0;
                sbyte y = 0;

                int phase = t % 37;
                if (phase == 0) pressed |= InputButtons.Boost;
                if (phase < 6) held |= InputButtons.Boost;

                int jumpPhase = t % 53;
                if (jumpPhase == 0) pressed |= InputButtons.Jump;
                if (jumpPhase < 4) held |= InputButtons.Jump;

                int shootPhase = t % 61;
                if (shootPhase == 0) pressed |= InputButtons.Shoot;
                if (shootPhase < 2) held |= InputButtons.Shoot;

                int dirPhase = (t / 90) % 4;
                switch (dirPhase)
                {
                    case 0: y = 1; break;
                    case 1: x = 1; break;
                    case 2: y = -1; break;
                    default: x = -1; break;
                }

                script.Add(new InputFrame(t, held, pressed, InputButtons.None, x, y));
            }
            return script;
        }

        private static FighterSim NewFighter(out SimWorld world)
        {
            world = new SimWorld(TestMovesets.Config());
            return world.AddFighter(TestMovesets.Standard(), 2000, Vec2.Zero, 0f);
        }

        [Test]
        public void SameInputScriptGivesIdenticalHashEveryFrame()
        {
            List<InputFrame> script = BuildScript();

            FighterSim a = NewFighter(out SimWorld worldA);
            FighterSim b = NewFighter(out SimWorld worldB);

            for (int i = 0; i < script.Count; i++)
            {
                worldA.Step(new[] { script[i] });
                worldB.Step(new[] { script[i] });

                Assert.AreEqual(worldA.StateHash(), worldB.StateHash(), "第 " + i + " 帧状态哈希不一致");
                Assert.AreEqual(a.Position.X, b.Position.X, 0f, "位置必须逐位相同（X）");
                Assert.AreEqual(a.Position.Y, b.Position.Y, 0f, "位置必须逐位相同（Y）");
                Assert.AreEqual(a.Boost.Current, b.Boost.Current, 0f, "气槽必须逐位相同");
            }
        }

        [Test]
        public void ReplayOfRecordedSequenceReproducesFinalHash()
        {
            List<InputFrame> script = BuildScript(300);

            // 第一次：边跑边录
            FighterSim live = NewFighter(out SimWorld liveWorld);
            var recording = new ReplayBuffer();
            for (int i = 0; i < script.Count; i++)
            {
                recording.Record(script[i]);
                liveWorld.Step(new[] { script[i] });
            }
            ulong liveHash = liveWorld.StateHash();

            // 第二次：只凭录下来的输入重放
            NewFighter(out SimWorld replayWorld);
            recording.Rewind();
            int replayed = 0;
            while (recording.TryPlayBack(out InputFrame frame))
            {
                replayWorld.Step(new[] { frame });
                replayed++;
            }

            Assert.AreEqual(script.Count, replayed, "回放帧数必须与录制帧数一致");
            Assert.AreEqual(liveHash, replayWorld.StateHash(), "同一输入序列重放，结果必须逐位一致（G2-16）");
            Assert.Greater(live.ElapsedFrames, 0);
        }

        [Test]
        public void HashActuallyDistinguishesDifferentStates()
        {
            // 防"哈希恒等于常量"的假门
            FighterSim a = NewFighter(out SimWorld worldA);
            FighterSim b = NewFighter(out SimWorld worldB);

            worldA.Step(new[] { new InputFrame(0, InputButtons.Boost, InputButtons.Boost, InputButtons.None, 0, 1) });
            worldB.Step(new[] { InputFrame.Empty(0) });

            Assert.AreNotEqual(worldA.StateHash(), worldB.StateHash(), "不同输入必须给出不同哈希");
            Assert.AreNotEqual(a.State, b.State);
        }

        [Test]
        public void EmptyInputStillAdvancesTickAndStaysStable()
        {
            NewFighter(out SimWorld world);
            ulong h0 = world.StateHash();

            for (int i = 0; i < 60; i++) world.Step(null);

            Assert.AreEqual(60, world.Tick);
            Assert.AreNotEqual(h0, world.StateHash(), "帧号本身也必须进哈希");
        }
    }
}
