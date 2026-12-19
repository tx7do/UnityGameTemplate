using System;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 暂停/继续（切后台自动暂停，回前台不会自动恢复，避免玩家回来就被打死）。
    /// 暂停期间 Time.timeScale = 0，依赖 deltaTime 的逻辑自动停下。
    ///
    /// 状态变化会广播 <see cref="Paused"/> / <see cref="Resumed"/>：
    /// 系统菜单据此在自动暂停时弹出，给玩家一个「继续」的入口。
    /// </summary>
    public static class GamePause
    {
        public static bool IsPaused { get; private set; }

        /// <summary>从「未暂停」变成「暂停」时广播。</summary>
        public static event Action Paused;

        /// <summary>从「暂停」变成「未暂停」时广播。</summary>
        public static event Action Resumed;

        public static void Pause()
        {
            if (IsPaused)
            {
                return;
            }

            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            Paused?.Invoke();
        }

        public static void Resume()
        {
            if (!IsPaused)
            {
                return;
            }

            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Resumed?.Invoke();
        }

        public static void Toggle()
        {
            if (IsPaused)
            {
                Resume();
            }
            else
            {
                Pause();
            }
        }
    }
}
