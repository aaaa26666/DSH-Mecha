using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.InputLayer
{
    /// <summary>
    /// 输入层：把设备状态压成 InputFrame（整数轴向 + 按键位掩码）。
    ///
    /// 约定：
    ///   - 模拟层永远拿不到摇杆模拟量，死区与量化在这里做完。
    ///   - Pressed / Released 由与上一帧位掩码做差得到，模拟层不需要自己判断边沿。
    ///   - 键位映射是占位实现，最终以 S3 操作规格表为准（手柄为主、键鼠兜底）。
    /// </summary>
    [AddComponentMenu("DSH/Input Sampler")]
    public sealed class InputSampler : MonoBehaviour
    {
        [SerializeField, Range(0f, 0.9f), Tooltip("摇杆死区：低于此值视为 0")]
        private float deadZone = 0.35f;

        private InputButtons _previousHeld = InputButtons.None;
        private InputButtons _previousPressed = InputButtons.None;

        public InputFrame Sample(int tick)
        {
            InputButtons held = InputButtons.None;
            sbyte moveX = 0;
            sbyte moveY = 0;

            Gamepad pad = Gamepad.current;
            Keyboard kb = Keyboard.current;

            if (pad != null)
            {
                if (pad.buttonWest.isPressed) held |= InputButtons.Shoot;
                if (pad.buttonNorth.isPressed) held |= InputButtons.Melee;
                if (pad.rightShoulder.isPressed || pad.rightTrigger.isPressed) held |= InputButtons.Boost;
                if (pad.leftShoulder.isPressed || pad.leftTrigger.isPressed) held |= InputButtons.Guard;
                if (pad.buttonEast.isPressed) held |= InputButtons.LockSwitch;
                if (pad.leftStickButton.isPressed && pad.rightStickButton.isPressed) held |= InputButtons.Awaken;

                Vector2 stick = pad.leftStick.ReadValue();
                moveX = Quantize(stick.x);
                moveY = Quantize(stick.y);

                if (moveX == 0 && moveY == 0)
                {
                    if (pad.dpad.left.isPressed) moveX = -1;
                    else if (pad.dpad.right.isPressed) moveX = 1;
                    if (pad.dpad.down.isPressed) moveY = -1;
                    else if (pad.dpad.up.isPressed) moveY = 1;
                }
            }
            else if (kb != null)
            {
                // 键鼠兜底：WASD + JKLU
                if (kb.jKey.isPressed) held |= InputButtons.Shoot;
                if (kb.kKey.isPressed) held |= InputButtons.Melee;
                if (kb.lKey.isPressed) held |= InputButtons.Boost;
                if (kb.uKey.isPressed) held |= InputButtons.Guard;
                if (kb.tabKey.isPressed) held |= InputButtons.LockSwitch;
                if (kb.leftShiftKey.isPressed && kb.spaceKey.isPressed) held |= InputButtons.Awaken;

                if (kb.aKey.isPressed) moveX = -1;
                else if (kb.dKey.isPressed) moveX = 1;
                if (kb.sKey.isPressed) moveY = -1;
                else if (kb.wKey.isPressed) moveY = 1;
            }

            InputButtons pressed = held & ~_previousHeld;
            // 上一帧按下、这一帧松开的组合也算按下（避免两键同按被吃掉）
            pressed |= _previousPressed & held;
            InputButtons released = ~held & _previousHeld;

            _previousHeld = held;
            _previousPressed = pressed;

            return new InputFrame(tick, held, pressed, released, moveX, moveY);
        }

        private sbyte Quantize(float v)
        {
            if (v > deadZone) return 1;
            if (v < -deadZone) return -1;
            return 0;
        }
    }
}
