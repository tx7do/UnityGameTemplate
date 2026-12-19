using System;
using System.Reflection;
using UnityEngine;

namespace Common.Utilities
{
    /// <summary>
    /// 「返回键」判定：PC 的 Esc、Android 的返回键（在旧输入系统里就是 Escape）、
    /// 手柄的 B 键。新输入系统下用反射取值，Common 程序集不必硬依赖 Unity.InputSystem。
    /// </summary>
    public static class BackKey
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        private const string InputSystemAssembly = "Unity.InputSystem";

        private static bool _probed;
        private static PropertyInfo _keyboardCurrent;
        private static PropertyInfo _gamepadCurrent;
        private static PropertyInfo _escapeKey;
        private static PropertyInfo _buttonEast;
        private static PropertyInfo _wasPressedThisFrame;

        /// <summary>本帧是否按下了返回键。</summary>
        public static bool PressedThisFrame()
        {
            if (!_probed)
            {
                Probe();
            }

            var keyboard = _keyboardCurrent?.GetValue(null);
            if (IsPressed(_escapeKey, keyboard))
            {
                return true;
            }

            var gamepad = _gamepadCurrent?.GetValue(null);
            return IsPressed(_buttonEast, gamepad);
        }

        private static bool IsPressed(PropertyInfo controlProperty, object device)
        {
            if (device == null || controlProperty == null || _wasPressedThisFrame == null)
            {
                return false;
            }

            var control = controlProperty.GetValue(device);
            return control != null && (bool)_wasPressedThisFrame.GetValue(control);
        }

        private static void Probe()
        {
            _probed = true;
            var flags = BindingFlags.Public | BindingFlags.Instance;
            var keyboard = Type.GetType("UnityEngine.InputSystem.Keyboard, " + InputSystemAssembly);
            var gamepad = Type.GetType("UnityEngine.InputSystem.Gamepad, " + InputSystemAssembly);
            var control = Type.GetType("UnityEngine.InputSystem.InputControl, " + InputSystemAssembly);
            if (keyboard == null || gamepad == null || control == null)
            {
                return;
            }

            _keyboardCurrent = keyboard.GetProperty("current", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            _gamepadCurrent = gamepad.GetProperty("current", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            _escapeKey = keyboard.GetProperty("escapeKey", flags);
            _buttonEast = gamepad.GetProperty("buttonEast", flags);
            _wasPressedThisFrame = control.GetProperty("wasPressedThisFrame", flags);
        }
#else
        /// <summary>本帧是否按下了返回键。</summary>
        public static bool PressedThisFrame()
        {
            return Input.GetKeyDown(KeyCode.Escape);
        }
#endif
    }
}
