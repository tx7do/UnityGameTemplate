using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// TMP 动态字体资产防脏：Play 时动态字体按需生成字形、改材质参数，把
    /// "Assets/TextMesh Pro/Resources" 下的字体/精灵资产标脏；之后任何一次
    /// SaveAssets（打包、别的工具触发）都会把运行时字形写进版本库——
    /// 模板里的 NotoSansSC SDF.asset 常驻 modified 就是这么来的。
    ///
    /// 退出 Play 时把「Play 期间被弄脏」的这些资产从磁盘重载（等于撤销）。
    /// 编辑器里手动改字体设置不受影响（那不是 Play 期间）。
    /// </summary>
    [InitializeOnLoad]
    internal static class TmpFontAssetGuard
    {
        private const string ResourcesRoot = "Assets/TextMesh Pro/Resources";
        private const string RevertKey = "HotUpdate.TmpGuard.PendingRevert";

        static TmpFontAssetGuard()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.ExitingPlayMode:
                    // 记到 SessionState：退出 Play 的过程里资产还会继续被改，等回到编辑模式再处理
                    SessionState.SetBool(RevertKey, true);
                    break;

                case PlayModeStateChange.EnteredEditMode:
                    if (!SessionState.GetBool(RevertKey, false))
                    {
                        return;
                    }

                    SessionState.SetBool(RevertKey, false);
                    EditorApplication.delayCall += RevertDirtyTmpAssets;
                    break;
            }
        }

        private static void RevertDirtyTmpAssets()
        {
            if (!AssetDatabase.IsValidFolder(ResourcesRoot))
            {
                return;
            }

            try
            {
                var reverted = 0;
                var guids = AssetDatabase.FindAssets("t:TMP_FontAsset t:TMP_SpriteAsset", new[] { ResourcesRoot });
                foreach (var guid in guids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                    if (asset != null && EditorUtility.IsDirty(asset))
                    {
                        AssetDatabase.ForceReserializeAssets(new[] { path });
                        reverted++;
                    }
                }

                if (reverted > 0)
                {
                    Debug.Log($"[TmpGuard] 已撤销 Play 期间对 {reverted} 个 TMP 字体/精灵资产的运行时改动（防止字形数据进版本库）");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TmpGuard] 撤销 TMP 资产失败（不影响功能）: {e.Message}");
            }
        }
    }
}
