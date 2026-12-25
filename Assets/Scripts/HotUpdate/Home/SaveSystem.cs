using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Common.Storage;
using Common.Utilities;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 极简 JSON 存档。文件落在 persistentDataPath/save/{key}.json。
    ///
    /// 用 JsonUtility，所以存档类型要标 [Serializable] 且字段为 public（或 [SerializeField]）。
    ///
    /// 写入是原子的：先写 .tmp 再一步替换，任何时刻磁盘上都是一份完整的存档；
    /// 每次替换会把旧文件留成 .bak，主文件损坏时自动用备份恢复。
    /// 需要云端同步时替换本类内部实现即可，调用方不用改。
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
    /// SaveSystem.Save("sample_game", data);   // 写到当前槽，返回是否写成功
    /// SaveSystem.Load&lt;SampleState&gt;("sample_game");       // 读当前槽
    /// SaveSystem.Save(2, "sample_game", data); // 直接写指定槽
    /// </code>
    ///
    /// <b>带版本号的存档</b>（结构变了要迁移时用）
    /// <code>
    /// SaveSystem.SaveVersioned("progress", data, version: 3);
    /// var data = SaveSystem.LoadVersioned&lt;Progress&gt;("progress", 3, Migrate);
    /// string Migrate(int fromVersion, string json) { /* 返回升一级后的 JSON */ }
    /// </code>
    ///
    /// <b>可选加密</b>：启动时调一次 <see cref="SetEncryptionKey"/>，之后写入的存档都是
    /// AES-256-CBC 密文（没加密过的老文件照样读得出来，下次写入自动转成密文）。
    /// 密钥在客户端里，只防「随手改存档」，不防有心人。
    /// </summary>
    public static class SaveSystem
    {
        /// <summary>默认槽（老的单档行为）。</summary>
        public const int DefaultSlot = 0;

        /// <summary>最大槽位号（含）。槽位号范围 0..<see cref="MaxSlot"/>。</summary>
        public const int MaxSlot = 99;

        /// <summary>当前槽位在 PlayerPrefs 里的 key。</summary>
        public const string ActiveSlotPrefsKey = "save_active_slot";

        private const int AesIterations = 10000;
        private static readonly byte[] KeySalt = Encoding.ASCII.GetBytes("HotUpdateTemplate.Save");
        private static readonly byte[] FileMagic = Encoding.ASCII.GetBytes("HUS1");

        private static int _activeSlot = DefaultSlot;
        private static byte[] _encryptionKey;

        private static string SaveDir => SavePaths.RootDir;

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

        /// <summary>是否开启了存档加密（<see cref="SetEncryptionKey"/> 传过非空口令）。</summary>
        public static bool EncryptionEnabled => _encryptionKey != null;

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

        /// <summary>清空槽位选择与加密设置（测试用：回到默认槽并清掉 PlayerPrefs）。</summary>
        public static void ResetForTests()
        {
            _activeSlot = DefaultSlot;
            PlayerPrefs.DeleteKey(ActiveSlotPrefsKey);
            _encryptionKey = null;
        }

        /// <summary>
        /// 开启/关闭存档加密。口令为空或 null 表示关闭。
        /// 口令决定密钥（PBKDF2 派生，计算一次后缓存），换口令后旧的加密存档就读不出来了。
        /// </summary>
        public static void SetEncryptionKey(string passphrase)
        {
            if (string.IsNullOrEmpty(passphrase))
            {
                _encryptionKey = null;
                return;
            }

            using var kdf = new Rfc2898DeriveBytes(passphrase, KeySalt, AesIterations);
            _encryptionKey = kdf.GetBytes(32);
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
            var result = new List<int> { DefaultSlot };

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

        /// <summary>清空某个槽位（删掉该槽目录下所有存档文件及其备份、临时文件）。</summary>
        public static void DeleteSlot(int slot)
        {
            var dir = SlotDir(slot);
            if (!Directory.Exists(dir))
            {
                return;
            }

            foreach (var pattern in new[] { "*.json", "*" + AtomicFile.BackupSuffix, "*" + AtomicFile.TempSuffix })
            {
                foreach (var file in Directory.GetFiles(dir, pattern))
                {
                    // 槽 0 与全局设置 player_settings.json（及其 .bak/.tmp）同处 save/ 根目录，不得误删
                    var fileName = Path.GetFileName(file);
                    if (ClampSlot(slot) == DefaultSlot &&
                        fileName.StartsWith("player_settings.json", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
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

        /// <summary>写入当前槽位，返回是否写成功。</summary>
        public static bool Save<T>(string key, T data)
        {
            return Save(ActiveSlot, key, data);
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

            string json;
            try
            {
                json = ReadText(path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 读取存档失败: {key} ({e.Message})");
                return null;
            }

            try
            {
                return JsonUtility.FromJson<T>(json);
            }
            catch (Exception e)
            {
                // 主文件坏了：看看上一次替换留下的备份
                var backup = AtomicFile.BackupPathFor(path);
                if (File.Exists(backup))
                {
                    try
                    {
                        var restored = JsonUtility.FromJson<T>(ReadText(backup));
                        if (restored != null)
                        {
                            try
                            {
                                // 用备份盖掉损坏的主文件，下次直接读到好的
                                File.Copy(backup, path, true);
                            }
                            catch (Exception)
                            {
                                // 盖不回去也没关系，下次还会走备份
                            }

                            Debug.LogWarning($"[SaveSystem] 存档损坏，已从备份恢复: {key} ({e.Message})");
                            return restored;
                        }
                    }
                    catch (Exception)
                    {
                        // 备份也坏了，按损坏处理
                    }
                }

                Debug.LogError($"[SaveSystem] 读取存档失败: {key} ({e.Message})");
                return null;
            }
        }

        /// <summary>写入指定槽位，返回是否写成功。</summary>
        public static bool Save<T>(int slot, string key, T data)
        {
            try
            {
                WriteText(PathFor(slot, key), JsonUtility.ToJson(data, true));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 写入存档失败: {key} ({e.Message})");
                return false;
            }
        }

        public static void Delete(int slot, string key)
        {
            var path = PathFor(slot, key);
            DeleteFile(path);
            DeleteFile(AtomicFile.BackupPathFor(path));
            DeleteFile(AtomicFile.TempPathFor(path));
        }

        // ── 带版本号的存档 ────────────────────────────────────────

        /// <summary>
        /// 带版本号地写入：文件里记着「版本号 + 数据」，供 <see cref="LoadVersioned{T}"/> 迁移用。
        /// </summary>
        public static bool SaveVersioned<T>(string key, T data, int version)
        {
            return SaveVersioned(ActiveSlot, key, data, version);
        }

        public static bool SaveVersioned<T>(int slot, string key, T data, int version)
        {
            return Save(slot, key, new SaveEnvelope { v = version, d = JsonUtility.ToJson(data) });
        }

        /// <summary>
        /// 读取带版本号的存档；文件版本比 currentVersion 旧时，逐级调用 migrate 把 JSON 升级上来。
        /// 没加版本号之前写的老存档（整个文件就是数据）也能直接读。
        /// </summary>
        /// <param name="migrate">把「fromVersion 版的 JSON」升一级，返回新 JSON；返回 null 表示迁移失败</param>
        public static T LoadVersioned<T>(string key, int currentVersion, Func<int, string, string> migrate = null)
            where T : class
        {
            return LoadVersioned<T>(ActiveSlot, key, currentVersion, migrate);
        }

        public static T LoadVersioned<T>(int slot, string key, int currentVersion,
            Func<int, string, string> migrate = null) where T : class
        {
            var path = PathFor(slot, key);
            if (!File.Exists(path))
            {
                return null;
            }

            string raw;
            try
            {
                raw = ReadText(path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 读取存档失败: {key} ({e.Message})");
                return null;
            }

            SaveEnvelope envelope;
            try
            {
                envelope = JsonUtility.FromJson<SaveEnvelope>(raw);
            }
            catch (Exception)
            {
                envelope = null;
            }

            // 不是带版本号的格式：整个文件就是数据（老存档）
            if (envelope == null || envelope.v <= 0 || string.IsNullOrEmpty(envelope.d))
            {
                return Parse<T>(raw, key);
            }

            var json = envelope.d;
            if (envelope.v > currentVersion)
            {
                Debug.LogWarning($"[SaveSystem] 存档版本 v{envelope.v} 比当前程序支持的 v{currentVersion} 新，忽略: {key}");
                return null;
            }

            for (var v = envelope.v; v < currentVersion; v++)
            {
                if (migrate == null)
                {
                    Debug.LogError($"[SaveSystem] 存档需要从 v{v} 迁移到 v{currentVersion}，但没有提供迁移函数: {key}");
                    return null;
                }

                try
                {
                    json = migrate(v, json);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[SaveSystem] 存档迁移失败（v{v}）: {key} ({e.Message})");
                    return null;
                }

                if (string.IsNullOrEmpty(json))
                {
                    Debug.LogError($"[SaveSystem] 存档迁移返回空（v{v}）: {key}");
                    return null;
                }
            }

            return Parse<T>(json, key);
        }

        [Serializable]
        private class SaveEnvelope
        {
            public int v;
            public string d;
        }

        // ── 文件读写 ──────────────────────────────────────────────

        private static string PathFor(int slot, string key)
        {
            return Path.Combine(SlotDir(slot), $"{key}.json");
        }

        private static T Parse<T>(string json, string key) where T : class
        {
            try
            {
                return JsonUtility.FromJson<T>(json);
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] 读取存档失败: {key} ({e.Message})");
                return null;
            }
        }

        private static void DeleteFile(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        /// <summary>读文本；加密过的文件先解密。</summary>
        private static string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (IsEncrypted(bytes))
            {
                if (_encryptionKey == null)
                {
                    throw new InvalidOperationException("存档是加密的，但没有设置密钥（SaveSystem.SetEncryptionKey）");
                }

                bytes = Decrypt(bytes);
            }

            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>写文本（原子替换 + 留 .bak 备份）；开了加密就写密文。</summary>
        private static void WriteText(string path, string json)
        {
            if (_encryptionKey != null)
            {
                AtomicFile.WriteAllBytes(path, Encrypt(Encoding.UTF8.GetBytes(json)), keepBackup: true);
            }
            else
            {
                AtomicFile.WriteAllText(path, json, keepBackup: true);
            }
        }

        private static bool IsEncrypted(byte[] data)
        {
            if (data == null || data.Length <= FileMagic.Length)
            {
                return false;
            }

            for (var i = 0; i < FileMagic.Length; i++)
            {
                if (data[i] != FileMagic[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static byte[] Encrypt(byte[] plain)
        {
            using var aes = Aes.Create();
            aes.Key = _encryptionKey;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.GenerateIV();
            var iv = aes.IV;

            using var encryptor = aes.CreateEncryptor();
            var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);

            var result = new byte[FileMagic.Length + iv.Length + cipher.Length];
            Buffer.BlockCopy(FileMagic, 0, result, 0, FileMagic.Length);
            Buffer.BlockCopy(iv, 0, result, FileMagic.Length, iv.Length);
            Buffer.BlockCopy(cipher, 0, result, FileMagic.Length + iv.Length, cipher.Length);
            return result;
        }

        private static byte[] Decrypt(byte[] data)
        {
            using var aes = Aes.Create();
            aes.Key = _encryptionKey;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            var iv = new byte[16];
            Buffer.BlockCopy(data, FileMagic.Length, iv, 0, iv.Length);
            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor();
            return decryptor.TransformFinalBlock(data, FileMagic.Length + iv.Length, data.Length - FileMagic.Length - iv.Length);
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
