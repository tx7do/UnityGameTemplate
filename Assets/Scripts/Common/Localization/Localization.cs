using System;
using System.Collections.Generic;
using UnityEngine;

namespace Common.Localization
{
    /// <summary>
    /// 轻量多语言：按 key 取文案，当前语言存 PlayerPrefs（key <c>lang</c>）。
    ///
    /// 设计取向（模板级、可删、零依赖）：
    /// - 只做「取文案 + 切换语言 + 变更事件」，不做格式化占位符、不做资源热更——
    ///   多语言内容通常由业务/配置表驱动，这里只提供最小骨架。
    /// - 默认语言 <see cref="DefaultLanguage"/>（简体中文，与框架 UI 一致）；
    ///   文案表是进程内的，业务可以随时 <see cref="SetTable"/> 覆盖（例如从配置表/热更资源加载）。
    /// - 找不到 key 时返回 key 本身（不抛异常），方便开发期一眼看出漏翻。
    /// - 切语言后广播 <see cref="LanguageChanged"/>，UI 侧订阅后刷新自己的文案即可。
    ///
    /// 使用：
    /// <code>
    /// Localization.Init();                       // 启动时调一次，读 PlayerPrefs 恢复语言
    /// Localization.Language = "en";              // 切语言（自动落盘 + 广播）
    /// Localization.Get("patch.loading");         // 取文案
    /// Localization.LanguageChanged += () => { /* 刷新界面 */ };
    /// </code>
    /// </summary>
    public static class Localization
    {
        /// <summary>PlayerPrefs 里的语言键。</summary>
        public const string PrefsKey = "lang";

        /// <summary>默认语言：简体中文（与框架 UI 文案一致）。</summary>
        public const string DefaultLanguage = "zh-CN";

        private static readonly Dictionary<string, Dictionary<string, string>> Tables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> Fallback =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static string _language = DefaultLanguage;

        /// <summary>当前语言代码（如 "zh-CN"、"en"）。设置即落盘并广播。</summary>
        public static string Language
        {
            get => _language;
            set
            {
                var next = Normalize(value);
                if (string.Equals(_language, next, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                _language = next;
                PlayerPrefs.SetString(PrefsKey, next);
                PlayerPrefs.Save();
                LanguageChanged?.Invoke(next);
            }
        }

        /// <summary>切语言事件，参数为新语言代码。</summary>
        public static event Action<string> LanguageChanged;

        /// <summary>已登记的语言代码（按登记顺序）。</summary>
        public static IReadOnlyList<string> Languages => new List<string>(Tables.Keys);

        /// <summary>启动时调用一次：恢复上次选择的语言（没有则保持默认）。</summary>
        public static void Init()
        {
            var saved = PlayerPrefs.GetString(PrefsKey, string.Empty);
            _language = string.IsNullOrEmpty(saved) ? DefaultLanguage : Normalize(saved);
        }

        /// <summary>
        /// 登记某个语言的文案表（同语言重复登记会合并，新值覆盖旧值）。
        /// 业务可以从配置表/热更资源加载后调用。
        /// </summary>
        public static void SetTable(string language, IDictionary<string, string> entries)
        {
            if (string.IsNullOrEmpty(language) || entries == null)
            {
                return;
            }

            var lang = Normalize(language);
            if (!Tables.TryGetValue(lang, out var table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                Tables[lang] = table;
            }

            foreach (var pair in entries)
            {
                if (!string.IsNullOrEmpty(pair.Key))
                {
                    table[pair.Key] = pair.Value ?? string.Empty;
                }
            }
        }

        /// <summary>
        /// 登记某语言的一条文案。中文默认表用 <see cref="SetFallback"/>。
        /// </summary>
        public static void Set(string language, string key, string value)
        {
            if (string.IsNullOrEmpty(language) || string.IsNullOrEmpty(key))
            {
                return;
            }

            var lang = Normalize(language);
            if (!Tables.TryGetValue(lang, out var table))
            {
                table = new Dictionary<string, string>(StringComparer.Ordinal);
                Tables[lang] = table;
            }

            table[key] = value ?? string.Empty;
        }

        /// <summary>
        /// 登记「兜底文案」（中文默认文案）。任何语言的表里找不到 key 时用这里；
        /// 这里也没有则返回 key 本身。
        /// </summary>
        public static void SetFallback(string key, string value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            Fallback[key] = value ?? string.Empty;
        }

        /// <summary>
        /// 取文案：当前语言 → 兜底（中文）→ key 本身。
        /// </summary>
        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            if (Tables.TryGetValue(_language, out var table) && table.TryGetValue(key, out var value))
            {
                return value;
            }

            if (Fallback.TryGetValue(key, out var fallback))
            {
                return fallback;
            }

            return key;
        }

        /// <summary>
        /// 清空所有登记的表与当前语言（测试用）。
        /// </summary>
        public static void ResetForTests()
        {
            Tables.Clear();
            Fallback.Clear();
            _language = DefaultLanguage;
            PlayerPrefs.DeleteKey(PrefsKey);
        }

        /// <summary>语言代码归一化：去空白，空值回默认。</summary>
        private static string Normalize(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return DefaultLanguage;
            }

            return language.Trim();
        }
    }
}
