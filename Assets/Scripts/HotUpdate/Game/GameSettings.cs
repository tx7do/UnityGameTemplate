using UnityEngine;

namespace HotUpdate.Game
{
    /// <summary>
    /// 玩家设置（音乐/音效/震动开关），持久化到 SaveSystem，跨场景一致。
    ///
    /// 模板默认给一个「开箱即用」的设置模型：游戏入口里调一次 <see cref="Load"/> 应用设置，
    /// 设置面板改值后调对应 setter 即可自动落盘并广播 <see cref="Changed"/>。
    /// 没有设置面板的项目可以整体删掉本文件。
    /// </summary>
    public static class GameSettings
    {
        private const string SettingsKey = "player_settings";

        [System.Serializable]
        private class SettingsData
        {
            public bool vibration = true;
            public bool music = true;
            public bool sfx = true;
        }

        private static SettingsData _data;
        private static bool _loaded;

        /// <summary>设置变更事件（震动/音乐/音效）。UI 或音频系统可订阅它刷新。</summary>
        public static event System.Action<SettingsChanged> Changed;

        /// <summary>震动开关（默认开）。</summary>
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

        /// <summary>
        /// 用外部传入的开关值覆盖当前设置（主包启动期设置面板用）：
        /// 不落盘、不广播——只有真的和当前值不同时才落盘并广播。
        /// </summary>
        public static void Apply(bool music, bool sfx, bool vibration)
        {
            var data = Data;
            if (data.music == music && data.sfx == sfx && data.vibration == vibration)
            {
                return;
            }

            data.music = music;
            data.sfx = sfx;
            data.vibration = vibration;
            Persist();
        }

        /// <summary>从存档读取设置（幂等；未存档时返回默认值）。</summary>
        public static void Load()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            _data = SaveSystem.Load<SettingsData>(SettingsKey) ?? new SettingsData();
        }

        /// <summary>重置为默认值并落盘（测试与「恢复默认」按钮用）。</summary>
        public static void ResetToDefaults()
        {
            _data = new SettingsData();
            _loaded = true;
            SaveSystem.Save(SettingsKey, _data);
            Changed?.Invoke(new SettingsChanged(_data.vibration, _data.music, _data.sfx));
        }

        /// <summary>测试用：清掉内存态，让下次读取重新读盘。</summary>
        public static void ResetForTests()
        {
            _data = null;
            _loaded = false;
            Changed = null;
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
            SaveSystem.Save(SettingsKey, _data);
            Changed?.Invoke(new SettingsChanged(_data.vibration, _data.music, _data.sfx));
        }
    }

    /// <summary>设置变更事件载荷（值语义，订阅方拿到的是一份快照）。</summary>
    public readonly struct SettingsChanged
    {
        public readonly bool vibration;
        public readonly bool music;
        public readonly bool sfx;

        public SettingsChanged(bool vibration, bool music, bool sfx)
        {
            this.vibration = vibration;
            this.music = music;
            this.sfx = sfx;
        }
    }
}
