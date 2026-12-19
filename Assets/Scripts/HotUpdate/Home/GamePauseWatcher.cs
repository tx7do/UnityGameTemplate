using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 切后台自动暂停的接线器（可删）：
    /// 挂到常驻对象上，收到「切到后台」时调 <see cref="GamePause.Pause"/>，
    /// 回到前台时**不**自动恢复（避免玩家回来就被打死）——而是由系统菜单
    /// （<see cref="SystemMenu"/>，订阅了 <see cref="GamePause.Paused"/>）弹出来，
    /// 等玩家自己点「继续」。
    ///
    /// 由 <see cref="GameMain.Run"/> 通过 <see cref="Ensure"/> 挂上；游戏退出时随
    /// <see cref="GameScope"/> 一起销毁。不需要切后台自动暂停时删掉本文件并去掉
    /// GameMain 里那一行即可。
    /// </summary>
    public class GamePauseWatcher : MonoBehaviour
    {
        private static GamePauseWatcher _instance;

        /// <summary>确保监听器存在（幂等，挂到 DontDestroyOnLoad 的常驻对象上）。</summary>
        public static void Ensure()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("[GamePauseWatcher]");
            DontDestroyOnLoad(go);
            GameScope.Track(go);
            _instance = go.AddComponent<GamePauseWatcher>();
        }

        /// <summary>销毁监听器（游戏退出时由 GameScope 代劳；这里保留给测试和手动清理）。</summary>
        public static void Destroy()
        {
            if (_instance == null)
            {
                return;
            }

            GameScope.Untrack(_instance.gameObject);
            Destroy(_instance.gameObject);
            _instance = null;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                GamePause.Pause();
            }
        }

        // 编辑器里切出窗口（没最小化）不会触发 OnApplicationPause，用焦点事件补上
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                GamePause.Pause();
            }
        }
    }
}
