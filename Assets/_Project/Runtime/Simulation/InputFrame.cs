using System;

namespace DSH.Simulation
{
    [Flags]
    public enum InputButtons
    {
        None = 0,
        Shoot = 1 << 0,
        Melee = 1 << 1,
        Boost = 1 << 2,
        Guard = 1 << 3,
        LockSwitch = 1 << 4,
        Awaken = 1 << 5,

        /// <summary>
        /// 跳跃（阶段 2 补入）。S3 操作规格表里原本没有单列跳跃键，而 Jump 是状态机的必要输入，
        /// 因此在这里补一枚并按占位绑定接线；最终键位以 S3 为准（G2-12 要对着 S3 验收）。
        /// 缺口记入 docs/PROCESS.md §8（Q31）。
        /// </summary>
        Jump = 1 << 6,
    }

    /// <summary>
    /// 一帧的输入快照。模拟层只认这个结构，不认任何设备 API。
    /// 轴向用 sbyte（-1/0/1），不是模拟量 —— 摇杆死区与量化在输入层做掉。
    /// </summary>
    public readonly struct InputFrame
    {
        public readonly int Tick;
        public readonly InputButtons Held;
        public readonly InputButtons Pressed;
        public readonly InputButtons Released;
        public readonly sbyte MoveX;
        public readonly sbyte MoveY;

        public InputFrame(int tick, InputButtons held, InputButtons pressed, InputButtons released, sbyte moveX, sbyte moveY)
        {
            Tick = tick;
            Held = held;
            Pressed = pressed;
            Released = released;
            MoveX = moveX;
            MoveY = moveY;
        }

        public static InputFrame Empty(int tick) => new InputFrame(tick, InputButtons.None, InputButtons.None, InputButtons.None, 0, 0);

        public bool Has(InputButtons b) => (Held & b) != 0;
        public bool WasPressed(InputButtons b) => (Pressed & b) != 0;
        public bool WasReleased(InputButtons b) => (Released & b) != 0;

        public Vec2 MoveVector => new Vec2(MoveX, MoveY);

        /// <summary>方向是否为空（用于双击方向判定 Step）。</summary>
        public bool HasDirection => MoveX != 0 || MoveY != 0;

        public override string ToString() =>
            "t=" + Tick + " held=" + Held + " pressed=" + Pressed + " move=(" + MoveX + "," + MoveY + ")";
    }

    /// <summary>
    /// 输入缓冲（先行入力）：硬直里按下的指令不丢，硬直结束立刻补发，超窗口过期。
    /// 窗口数值属手感参数，由 S5 决定，不放死在这里。
    /// </summary>
    public sealed class InputBuffer
    {
        private readonly int _windowFrames;
        private InputButtons _pendingButtons;
        private sbyte _pendingMoveX;
        private sbyte _pendingMoveY;
        private int _pendingAtTick = -1;

        public InputBuffer(int windowFrames)
        {
            _windowFrames = windowFrames < 1 ? 1 : windowFrames;
        }

        public int WindowFrames => _windowFrames;

        /// <summary>记录一次按下。同帧多次按下取并集，方向取最后一次。</summary>
        public void Push(InputFrame f, int nowTick)
        {
            _pendingButtons |= f.Pressed;
            if (f.HasDirection)
            {
                _pendingMoveX = f.MoveX;
                _pendingMoveY = f.MoveY;
            }
            _pendingAtTick = nowTick;
        }

        /// <summary>取出未过期的缓冲指令；过期返回 false 并清空。</summary>
        public bool TryConsume(int nowTick, out InputButtons buttons, out sbyte moveX, out sbyte moveY)
        {
            buttons = InputButtons.None;
            moveX = 0;
            moveY = 0;
            if (_pendingAtTick < 0) return false;

            int age = nowTick - _pendingAtTick;
            bool expired = age > _windowFrames;
            buttons = _pendingButtons;
            moveX = _pendingMoveX;
            moveY = _pendingMoveY;

            Clear();
            return !expired;
        }

        public void Clear()
        {
            _pendingButtons = InputButtons.None;
            _pendingMoveX = 0;
            _pendingMoveY = 0;
            _pendingAtTick = -1;
        }

        /// <summary>
        /// 把未消费指令的时间戳推到 nowTick —— 即"这一刻不计时"。
        ///
        /// 用途（`S3`）：**受控硬直期输入不计时**。着地硬直有 26F / 28F / 42F，比缓冲窗口 8F 长，
        /// 不冻结的话硬直里按的键会在硬直结束前就过期，手感上等于"按了没用"。
        /// 冻结只在硬直期发生；硬直一结束就恢复正常计时，所以不会出现"三秒前按的键还算数"。
        ///
        /// 无下界的版本会把**硬直开始之前**按下的指令一起续命，调用方请用带 `notBeforeTick` 的重载。
        /// </summary>
        public void Retouch(int nowTick) => Retouch(nowTick, int.MinValue);

        /// <summary>
        /// 带下界的冻结：**只冻结 `notBeforeTick` 之后按下的指令**，更早的那条保持原时间戳、照常过期。
        ///
        /// 为什么必须有下界（`PROCESS.md` §10 v2.4）：着地硬直期每帧都在 Retouch。若把硬直**开始之前**按的键
        /// 一起刷新时间戳，那条指令就绕过了 8F 窗口活到硬直结束 —— 现象是
        /// **空中连点两下跳跃，落地硬直一结束又自己跳一下**（第二次按下发生在空中，
        /// 本来早就该过期，却被着地硬直一路续命到能行动的那一帧）。
        /// 下界取"进入 Land 的那一帧"，语义回到 `S3` 的原意：**硬直期间按的键不计时**，
        /// 而不是"硬直开始前按的键复活"。
        /// </summary>
        public void Retouch(int nowTick, int notBeforeTick)
        {
            if (_pendingAtTick >= 0 && _pendingAtTick >= notBeforeTick) _pendingAtTick = nowTick;
        }

        public bool HasPending => _pendingAtTick >= 0;

        /// <summary>未消费指令的入缓冲时间戳（-1 = 无）。冻结时要靠它判断"这条指令是不是本次硬直里按的"。</summary>
        public int PendingAtTick => _pendingAtTick;
    }
}
