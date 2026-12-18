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

            return CryptoFileFormat.TryDecryptInPlace(
                bytes, bytes.Length, CryptoSettings.Instance.GetKeyBytes(), out _);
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

            return DecryptToBody(file, CryptoSettings.Instance.GetKeyBytes(),
                CryptoSettings.Instance.GetProvider());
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
            provider.Transform(file, headerSize, plainLength,
                headerSize, CryptoFileFormat.MixKey(key, salt));

            var body = new byte[plainLength];
            Buffer.BlockCopy(file, headerSize, body, 0, plainLength);
            return body;
        }
    }
}
