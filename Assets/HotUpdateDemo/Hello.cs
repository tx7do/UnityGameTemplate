using UnityEngine;

namespace HotUpdateDemo
{
    /// <summary>
    /// 示例入口：验证「代码热更 + 资源热更」闭环能跑通。
    ///
    /// 你的正式游戏用 HotUpdate.Game.GameMain，示例游戏在 games.json 里单列一条 demo 记录，
    /// 确认整条链路正常后可以把它从清单里删掉（或保留当参考）。
    /// </summary>
    public class Hello
    {
        public static void Run()
        {
            Debug.Log("Hello, World");
        }

        /// <summary>
        /// 退出方法（games.json 的 exitMethod，缺省按 "Exit" 约定查找）。
        /// 返回大厅时由容器调用，用于释放游戏自己的运行期资源。
        /// </summary>
        public static void Exit()
        {
            Debug.Log("[Hello] 游戏退出，释放资源（示例）");
        }
    }
}
