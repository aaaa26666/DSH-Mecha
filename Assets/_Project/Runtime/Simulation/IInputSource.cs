namespace DSH.Simulation
{
    /// <summary>
    /// 输入源接口。放在模拟层（纯 C#），所以表现层驱动只依赖这个接口，
    /// 不需要引用 DSH.InputLayer，也就不会把"设备 / Input System"渗进表现层。
    /// 实现在 DSH.InputLayer.InputSampler（`GetComponent&lt;IInputSource&gt;()` 拿得到）。
    /// </summary>
    public interface IInputSource
    {
        /// <summary>取一帧输入。tick 是该逻辑帧的帧号，仅用于填 InputFrame.Tick。</summary>
        InputFrame Sample(int tick);
    }

    /// <summary>空输入源：没有接设备时用（回放、AI、无人测试）。</summary>
    public sealed class NullInputSource : IInputSource
    {
        public InputFrame Sample(int tick) => InputFrame.Empty(tick);
    }
}
