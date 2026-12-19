using System.Collections;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace HotUpdate.Home
{
    /// <summary>
    /// 入口场景里的启动探针：实例化热更预制体，验证「代码热更 + 资源热更」闭环。
    ///
    /// 资源走 <see cref="ResLoader.Shared"/>，游戏退出时句柄会统一释放
    /// （以前直接调 Addressables，句柄从不释放）。
    /// 场景本身由容器加载，这里只负责加载场景内容。换成自己的玩法后，
    /// 把这段 Start 换成真正的场景初始化（或整个删掉）。
    /// </summary>
    public class SceneProbe : MonoBehaviour
    {
        /// <summary>探针预制体的 Addressable 地址。</summary>
        private const string ProbeAddress = "games/main/Scenes/Probe";

        private IEnumerator Start()
        {
            var handle = ResLoader.Shared.InstantiateAsync(ProbeAddress);
            yield return handle;

            if (handle.Status == AsyncOperationStatus.Succeeded)
            {
                handle.Result.transform.position = new Vector3(0f, 0f, 5f);
                Debug.Log("[SceneProbe] 热更预制体实例化成功");
            }
            else
            {
                Debug.LogError($"[SceneProbe] 热更预制体加载失败: {handle.OperationException?.Message}");
            }
        }
    }
}
