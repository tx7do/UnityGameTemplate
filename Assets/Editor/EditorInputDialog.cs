using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>简单的单行输入弹窗（编辑器工具用，取消防空）。</summary>
    public class EditorInputDialog : EditorWindow
    {
        private string _title;
        private string _label;
        private string _value;
        private bool _confirmed;

        /// <summary>弹出输入框并阻塞到用户确认或取消；取消返回空串。</summary>
        public static string Show(string title, string label, string defaultValue)
        {
            var window = CreateInstance<EditorInputDialog>();
            window._title = title;
            window._label = label;
            window._value = defaultValue;
            window.titleContent = new GUIContent(title);
            window.position = new Rect(
                Screen.currentResolution.width / 2f - 200f,
                Screen.currentResolution.height / 2f - 60f,
                400f, 120f);
            window.ShowModalUtility();
            return window._confirmed ? window._value : string.Empty;
        }

        private void OnGUI()
        {
            GUILayout.Space(10f);
            GUILayout.Label(_label);
            GUI.SetNextControlName("Input");
            _value = GUILayout.TextField(_value ?? string.Empty);
            GUI.FocusControl("Input");

            GUILayout.Space(10f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("确定", GUILayout.Height(28f)))
                {
                    _confirmed = true;
                    Close();
                }

                if (GUILayout.Button("取消", GUILayout.Height(28f)))
                {
                    Close();
                }
            }
        }
    }

    internal static class EditorScenes
    {
        /// <summary>有未保存改动时先询问，再打开场景。</summary>
        public static void OpenSceneSafe(string path)
        {
            if (UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path);
            }
        }
    }
}
