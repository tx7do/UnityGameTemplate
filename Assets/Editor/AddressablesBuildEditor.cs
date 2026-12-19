using System;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// Addressables 资源打包工具。
    ///
    /// 自动完成以下操作：
    /// 1. 把 Assets/AddressableAssets/Games/&lt;gameId&gt;/ 下的资源批量标记为 Addressable
    ///    （地址 "games/&lt;gameId&gt;/&lt;相对路径&gt;"，label "games/&lt;gameId&gt;"，
    ///      与 games.json 的 scene/label 对应，新增游戏不用改本文件）
    /// 2. 构建 Addressables（New Build → Packed Mode）
    /// 3. 拷贝构建产物到 Python 服务器目录
    ///    ServerData/[BuildTarget] → HybridCLRData/ServerOutput/Addressables/[BuildTarget]
    ///
    /// 菜单：
    /// - HotUpdate/Addressables/2. Build Addressables (一键打包资源)
    /// - HotUpdate/Addressables/3. Mark Assets as Addressable
    /// - HotUpdate/Addressables/4. Clean Build Cache
    /// </summary>
    public static class AddressablesBuildEditor
    {
        private const string MenuRoot = "HotUpdate/Addressables/";

        // ── 资源路径常量 ──────────────────────────────────────────

        /// <summary>非游戏杂项资源（AddressableAssets 其它目录）的兜底 Group。</summary>
        private const string DefaultGroupName = "Default Local Group";

        // ── 服务器输出目录 ────────────────────────────────────────

        /// <summary>Python 服务器输出根目录</summary>
        private static string ServerOutputDir =>
            Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput");

        /// <summary>Addressables 在服务器输出中的子目录</summary>
        private static string ServerAddressablesDir =>
            Path.Combine(ServerOutputDir, "Addressables");

        // ── 菜单项 ────────────────────────────────────────────────

        /// <summary>
        /// 一键打包：标记资源 → 构建 → 拷贝到服务器目录。
        /// </summary>
        [MenuItem(MenuRoot + "2. Build Addressables (一键打包资源)", priority = 10)]
        public static void BuildAddressables()
        {
            try
            {
                Debug.Log("===== 开始 Addressables 资源打包 =====");

                BuildAddressablesCore();

                Debug.Log("===== Addressables 资源打包完成 =====");
                Debug.Log($"服务器目录: {ServerAddressablesDir}");
                EditorUtility.DisplayDialog("打包完成",
                    "Addressables 资源打包完成！\n\n" +
                    "服务器目录:\n" + ServerAddressablesDir + "\n\n" +
                    "运行 python3 tools/serve_hotupdate.py 启动本地服务器", "OK");
            }
            catch (Exception e)
            {
                Debug.LogError($"Addressables 打包失败: {e}");
                EditorUtility.DisplayDialog("打包失败", e.Message, "OK");
            }
        }

        /// <summary>
        /// 资源打包的核心流程（标记 → 构建 → 拷贝），不含弹窗，
        /// 供一键打包（代码 + 资源）复用。
        /// </summary>
        internal static void BuildAddressablesCore()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                throw new InvalidOperationException(
                    "Addressables 未初始化，请先执行菜单 HotUpdate/Addressables/0. Setup Addressables Settings");
            }

            Debug.Log("[1/3] 标记 Addressable 资源");
            MarkAssetsAsAddressable(settings);

            // 构建前清空平台输出目录：Addressables 不会自动删旧 bundle，
            // 不清的话上一次构建（可能是旧分组、旧内容）的文件会混进产物一起拷给服务器
            Debug.Log("[1.5/3] 清空上次构建输出");
            CleanPlatformOutput();

            Debug.Log("[2/3] 构建 Addressables");
            BuildAddressablesInternal(settings);

            Debug.Log("[3/3] 拷贝构建产物到服务器目录");
            CopyBuildOutputToServer();

            AssetDatabase.Refresh();
        }

        /// <summary>清空 ServerData/[BuildTarget]（构建输出，可随时重建）。</summary>
        private static void CleanPlatformOutput()
        {
            var buildTargetDirName = EditorUserBuildSettings.activeBuildTarget.ToString();
            var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "ServerData", buildTargetDirName);
            if (Directory.Exists(outputDir))
            {
                Directory.Delete(outputDir, true);
                Debug.Log($"已清空构建输出: {outputDir}");
            }
        }

        /// <summary>
        /// 按目录约定把各游戏资源标记为 Addressable。
        /// </summary>
        [MenuItem(MenuRoot + "3. Mark Assets as Addressable", priority = 11)]
        public static void MarkAssetsMenuItem()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                EditorUtility.DisplayDialog("错误",
                    "Addressables 未初始化，请先执行 Setup。", "OK");
                return;
            }

            MarkAssetsAsAddressable(settings);
            EditorUtility.DisplayDialog("完成", "资源已标记为 Addressable", "OK");
        }

        /// <summary>
        /// 清理构建缓存（解决增量构建问题）。
        /// </summary>
        [MenuItem(MenuRoot + "4. Clean Build Cache", priority = 12)]
        public static void CleanBuildCache()
        {
            try
            {
                AddressableAssetSettings.CleanPlayerContent(
                    AddressableAssetSettingsDefaultObject.Settings.ActivePlayerDataBuilder);
                Debug.Log("构建缓存已清理");
            }
            catch (Exception e)
            {
                Debug.LogError($"清理失败: {e}");
            }
        }

        // ── 内部方法 ──────────────────────────────────────────────

        /// <summary>
        /// 标记资源为 Addressable。
        /// </summary>
        private static void MarkAssetsAsAddressable(AddressableAssetSettings settings)
        {
            var group = settings.FindGroup(DefaultGroupName);
            if (group == null)
            {
                group = settings.CreateGroup(DefaultGroupName, false, false, true, null);
            }

            // 按目录约定批量打 label（地址 = 相对 Games/ 的路径去掉扩展名，label = games/<目录名>）
            MarkGameAssetsByFolder(settings);

            settings.SetDirty(AddressableAssetSettings.ModificationEvent.EntryMoved, null, true);
            AssetDatabase.SaveAssets();
        }

        /// <summary>游戏资源的根目录（每个子目录 = 一个游戏，目录名 = 游戏 id）。</summary>
        private const string GameAssetsRoot = "Assets/AddressableAssets/Games";

        /// <summary>
        /// 按目录约定批量标记正式游戏资源：
        /// Assets/AddressableAssets/Games/&lt;gameId&gt;/** → 地址 "games/&lt;gameId&gt;/&lt;relative path&gt;"，label "games/&lt;gameId&gt;"。
        ///
        /// **每个游戏一个独立 Group**（Games_&lt;gameId&gt;）：bundle 按组切分，
        /// 矩阵形态下按某游戏 label 预下载不会把别的游戏的资源一起拉下来。
        /// </summary>
        private static void MarkGameAssetsByFolder(AddressableAssetSettings settings)
        {
            if (!AssetDatabase.IsValidFolder(GameAssetsRoot))
            {
                return;
            }

            foreach (var gameDir in AssetDatabase.GetSubFolders(GameAssetsRoot))
            {
                var gameId = Path.GetFileName(gameDir.TrimEnd('/', '\\'));
                var label = $"games/{gameId}";
                var group = GetOrCreateGameGroup(settings, gameId);

                foreach (var guid in AssetDatabase.FindAssets(string.Empty, new[] { gameDir }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.IsValidFolder(path))
                    {
                        continue;
                    }

                    var ext = Path.GetExtension(path);
                    if (ext == ".meta")
                    {
                        continue;
                    }

                    var relative = path.Substring(GameAssetsRoot.Length + 1).Replace('\\', '/');
                    var address = $"games/{Path.ChangeExtension(relative, null)}";
                    MarkAsset(settings, group, path, address, label);
                }
            }
        }

        /// <summary>
        /// 取（或创建）某个游戏的 Group。远程打包配置（BuildPath/LoadPath → Remote 变量、关 CRC）
        /// 与 Setup 脚本给 Default Group 配的一致——加密 Provider 挂在 Settings 级，新组自动继承。
        /// </summary>
        private static AddressableAssetGroup GetOrCreateGameGroup(AddressableAssetSettings settings, string gameId)
        {
            var groupName = $"Games_{gameId}";
            var group = settings.FindGroup(groupName);
            if (group == null)
            {
                group = settings.CreateGroup(groupName, false, false, true, null,
                    typeof(BundledAssetGroupSchema),
                    typeof(ContentUpdateGroupSchema));
                Debug.Log($"创建 Group: {groupName}");
            }

            var bundleSchema = group.GetSchema<BundledAssetGroupSchema>();
            if (bundleSchema == null)
            {
                bundleSchema = group.AddSchema<BundledAssetGroupSchema>();
            }

            bundleSchema.IncludeInBuild = true;
            bundleSchema.BuildPath.SetVariableByName(settings, "Remote.BuildPath");
            bundleSchema.LoadPath.SetVariableByName(settings, "Remote.LoadPath");
            bundleSchema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
            bundleSchema.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
            // 加密改变了文件内容，catalog 里的 CRC 必然失配（与 EncryptedAssetBundleProvider 的约定一致）
            bundleSchema.UseAssetBundleCrc = false;
            bundleSchema.UseAssetBundleCrcForCachedBundles = false;
            EditorUtility.SetDirty(bundleSchema);
            EditorUtility.SetDirty(group);
            return group;
        }

        /// <summary>
        /// 标记单个资源为 Addressable，并打上其所属游戏的 label。
        /// </summary>
        private static void MarkAsset(AddressableAssetSettings settings,
            AddressableAssetGroup group, string assetPath, string address, string label)
        {
            var guid = AssetDatabase.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(guid))
            {
                Debug.LogWarning($"资源不存在，跳过: {assetPath}");
                return;
            }

            var entry = settings.CreateOrMoveEntry(guid, group, false);
            entry.address = address;
            if (!settings.GetLabels().Contains(label))
            {
                settings.AddLabel(label);
            }

            entry.SetLabel(label, true);
            Debug.Log($"标记 Addressable: {address} → {assetPath} (label: {label})");
        }

        /// <summary>
        /// 执行 Addressables 构建（适配 2.x API）。
        /// 2.x 中使用 AddressableAssetSettings.BuildPlayerContent() 静态方法。
        /// </summary>
        private static void BuildAddressablesInternal(AddressableAssetSettings settings)
        {
            // 2.x 的官方构建入口：BuildPlayerContent(out result)
            AddressableAssetSettings.BuildPlayerContent(out var result);

            if (result == null)
            {
                throw new Exception("构建结果为空");
            }

            if (!string.IsNullOrEmpty(result.Error))
            {
                throw new Exception($"构建错误: {result.Error}");
            }

            Debug.Log($"Addressables 构建完成，输出目录: {result.OutputPath}");
        }

        /// <summary>
        /// 拷贝 ServerData/[BuildTarget] 到服务器输出目录。
        /// </summary>
        private static void CopyBuildOutputToServer()
        {
            // Addressables Profile 的 [BuildTarget] 展开为完整平台名（如 StandaloneWindows64）
            var buildTargetDirName = EditorUserBuildSettings.activeBuildTarget.ToString();
            var sourceDir = Path.Combine(Directory.GetCurrentDirectory(), "ServerData", buildTargetDirName);

            if (!Directory.Exists(sourceDir))
            {
                throw new DirectoryNotFoundException(
                    $"Addressables 构建输出目录不存在: {sourceDir}\n" +
                    "请确认构建步骤成功执行。");
            }

            // 目标：HybridCLRData/ServerOutput/Addressables/[BuildTarget]/
            // 目录名必须与 Profile 的 Remote.LoadPath 中 [BuildTarget] 的展开一致
            var destDir = Path.Combine(ServerAddressablesDir, buildTargetDirName);

            // 清空目标目录
            if (Directory.Exists(destDir))
            {
                Directory.Delete(destDir, true);
            }

            Directory.CreateDirectory(destDir);

            // 拷贝所有文件
            CopyDirectory(sourceDir, destDir);

            // 列出拷贝的文件
            var files = Directory.GetFiles(destDir, "*", SearchOption.AllDirectories);
            Debug.Log($"已拷贝 {files.Length} 个文件到 {destDir}");
            foreach (var f in files)
            {
                var relPath = Path.GetRelativePath(destDir, f);
                var sizeKB = new FileInfo(f).Length / 1024.0;
                Debug.Log($"  {relPath} ({sizeKB:F1} KB)");
            }
        }

        /// <summary>
        /// 递归拷贝目录。
        /// </summary>
        private static void CopyDirectory(string source, string dest)
        {
            // 拷贝文件
            foreach (var file in Directory.GetFiles(source))
            {
                var fileName = Path.GetFileName(file);
                File.Copy(file, Path.Combine(dest, fileName), true);
            }

            // 递归拷贝子目录
            foreach (var dir in Directory.GetDirectories(source))
            {
                var dirName = Path.GetFileName(dir);
                var destSubDir = Path.Combine(dest, dirName);
                Directory.CreateDirectory(destSubDir);
                CopyDirectory(dir, destSubDir);
            }
        }

    }
}


