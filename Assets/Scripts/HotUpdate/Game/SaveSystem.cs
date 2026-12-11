using System;
using System.IO;
using UnityEngine;

namespace HotUpdate.Game
{
    /// <summary>
    /// 极简 JSON 存档。文件落在 persistentDataPath/save/{key}.json。
    ///
    /// 用 JsonUtility，所以存档类型要标 [Serializable] 且字段为 public（或 [SerializeField]）。
    /// 需要加密/多存档槽/云端同步时，替换本类内部实现即可，调用方不用改。
    /// </summary>
    public static class SaveSystem
    {
        private static string SaveDir => Path.Combine(Application.persistentDataPath, "save");

        public static bool Has(string key)
        {
            return File.Exists(PathFor(key));
        }

        /// <summary>读取存档；不存在或解析失败返回 null。</summary>
        public static T Load<T>(string key) where T : class
        {
            var path = PathFor(key);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<T>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 读取存档失败: {key} ({e.Message})");
                return null;
            }
        }

        public static void Save<T>(string key, T data)
        {
            try
            {
                Directory.CreateDirectory(SaveDir);
                var path = PathFor(key);
                // 先写临时文件再替换，避免写一半被杀进程导致存档损坏
                var temp = path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(data, true));
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                File.Move(temp, path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 写入存档失败: {key} ({e.Message})");
            }
        }

        public static void Delete(string key)
        {
            var path = PathFor(key);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static string PathFor(string key)
        {
            return Path.Combine(SaveDir, $"{key}.json");
        }
    }
}
