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

        public bool HasPending => _pendingAtTick >= 0;
    }
}
