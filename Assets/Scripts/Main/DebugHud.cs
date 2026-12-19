using Main.Bootstrap;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Main
{
    /// <summary>
    /// 调试 HUD（真机排错用）：右上角显示 FPS / 帧耗时 / 托管堆 / 已分配内存 /
    /// 当前清单版本 / 当前游戏版本。默认关闭，三种方式打开：
    /// - Player 命令行加 <c>--debug-hud</c>
    /// - 菜单 Game/调试/显示调试 HUD（编辑器 Play 时生效）
    /// - 代码里 <c>DebugHud.Attach(transform)</c>
    /// 和 ConsoleToScreen（左上角的屏幕日志）不冲突：HUD 固定在右上角。
    /// 发布版里内存统计拿不到（返回 0），那几行会自动隐藏。
    /// </summary>
    public class DebugHud : MonoBehaviour
    {
        private const string ArgName = "--debug-hud";
        private const string EditorPrefKey = "HotUpdate.DebugHud";

        private int _frames;
        private float _accumulated;
        private float _fps;
        private float _frameMs;
        private string _registryVersion = "-";
        private string _gameVersion = "-";

        /// <summary>当前进程是否请求了 HUD（命令行参数，或编辑器里的菜单开关）。</summary>
        public static bool Requested
        {
            get
            {
                foreach (var arg in System.Environment.GetCommandLineArgs())
                {
                    if (string.Equals(arg, ArgName, System.StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
#if UNITY_EDITOR
                return SessionState.GetBool(EditorPrefKey, false);
#else
                return false;
#endif
            }
        }

        /// <summary>请求了就挂一个（幂等）。</summary>
        public static DebugHud AttachIfEnabled(Transform parent)
        {
            if (!Requested)
            {
                return null;
            }

            var existing = FindFirstObjectByType<DebugHud>();
            if (existing != null)
            {
                return existing;
            }

            return Attach(parent);
        }

        /// <summary>无条件挂一个（幂等）。</summary>
        public static DebugHud Attach(Transform parent)
        {
            var go = new GameObject("[DebugHud]");
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            return go.AddComponent<DebugHud>();
        }

#if UNITY_EDITOR
        /// <summary>编辑器菜单用：切换「Play 时显示 HUD」，立即对正在运行的 Play 生效。</summary>
        public static void SetEditorEnabled(bool enabled)
        {
            SessionState.SetBool(EditorPrefKey, enabled);
            if (!Application.isPlaying)
            {
                return;
            }

            var existing = FindFirstObjectByType<DebugHud>();
            if (enabled && existing == null)
            {
                Attach(null);
            }
            else if (!enabled && existing != null)
            {
                Destroy(existing.gameObject);
            }
        }

        public static bool EditorEnabled => SessionState.GetBool(EditorPrefKey, false);
#endif

        private void Update()
        {
            _frames++;
            _accumulated += Time.unscaledDeltaTime;
            if (_accumulated >= 0.5f)
            {
                _fps = _frames / _accumulated;
                _frameMs = _accumulated * 1000f / _frames;
                _frames = 0;
                _accumulated = 0f;
                _registryVersion = string.IsNullOrEmpty(GameBootstrap.RegistryVersion)
                    ? "-"
                    : GameBootstrap.RegistryVersion;
                _gameVersion = string.IsNullOrEmpty(GameBootstrap.CurrentGameVersion)
                    ? "-"
                    : GameBootstrap.CurrentGameVersion;
            }
        }

        private void OnGUI()
        {
            var allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            var reserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            var managed = System.GC.GetTotalMemory(false);

            var text = $"FPS {_fps:0}   {_frameMs:0.0} ms\n" +
                       $"Managed {managed / (1024 * 1024)} MB";
            if (allocated > 0)
            {
                text += $"   Alloc {allocated / (1024 * 1024)} MB   Reserved {reserved / (1024 * 1024)} MB";
            }

            text += $"\n清单 {_registryVersion}   游戏 {_gameVersion}";

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    alignment = TextAnchor.UpperRight,
                    normal = { textColor = Color.green },
                };
            }

            const float width = 460f;
            const float height = 70f;
            GUI.Label(new Rect(Screen.width - width, 8f, width - 8f, height), text, _style);
        }

        private GUIStyle _style;
    }
}
