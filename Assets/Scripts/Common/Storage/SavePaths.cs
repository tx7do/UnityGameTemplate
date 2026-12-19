using System.IO;
using UnityEngine;

namespace Common.Storage
{
    /// <summary>
    /// 存档目录约定（主包与热更层共用）。
    /// 热更侧的 SaveSystem 按槽位在根目录下分文件；全局性的设置（音乐/音效/帧率等）
    /// 固定落在根目录，不随存档槽切换。
    /// </summary>
    public static class SavePaths
    {
        /// <summary>存档根目录：persistentDataPath/save/</summary>
        public static string RootDir => Path.Combine(Application.persistentDataPath, "save");

        /// <summary>根目录（槽 0 / 全局）下某个 key 对应的文件路径。</summary>
        public static string DefaultSlotFile(string key) => Path.Combine(RootDir, key + ".json");
    }
}
