using System;

namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑时间只以整数帧推进（C2）。渲染帧率与逻辑帧率解耦（G2-11）。
    ///
    /// 实现要点（踩过的三个坑，全部在这里堵住）：
    /// 1) 用纳秒级双精度累加，不每帧取整 —— 否则 144fps 下一秒只跑 59 格。
    /// 2) 帧号换算带 1e-9 帧容差 —— 144 × (1/144 × 60) 在浮点里是 59.99999999999999。
    /// 3) 单次同步有补帧上限 —— 否则切标签页回来会一口气跑几百帧，锁死。
    /// </summary>
    public sealed class FrameClock
    {
        private const double NsPerFrame = 1_000_000_000.0 / MechMath.LogicFrameRate;
        private const double FrameEpsilon = 1e-9;

        private double _accumNs;

        public int Tick { get; private set; }
        public int DroppedTicks { get; private set; }

        /// <summary>单次 Sync 最多补几帧；超出的计入 DroppedTicks。</summary>
        public int MaxTicksPerSync { get; set; } = 5;

        /// <summary>渲染层插值用的 0..1 余量。</summary>
        public float Alpha
        {
            get
            {
                double frac = _accumNs / NsPerFrame;
                frac -= MechMath.Floor(frac);
                return (float)frac;
            }
        }

        /// <summary>传入这一渲染帧的耗时，返回应当推进的逻辑帧数。不推进 Tick，由调用方 Advance。</summary>
        public int Sync(double deltaSeconds)
        {
            if (deltaSeconds < 0.0) deltaSeconds = 0.0;
            _accumNs += deltaSeconds * 1_000_000_000.0;

            int target = (int)MechMath.Floor(_accumNs / NsPerFrame + FrameEpsilon);
            int n = target - Tick;
            if (n <= 0) return 0;

            if (n > MaxTicksPerSync)
            {
                DroppedTicks += n - MaxTicksPerSync;
                n = MaxTicksPerSync;
                _accumNs = (Tick + n) * NsPerFrame;
            }
            return n;
        }

        public void Advance() => Tick++;

        /// <summary>强制对齐到某一帧（回放 / 重连时用）。</summary>
        public void SeekTo(int tick)
        {
            Tick = tick < 0 ? 0 : tick;
            _accumNs = Tick * NsPerFrame;
        }

        public void Reset()
        {
            Tick = 0;
            DroppedTicks = 0;
            _accumNs = 0.0;
        }
    }
}
