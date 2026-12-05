using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 表现层驱动：把渲染帧时间喂给 FrameClock，按整数逻辑帧推进模拟。
    ///
    /// 这一层允许用 UnityEngine；模拟层不允许（C1）。
    /// 现在只推进帧号，阶段 2 接状态机时在 Step 里调用 sim.Tick(input)。
    /// </summary>
    [AddComponentMenu("DSH/Simulation Driver")]
    public sealed class SimulationDriver : MonoBehaviour
    {
        [SerializeField, Min(1), Tooltip("单次同步最多补几帧，防止卡顿后一次性追帧")]
        private int maxTicksPerSync = 5;

        [SerializeField, Tooltip("关闭后不推进逻辑帧（用于暂停/单步调试）")]
        private bool running = true;

        private FrameClock _clock = new FrameClock();

        public FrameClock Clock => _clock;
        public int Tick => _clock.Tick;
        public int DroppedTicks => _clock.DroppedTicks;
        public float Alpha => _clock.Alpha;
        public bool Running { get => running; set => running = value; }

        private void Awake()
        {
            _clock.MaxTicksPerSync = maxTicksPerSync < 1 ? 1 : maxTicksPerSync;
        }

        private void Update()
        {
            if (!running) return;

            int steps = _clock.Sync(Time.deltaTime);
            for (int i = 0; i < steps; i++)
            {
                Step(_clock.Tick);
                _clock.Advance();
            }
        }

        /// <summary>单步推进一帧（调试用）。</summary>
        public void StepOnce()
        {
            Step(_clock.Tick);
            _clock.Advance();
        }

        private void Step(int tick)
        {
            // 阶段 2 接入：_sim.Tick(tick, inputFrame);
        }
    }
}
