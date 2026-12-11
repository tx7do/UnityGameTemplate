using UnityEngine;

namespace HotUpdateDemo
{
    /// <summary>
    /// 示例热更组件：挂在 DemoCube 预制体上。
    /// 由热更程序集提供，随 Addressables 资源一起远程加载，
    /// 验证「代码热更 + 资源热更」协同工作。
    /// </summary>
    public class DemoCubeController : MonoBehaviour
    {
        [Header("旋转参数")]
        [Tooltip("每秒旋转角度")]
        public float rotateSpeed = 60f;

        [Tooltip("上下浮动幅度")]
        public float floatAmplitude = 0.5f;

        [Tooltip("上下浮动速度")]
        public float floatSpeed = 2f;

        private Vector3 _startPos;

        private void Start()
        {
            _startPos = transform.position;
            Debug.Log($"[DemoCube] 热更组件启动 @ {name}，旋转速度={rotateSpeed}°/s");

            var renderer = GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material.color = new Color(1f, 0.4f, 0f); // 橙色：标识远程热更的实例
            }
        }

        private void Update()
        {
            transform.Rotate(Vector3.up, rotateSpeed * Time.deltaTime);

            var yOffset = Mathf.Sin(Time.time * floatSpeed) * floatAmplitude;
            transform.position = _startPos + new Vector3(0f, yOffset, 0f);

            // 演示：热更代码通过 Common 契约请求返回大厅（矩阵形态下回到游戏列表）
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Debug.Log("[DemoCube] 按下 Esc，请求返回大厅");
                Common.GameModule.GameRuntime.RequestReturnToHall();
            }
        }
    }
}
