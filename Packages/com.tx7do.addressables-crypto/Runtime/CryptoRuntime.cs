using System;

namespace AddressablesCrypto
{
    /// <summary>
    /// 运行期解密入口（供热更 DLL 读取与远程 Bundle 落盘共用）。
    /// 关闭加密时所有方法都退化为直读，调用方无需分支。
    /// </summary>
    public static class CryptoRuntime
    {
        /// <summary>读取文件字节，若为加密格式则就地解密。</summary>
        public static byte[] ReadAllBytes(string path)
        {
            var bytes = System.IO.File.ReadAllBytes(path);
            TryDecrypt(bytes);
            return bytes;
        }

        /// <summary>对已读入的字节做解密（就地）。未开启加密 / 不是加密格式时静默跳过。</summary>
        /// <returns>true 表示做过解密</returns>
        public static bool TryDecrypt(byte[] bytes)
        {
            if (!CryptoSettings.IsActive || bytes == null)
            {
                return false;
            }

            // GetKeyBytes 返回副本，用完即擦：不让明文密钥在堆上停留
            var key = CryptoSettings.Instance.GetKeyBytes();
            try
            {
                return CryptoFileFormat.TryDecryptInPlace(bytes, bytes.Length, key, out _);
            }
            finally
            {
                Clear(key);
            }
        }

        /// <summary>
        /// 解开带头的完整加密文件，返回去掉头部后的明文正文。
        /// 不是加密格式则原样返回。
        /// </summary>
        public static byte[] DecryptToBody(byte[] file)
        {
            if (file == null)
            {
                return null;
            }

            if (!CryptoSettings.IsActive)
            {
                return file;
            }

            var key = CryptoSettings.Instance.GetKeyBytes();
            try
            {
                return DecryptToBody(file, key, CryptoSettings.Instance.GetProvider());
            }
            finally
            {
                Clear(key);
            }
        }

        /// <summary>显式指定密钥与算法（不依赖配置是否开启，供构建期工具使用）。</summary>
        public static byte[] DecryptToBody(byte[] file, byte[] key, ICryptoProvider provider)
        {
            if (file == null)
            {
                return null;
            }

            if (!CryptoFileFormat.TryReadHeader(file, file.Length, out _, out var salt, out var plainLength))
            {
                return file;
            }

            var headerSize = CryptoFileFormat.HeaderSizeOf(file);
            var mixed = CryptoFileFormat.MixKey(key, salt);
            try
            {
                provider.Transform(file, headerSize, plainLength, headerSize, mixed);
            }
            finally
            {
                // 混合密钥同样含明文，用完即擦
                Clear(mixed);
            }

            var body = new byte[plainLength];
            Buffer.BlockCopy(file, headerSize, body, 0, plainLength);
            return body;
        }

        /// <summary>
        /// 用「旧派生」（性能优化前：salt 进 PBKDF2、counter 从 0 起）重新解密。
        ///
        /// 旧构建产物（StreamingAssets 内置 DLL、上一版服务器包）还是旧派生加密的，
        /// 新方案解出来不是 PE/UnityFS → 调用方调这个再试一次。
        /// 只有 AES-CTR 才有旧派生；其他算法返回 false。
        /// </summary>
        /// <returns>true 表示做过旧派生解密</returns>
        public static bool TryDecryptToBodyLegacy(byte[] file, byte[] key, ICryptoProvider provider)
        {
            if (file == null || provider is not AesCtrCryptoProvider aes)
            {
                return false;
            }

            if (!CryptoFileFormat.TryReadHeader(file, file.Length, out _, out var salt, out var plainLength))
            {
                return false;
            }

            var headerSize = CryptoFileFormat.HeaderSizeOf(file);
            var mixed = CryptoFileFormat.MixKey(key, salt);
            try
            {
                aes.TryTransformLegacy(file, headerSize, plainLength, headerSize, mixed);
            }
            finally
            {
                Clear(mixed);
            }

            return true;
        }

        /// <summary>把字节数组清零（null 安全）。</summary>
        public static void Clear(byte[] bytes)
        {
            if (bytes != null && bytes.Length > 0)
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }
    }
}
