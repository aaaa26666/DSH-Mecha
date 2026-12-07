using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.InputLayer
{
    /// <summary>
    /// 输入层：把设备状态压成 InputFrame（整数轴向 + 按键位掩码）。
    ///
    /// 职责边界：
    ///   - 模拟层永远拿不到摇杆模拟量，死区与量化在这里做完。
    ///   - **边沿（Pressed / Released）由 DSH.Simulation.InputEdgeQuantizer 算**，这里不自己实现 ——
    ///     设备读数与边沿规则分开，边沿才能被单测锁住（`Q25`）。
    ///   - 键位是占位绑定（手柄为主、键鼠兜底）。最终以 `S3` 为准；`G2-12` 验收时要对着 S3 逐条比对。
    /// </summary>
    [AddComponentMenu("DSH/Input Sampler")]
    public sealed class InputSampler : MonoBehaviour, IInputSource
    {
        [SerializeField, Range(0f, 0.9f), Tooltip("摇杆死区：低于此值视为 0")]
        private float deadZone = 0.35f;

        private readonly InputEdgeQuantizer _edges = new InputEdgeQuantizer();

        public InputFrame Sample(int tick)
        {
            InputButtons held = InputButtons.None;
            sbyte moveX = 0;
            sbyte moveY = 0;
            bool awakenCombo = false;

            Gamepad pad = Gamepad.current;
            Keyboard kb = Keyboard.current;

            if (pad != null)
            {
                if (pad.buttonWest.isPressed) held |= InputButtons.Shoot;   // □ / X
                if (pad.buttonNorth.isPressed) held |= InputButtons.Melee;  // △ / Y
                if (pad.buttonSouth.isPressed) held |= InputButtons.Jump;   // × / A
                if (pad.rightShoulder.isPressed || pad.rightTrigger.isPressed) held |= InputButtons.Boost;
                if (pad.leftShoulder.isPressed || pad.leftTrigger.isPressed) held |= InputButtons.Guard;
                if (pad.buttonEast.isPressed) held |= InputButtons.LockSwitch;
                awakenCombo = pad.leftStickButton.isPressed && pad.rightStickButton.isPressed;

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
            if (kb != null)
            {
                // 键鼠兜底：WASD 移动 + J 射 / K 格斗 / Space 跳 / L Boost / U 防 / Shift+Ctrl 觉醒
                if (kb.jKey.isPressed) held |= InputButtons.Shoot;
                if (kb.kKey.isPressed) held |= InputButtons.Melee;
                if (kb.spaceKey.isPressed) held |= InputButtons.Jump;
                if (kb.lKey.isPressed) held |= InputButtons.Boost;
                if (kb.uKey.isPressed) held |= InputButtons.Guard;
                if (kb.tabKey.isPressed) held |= InputButtons.LockSwitch;
                awakenCombo |= kb.leftShiftKey.isPressed && kb.leftCtrlKey.isPressed;

                if (moveX == 0 && moveY == 0)
                {
                    if (kb.aKey.isPressed) moveX = -1;
                    else if (kb.dKey.isPressed) moveX = 1;
                    if (kb.sKey.isPressed) moveY = -1;
                    else if (kb.wKey.isPressed) moveY = 1;
                }
            }

            return _edges.Build(tick, held, awakenCombo, moveX, moveY);
        }

        private sbyte Quantize(float v)
        {
            if (v > deadZone) return 1;
            if (v < -deadZone) return -1;
            return 0;
        }
    }
}
