using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 镜头震动（本家 `ShakeEffectSetting` 的 `_L1.._L6` 六档）。
    ///
    /// 本家给的是 **(Size, ZSize, Duration)** 三元组，六级：
    ///   L1 0.05 / 0.132s　L2 0.1 / 0.2s　L3 0.4 / 0.3s
    ///   L4 0.4 / 0.4s　　L5 0.2 / 0.5s　L6 0.2 / 0.6s
    /// 形状上：**L3/L4 是位移最大的（0.4），L5/L6 反而更小但拖得更久**。这不是笔误，
    /// 而是两级分工 —— 短促大位移给打击，长而小的给持续轰鸣。照抄，别"顺手统一"。
    ///
    /// 时间推进由 `LockOnCamera` 每帧调 `Advance`：不在自己 `Update` 里跑，
    /// 是为了保证"先衰减、后取样、再摆相机"的顺序固定，不受脚本执行顺序影响（C1 同理，表现层也要确定）。
    /// </summary>
    [AddComponentMenu("DSH/Camera Shake")]
    public sealed class CameraShake : MonoBehaviour
    {
        [SerializeField, Min(0f), Tooltip("全局强度倍率：0 = 关，1 = 本家原值")]
        private float scale = 1f;

        private float _duration;
        private float _remaining;
        private float _size;
        private float _zSize;
        private float _seed = 3.7f;

        /// <summary>相机本地空间的位移（right, up, forward 三个方向）。</summary>
        public Vector3 LocalOffset { get; private set; }

        /// <summary>震动叠加的滚转角（度）：本家只给了位移，滚转是我方附加，默认 0 度不吃。</summary>
        public float RollDegrees { get; private set; }

        public bool IsPlaying => _remaining > 0f;

        /// <summary>按本家档位触发（1..6）。</summary>
        public void Play(int level)
        {
            CameraShakeSpec spec = CameraFeel.ShakeSpec(level);
            Play(spec);
        }

        /// <summary>
        /// 触发一条震动。**不打断更强的**：新震动的强度低于当前剩余强度时忽略，
        /// 否则小震动会把一记重击的反馈冲掉（本家没写规则，这是防呆）。
        /// </summary>
        public void Play(CameraShakeSpec spec)
        {
            if (spec.IsEmpty) return;

            float incoming = spec.Size * Mathf.Max(0f, scale);
            float current = CurrentStrength();
            if (incoming < current) return;

            _duration = spec.Duration;
            _remaining = spec.Duration;
            _size = spec.Size * Mathf.Max(0f, scale);
            _zSize = spec.ZSize * Mathf.Max(0f, scale);
            _seed = Random.value * 100f;
            Sample(0f);
        }

        /// <summary>立即停止（换锁/切场景时用）。</summary>
        public void Stop()
        {
            _remaining = 0f;
            _duration = 0f;
            LocalOffset = Vector3.zero;
            RollDegrees = 0f;
        }

        /// <summary>由 `LockOnCamera` 每帧驱动。</summary>
        public void Advance(float deltaSeconds)
        {
            if (_remaining <= 0f)
            {
                LocalOffset = Vector3.zero;
                RollDegrees = 0f;
                return;
            }

            _remaining -= Mathf.Max(0f, deltaSeconds);
            if (_remaining <= 0f)
            {
                Stop();
                return;
            }

            Sample(_duration - _remaining);
        }

        private float CurrentStrength()
        {
            if (_remaining <= 0f) return 0f;
            return _size * CameraFeel.ShakeFalloff(_duration - _remaining, _duration);
        }

        /// <summary>
        /// 噪声采样：三轴各用一条 Perlin（相位错开），乘本家给的最大位移与衰减权重。
        /// 本家没给曲线，衰减用 (1−t)²（见 `CameraFeel.ShakeFalloff` 的推定说明）。
        /// </summary>
        private void Sample(float elapsed)
        {
            float weight = CameraFeel.ShakeFalloff(elapsed, Mathf.Max(0.0001f, _duration));
            float s = _size * weight;
            float z = _zSize * weight;

            float t = elapsed * 24f; // 采样频率：约 24 次/秒的抖动，太低像漂移，太高像噪点

            LocalOffset = new Vector3(
                (Mathf.PerlinNoise(_seed, t) - 0.5f) * 2f * s,
                (Mathf.PerlinNoise(_seed + 17.3f, t) - 0.5f) * 2f * s,
                (Mathf.PerlinNoise(_seed + 41.7f, t) - 0.5f) * 2f * z);

            RollDegrees = (Mathf.PerlinNoise(_seed + 71.1f, t) - 0.5f) * 2f * s * 12f;
        }
    }
}
