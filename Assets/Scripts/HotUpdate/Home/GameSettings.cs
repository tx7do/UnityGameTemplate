using System;
using Common.Settings;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 玩家设置（音乐/音效/震动开关）在热更侧的门面。
    ///
    /// 数据只有一处：<see cref="Common.Settings.PlayerSettings"/>（Common 程序集，
    /// persistentDataPath/save/player_settings.json，全局、不随存档槽切换）。
    /// 主包的启动期设置面板和这里读写的是同一份，所以不再需要任何「同步」。
    /// 本类保留下来是为了让热更侧代码不用多引一个命名空间；新代码可以直接用 PlayerSettings。
    ///
    /// 用法：
    /// <code>
    /// GameSettings.Load();              // 启动时调一次（通常不需要，首次访问会自动读）
    /// GameSettings.Music = false;       // 改值即落盘，并广播 GameSettings.Changed
    /// GameSettings.Changed += e => { /* e.music / e.sfx / e.vibration */ };
    /// </code>
    /// </summary>
    public static class GameSettings
    {
        private static Action<SettingsChanged> _changed;
        private static bool _forwarding;

        /// <summary>设置变更事件（震动/音乐/音效）。UI 或音频系统可订阅它刷新。</summary>
        public static event Action<SettingsChanged> Changed
        {
            add
            {
                EnsureForwarding();
                _changed += value;
            }
            remove => _changed -= value;
        }

        /// <summary>震动开关（默认开）。配合 Common.Utilities.Haptics.Vibrate 使用。</summary>
        public static bool Vibration
        {
            get => PlayerSettings.Vibration;
            set => PlayerSettings.Vibration = value;
        }

        /// <summary>音乐开关（默认开）。关闭时 BGM 静音。</summary>
        public static bool Music
        {
            get => PlayerSettings.Music;
            set => PlayerSettings.Music = value;
        }

        /// <summary>音效开关（默认开）。关闭时 SFX 静音。</summary>
        public static bool Sfx
        {
            get => PlayerSettings.Sfx;
            set => PlayerSettings.Sfx = value;
        }

        /// <summary>
        /// 用外部传入的开关值覆盖当前设置：只有真的和当前值不同时才落盘并广播。
        /// </summary>
        public static void Apply(bool music, bool sfx, bool vibration)
        {
            PlayerSettings.Apply(music, sfx, vibration);
        }

        /// <summary>从磁盘读取设置（幂等；没有文件则用默认值）。</summary>
        public static void Load()
        {
            PlayerSettings.Load();
        }

        /// <summary>重置为默认值并落盘（测试与「恢复默认」按钮用）。</summary>
        public static void ResetToDefaults()
        {
            PlayerSettings.ResetToDefaults();
        }

        /// <summary>测试用：清掉内存态，让下次读取重新读盘。</summary>
        public static void ResetForTests()
        {
            PlayerSettings.Changed -= OnPlayerSettingsChanged;
            _forwarding = false;
            _changed = null;
            PlayerSettings.ResetForTests();
        }

        private static void EnsureForwarding()
        {
            if (_forwarding)
            {
                return;
            }

            _forwarding = true;
            PlayerSettings.Changed += OnPlayerSettingsChanged;
        }

        private static void OnPlayerSettingsChanged()
        {
            // 转发热更侧习惯的事件形态：带一份值快照
            _changed?.Invoke(new SettingsChanged(Vibration, Music, Sfx));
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
