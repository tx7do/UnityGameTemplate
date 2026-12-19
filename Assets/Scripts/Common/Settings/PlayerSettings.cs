using System;
using System.IO;
using Common.Storage;
using Common.Utilities;
using UnityEngine;

namespace Common.Settings
{
    /// <summary>
    /// 玩家设置（全局）：音乐 / 音效 / 震动开关 + 帧率上限。
    ///
    /// 放在 Common 是因为主包（启动期设置面板）和热更侧都要读写它——
    /// 同一份数据、同一个文件（persistentDataPath/save/player_settings.json）、同一套变更事件。
    /// 之前主包和热更侧各有一份实现、靠字符串反射互相同步：混淆后反射失效，
    /// 两边读的槽位也对不上。现在只有这一处。
    ///
    /// 设置是「整机级」偏好，不随存档槽切换（固定落在 save/ 根目录）。
    ///
    /// 用法：
    /// <code>
    /// PlayerSettings.Load();            // 启动时调一次
    /// PlayerSettings.Music = false;     // 改值即落盘，并广播 Changed
    /// PlayerSettings.Changed += () => { /* 刷新界面 */ };
    /// </code>
    /// </summary>
    public static class PlayerSettings
    {
        /// <summary>存档 key（文件为 save/player_settings.json）。</summary>
        public const string SettingsKey = "player_settings";

        /// <summary>默认帧率上限。</summary>
        public const int DefaultFrameRate = 60;

        /// <summary>可选的帧率上限。</summary>
        public static readonly int[] SupportedFrameRates = { 30, 60, 120 };

        [Serializable]
        private class SettingsData
        {
            public bool vibration = true;
            public bool music = true;
            public bool sfx = true;
            public int frameRate = DefaultFrameRate;
        }

        private static SettingsData _data;
        private static bool _loaded;

        /// <summary>任意一项设置变化后广播（无载荷，读属性取最新值）。</summary>
        public static event Action Changed;

        /// <summary>设置文件路径。</summary>
        public static string FilePath => SavePaths.DefaultSlotFile(SettingsKey);

        /// <summary>是否已从磁盘读过。</summary>
        public static bool IsLoaded => _loaded;

        /// <summary>震动开关（默认开）。配合 <see cref="Haptics.Vibrate"/> 使用。</summary>
        public static bool Vibration
        {
            get => Data.vibration;
            set
            {
                if (Data.vibration == value)
                {
                    return;
                }

                Data.vibration = value;
                Persist();
            }
        }

        /// <summary>音乐开关（默认开）。关闭时 BGM 静音。</summary>
        public static bool Music
        {
            get => Data.music;
            set
            {
                if (Data.music == value)
                {
                    return;
                }

                Data.music = value;
                Persist();
            }
        }

        /// <summary>音效开关（默认开）。关闭时 SFX 静音。</summary>
        public static bool Sfx
        {
            get => Data.sfx;
            set
            {
                if (Data.sfx == value)
                {
                    return;
                }

                Data.sfx = value;
                Persist();
            }
        }

        /// <summary>帧率上限（30 / 60 / 120）。其它值一律按 60 处理。</summary>
        public static int TargetFrameRate
        {
            get => Data.frameRate;
            set
            {
                var normalized = NormalizeFrameRate(value);
                if (Data.frameRate == normalized)
                {
                    return;
                }

                Data.frameRate = normalized;
                Persist();
            }
        }

        /// <summary>启动时调用一次：从磁盘读取设置（幂等；没有文件则用默认值）。</summary>
        public static void Load()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            _data = new SettingsData();
            if (!File.Exists(FilePath))
            {
                return;
            }

            try
            {
                var data = JsonUtility.FromJson<SettingsData>(File.ReadAllText(FilePath));
                if (data != null)
                {
                    _data = data;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PlayerSettings] 读取设置失败，使用默认值: {e.Message}");
                _data = new SettingsData();
            }

            // 旧版文件没有 frameRate 字段，读出来是 0
            _data.frameRate = NormalizeFrameRate(_data.frameRate);
        }

        /// <summary>强制从磁盘重读（设置面板新建时用，保证显示的是磁盘上的最新值）。</summary>
        public static void Reload()
        {
            _data = null;
            _loaded = false;
            Load();
            Changed?.Invoke();
        }

        /// <summary>
        /// 用外部传入的值覆盖当前设置：只有真的和当前值不同时才落盘并广播。
        /// frameRate 传 0 表示不改帧率。
        /// </summary>
        public static void Apply(bool music, bool sfx, bool vibration, int frameRate = 0)
        {
            var data = Data;
            var changed = false;

            if (data.music != music)
            {
                data.music = music;
                changed = true;
            }

            if (data.sfx != sfx)
            {
                data.sfx = sfx;
                changed = true;
            }

            if (data.vibration != vibration)
            {
                data.vibration = vibration;
                changed = true;
            }

            if (frameRate > 0 && data.frameRate != NormalizeFrameRate(frameRate))
            {
                data.frameRate = NormalizeFrameRate(frameRate);
                changed = true;
            }

            if (changed)
            {
                Persist();
            }
        }

        /// <summary>重置为默认值并落盘。</summary>
        public static void ResetToDefaults()
        {
            _data = new SettingsData();
            _loaded = true;
            Persist();
        }

        /// <summary>测试用：清掉内存态，让下次读取重新读盘。</summary>
        public static void ResetForTests()
        {
            _data = null;
            _loaded = false;
            Changed = null;
        }

        /// <summary>把任意帧率归一到支持的档位。</summary>
        public static int NormalizeFrameRate(int frameRate)
        {
            foreach (var supported in SupportedFrameRates)
            {
                if (supported == frameRate)
                {
                    return supported;
                }
            }

            return DefaultFrameRate;
        }

        private static SettingsData Data
        {
            get
            {
                Load();
                return _data;
            }
        }

        private static void Persist()
        {
            try
            {
                AtomicFile.WriteAllText(FilePath, JsonUtility.ToJson(Data, true));
            }
            catch (Exception e)
            {
                Debug.LogError($"[PlayerSettings] 写入设置失败: {e.Message}");
            }

            Changed?.Invoke();
        }
    }

    /// <summary>把 <see cref="PlayerSettings.TargetFrameRate"/> 应用到引擎。</summary>
    public static class FrameRate
    {
        public static void Apply()
        {
            Application.targetFrameRate = PlayerSettings.TargetFrameRate;
        }
    }
}
