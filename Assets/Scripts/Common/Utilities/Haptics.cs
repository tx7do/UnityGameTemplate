using System;
using Common.Settings;
using UnityEngine;

namespace Common.Utilities
{
    /// <summary>
    /// 震动反馈：尊重玩家的「震动」开关。玩法里要震动就调它，不要直接调 Handheld.Vibrate
    /// （那样会绕过设置）。编辑器与桌面端为空操作。
    ///
    /// 实现说明：Unity 6 的引用程序集不再公开 UnityEngine.Handheld，这里反射调用；
    /// 反射不到（平台没有这个 API）就是空操作，不会报错。
    /// </summary>
    public static class Haptics
    {
        /// <summary>开关打开时震动一次（移动端有效）。</summary>
        public static void Vibrate()
        {
            if (!PlayerSettings.Vibration)
            {
                return;
            }

            try
            {
                var handheld = typeof(UnityEngine.Application).Assembly.GetType("UnityEngine.Handheld");
                var vibrate = handheld?.GetMethod("Vibrate",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static);
                vibrate?.Invoke(null, null);
            }
            catch (Exception)
            {
                // 当前平台不支持震动：静默跳过
            }
        }
    }
}
