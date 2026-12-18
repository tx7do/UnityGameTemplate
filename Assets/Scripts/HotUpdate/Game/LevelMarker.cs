using UnityEngine;

namespace HotUpdate.Game
{
    /// <summary>
    /// 关卡场景里的标记组件：声明关卡名与主题色，由 LevelView 读取。
    /// 新建关卡场景时把它挂在场景根对象上即可。
    /// </summary>
    public class LevelMarker : MonoBehaviour
    {
        [Tooltip("关卡显示名")]
        public string levelName = "关卡";

        [Tooltip("关卡主题色（UI 高亮用）")]
        public Color accent = new Color(0.25f, 0.75f, 1f, 1f);
    }
}
