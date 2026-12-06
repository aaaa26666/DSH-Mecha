namespace DSH.Simulation
{
    /// <summary>
    /// 输入边沿量化：把设备的"当前按住什么"变成 InputFrame（按住 / 本次按下 / 本次松开）。
    ///
    /// 为什么单独抽出来：边沿计算错了会表现成"按一下没反应"或"按住变成连发"，
    /// 而且它是纯逻辑，应该能被断言（`Q25` 双层测试）。设备 API 留在 InputLayer。
    ///
    /// 一条硬规矩：**Pressed 只在真正按下的那一帧为真**。
    /// 早先的实现为了"两键同按不被吃掉"写成 `pressed |= 上一帧按下 & 本帧按住`，
    /// 结果是按住 Boost 时每帧都算按下 → BD 每帧重新起手、气槽瞬间扣光、冲不动。
    /// 两键同按本来就不会互相吃：真边沿只看本键自己的 0→1。
    ///
    /// 组合键（觉醒）也用"边沿"：组合成立的那一帧补一枚 Awaken，按住不重复触发。
    /// </summary>
    public sealed class InputEdgeQuantizer
    {
        private InputButtons _previousHeld;
        private bool _previousCombo;

        /// <summary>
        /// 组装一帧输入。
        /// </summary>
        /// <param name="tick">逻辑帧号（只填进 InputFrame，不参与判断）</param>
        /// <param name="held">本帧按住的按键（组合键不要预先并进去）</param>
        /// <param name="comboPressed">组合键是否本帧成立（如觉醒 L3+R3 / Shift+Ctrl）</param>
        public InputFrame Build(int tick, InputButtons held, bool comboPressed, sbyte moveX, sbyte moveY)
        {
            if (comboPressed && !_previousCombo) held |= InputButtons.Awaken;

            InputButtons pressed = held & ~_previousHeld;
            InputButtons released = ~held & _previousHeld;

            _previousHeld = held;
            _previousCombo = comboPressed;

            return new InputFrame(tick, held, pressed, released, moveX, moveY);
        }

        public void Reset()
        {
            _previousHeld = InputButtons.None;
            _previousCombo = false;
        }
    }
}
