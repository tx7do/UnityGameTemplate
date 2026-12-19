using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 冒烟验证用组件：挂在 Addressable 预制体上，证明热更程序集的脚本能被远程资源正确还原。
    ///
    /// 返回大厅统一走系统菜单（Esc / Android 返回键），这里不再处理按键。
    /// 有自己的玩法后可以删掉（连同 HotUpdate.Home.SceneProbe）。
    /// </summary>
    public class SmokeProbe : MonoBehaviour
    {
        private void Start()
        {
            var renderer = GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material.color = new Color(0.25f, 0.75f, 1f);
            }

            Debug.Log($"[SmokeProbe] 热更组件启动 @ {name}");
        }

        private void Update()
        {
            transform.Rotate(Vector3.up, 45f * Time.deltaTime);
        }
    }
}
