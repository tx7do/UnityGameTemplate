using System;
using System.IO;
using UnityEngine;

namespace HotUpdate.Game
{
    /// <summary>
    /// 极简 JSON 存档。文件落在 persistentDataPath/save/{key}.json。
    ///
    /// 用 JsonUtility，所以存档类型要标 [Serializable] 且字段为 public（或 [SerializeField]）。
    /// 需要加密/云端同步时，替换本类内部实现即可，调用方不用改。
    ///
    /// <b>多档存档（槽位）</b>
    /// 每个槽位是一个独立目录 <c>save/slot_N/</c>，里面按 key 各存各的文件；
    /// <c>save/slot_0/</c> 是默认槽（<see cref="DefaultSlot"/> = 0），也就是老的单档行为，
    /// 老版本的 <c>save/{key}.json</c> 视为槽 0 的文件（不迁移、原地兼容）。
    ///
    /// 所有 <see cref="Has"/>/<see cref="Load{T}"/>/<see cref="Save{T}"/>/<see cref="Delete"/>
    /// 都作用在当前槽 <see cref="ActiveSlot"/> 上；需要显式操作别的槽用带 slot 参数的重载。
    ///
    /// 用法：
    /// <code>
    /// SaveSystem.ListSlots();                 // [0, 1, 2]（槽 0 恒存在）
    /// SaveSystem.SwitchSlot(1);               // 切换当前槽（落盘到 PlayerPrefs）
    /// SaveSystem.Save("sample_game", data);   // 写到当前槽
    /// SaveSystem.Load&lt;SampleState&gt;("sample_game");       // 读当前槽
    /// SaveSystem.Save(2, "sample_game", data); // 直接写指定槽
    /// </code>
    /// </summary>
    public static class SaveSystem
    {
        /// <summary>默认槽（老的单档行为）。</summary>
        public const int DefaultSlot = 0;

        /// <summary>最大槽位号（含）。槽位号范围 0..<see cref="MaxSlot"/>。</summary>
        public const int MaxSlot = 99;

        /// <summary>当前槽位在 PlayerPrefs 里的 key。</summary>
        public const string ActiveSlotPrefsKey = "save_active_slot";

        private static int _activeSlot = DefaultSlot;

        private static string SaveDir => Path.Combine(Application.persistentDataPath, "save");

        /// <summary>
        /// 当前槽位（0..<see cref="MaxSlot"/>）。设置即落盘到 PlayerPrefs，下次启动恢复。
        /// 越界值会被钳到范围内。
        /// </summary>
        public static int ActiveSlot
        {
            get => _activeSlot;
            set
            {
                var slot = ClampSlot(value);
                if (_activeSlot == slot)
                {
                    return;
                }

                _activeSlot = slot;
                PlayerPrefs.SetInt(ActiveSlotPrefsKey, slot);
                PlayerPrefs.Save();
            }
        }

        /// <summary>启动时调用一次：从 PlayerPrefs 恢复上次的当前槽位。</summary>
        public static void Init()
        {
            _activeSlot = ClampSlot(PlayerPrefs.GetInt(ActiveSlotPrefsKey, DefaultSlot));
        }

        /// <summary>
        /// 切换当前槽位（等价于 <see cref="ActiveSlot"/> = slot），切完广播
        /// <see cref="SaveEvents.SlotChanged"/>，订阅方（UI/玩法）据此刷新。
        /// </summary>
        public static void SwitchSlot(int slot)
        {
            var previous = _activeSlot;
            ActiveSlot = slot;
            if (_activeSlot != previous)
            {
                EventBus.Publish(new SaveEvents.SlotChanged(_activeSlot));
            }
        }

        /// <summary>清空槽位选择（测试用：回到默认槽并清掉 PlayerPrefs）。</summary>
        public static void ResetForTests()
        {
            _activeSlot = DefaultSlot;
            PlayerPrefs.DeleteKey(ActiveSlotPrefsKey);
        }

        /// <summary>槽位目录：槽 0 用老的 save/ 目录，其它槽用 save/slot_N/。</summary>
        public static string SlotDir(int slot)
        {
            var s = ClampSlot(slot);
            return s == DefaultSlot ? SaveDir : Path.Combine(SaveDir, $"slot_{s}");
        }

        /// <summary>
        /// 已存在的槽位列表（含恒存在的槽 0），升序。
        /// 「存在」= 槽目录里至少有一个存档文件（槽 0 还要算上 save/ 根下的老文件）。
        /// </summary>
        public static int[] ListSlots()
        {
            var result = new System.Collections.Generic.List<int> { DefaultSlot };

            if (!Directory.Exists(SaveDir))
            {
                return result.ToArray();
            }

            foreach (var dir in Directory.GetDirectories(SaveDir))
            {
                var name = Path.GetFileName(dir);
                if (!name.StartsWith("slot_", StringComparison.Ordinal))
                {
                    continue;
                }

                if (int.TryParse(name.Substring("slot_".Length), out var slot) &&
                    slot >= 0 && slot <= MaxSlot && slot != DefaultSlot &&
                    Directory.GetFiles(dir, "*.json").Length > 0)
                {
                    result.Add(slot);
                }
            }

            result.Sort();
            return result.ToArray();
        }

        /// <summary>某个槽位里是否有任何存档文件。</summary>
        public static bool SlotHasAny(int slot)
        {
            var dir = SlotDir(slot);
            return Directory.Exists(dir) && Directory.GetFiles(dir, "*.json").Length > 0;
        }

        /// <summary>清空某个槽位（删掉该槽目录下所有存档文件）。</summary>
        public static void DeleteSlot(int slot)
        {
            var dir = SlotDir(slot);
            if (!Directory.Exists(dir))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[SaveSystem] 删除槽位存档失败: {file} ({e.Message})");
                }
            }
        }

        // ── 当前槽位 ──────────────────────────────────────────────

        public static bool Has(string key)
        {
            return Has(ActiveSlot, key);
        }

        /// <summary>读取当前槽位的存档；不存在或解析失败返回 null。</summary>
        public static T Load<T>(string key) where T : class
        {
            return Load<T>(ActiveSlot, key);
        }

        public static void Save<T>(string key, T data)
        {
            Save(ActiveSlot, key, data);
        }

        public static void Delete(string key)
        {
            Delete(ActiveSlot, key);
        }

        // ── 指定槽位 ──────────────────────────────────────────────

        public static bool Has(int slot, string key)
        {
            return File.Exists(PathFor(slot, key));
        }

        /// <summary>读取指定槽位的存档；不存在或解析失败返回 null。</summary>
        public static T Load<T>(int slot, string key) where T : class
        {
            var path = PathFor(slot, key);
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

        public static void Save<T>(int slot, string key, T data)
        {
            try
            {
                var dir = SlotDir(slot);
                Directory.CreateDirectory(dir);
                var path = PathFor(slot, key);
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

        public static void Delete(int slot, string key)
        {
            var path = PathFor(slot, key);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static string PathFor(int slot, string key)
        {
            return Path.Combine(SlotDir(slot), $"{key}.json");
        }

        private static int ClampSlot(int slot)
        {
            return Mathf.Clamp(slot, 0, MaxSlot);
        }
    }

    /// <summary>多档存档相关事件（放在这里，避免调用方额外找地方定义）。</summary>
    public static class SaveEvents
    {
        /// <summary>当前存档槽切换后广播；参数是新的槽位号。</summary>
        public readonly struct SlotChanged
        {
            public readonly int slot;

            public SlotChanged(int slot)
            {
                this.slot = slot;
            }
        }
    }
}
