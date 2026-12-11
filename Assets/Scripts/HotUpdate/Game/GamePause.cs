using UnityEngine;

namespace HotUpdate.Game
{
    /// <summary>
    /// 暂停/继续（切后台自动暂停，回前台不会自动恢复，避免玩家回来就被打死）。
    /// 暂停期间 Time.timeScale = 0，依赖 deltaTime 的逻辑自动停下。
    /// </summary>
    public static class GamePause
    {
        public static bool IsPaused { get; private set; }

        public static void Pause()
        {
            if (IsPaused)
            {
                return;
            }

            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true;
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
