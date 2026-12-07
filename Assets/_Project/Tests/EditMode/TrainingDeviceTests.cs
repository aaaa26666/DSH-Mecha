#if UNITY_EDITOR
using DSH.InputLayer;
using DSH.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DSH.Tests.EditMode
{
    public class TrainingDeviceTests
    {
        [Test]
        public void ConnectedPadMapsCoreActionsAndAllowsKeyboardFallback()
        {
            var oldPad = Gamepad.current;
            var oldKeyboard = Keyboard.current;
            var pad = InputSystem.AddDevice<Gamepad>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var root = new GameObject("Training input test");
            try
            {
                var sampler = root.AddComponent<InputSampler>();
                var state = new GamepadState { leftStick = Vector2.right };
                state = state.WithButton(GamepadButton.West).WithButton(GamepadButton.North)
                    .WithButton(GamepadButton.South).WithButton(GamepadButton.East)
                    .WithButton(GamepadButton.RightShoulder).WithButton(GamepadButton.LeftShoulder)
                    .WithButton(GamepadButton.LeftStick).WithButton(GamepadButton.RightStick);
                InputSystem.QueueStateEvent(pad, state);
                InputSystem.Update();
                var all = InputButtons.Shoot | InputButtons.Melee | InputButtons.Jump | InputButtons.LockSwitch
                    | InputButtons.Boost | InputButtons.Guard | InputButtons.Awaken;
                var first = sampler.Sample(0);
                Assert.AreEqual(all, first.Pressed);
                Assert.AreEqual(1, first.MoveX);
                Assert.AreEqual(InputButtons.None, sampler.Sample(1).Pressed);

                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                sampler.Sample(2);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.J, Key.Tab, Key.LeftShift, Key.LeftCtrl));
                InputSystem.Update();
                var fallback = sampler.Sample(3);
                Assert.AreEqual(InputButtons.Shoot | InputButtons.LockSwitch | InputButtons.Awaken, fallback.Pressed);
                Assert.AreEqual(1, fallback.MoveY);
            }
            finally
            {
                Object.DestroyImmediate(root);
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(pad);
                oldKeyboard?.MakeCurrent();
                oldPad?.MakeCurrent();
            }
        }
    }
}
#endif
