using System.IO;

namespace AddressablesCrypto
{
    /// <summary>
    /// 运行期解密入口（供 Addressables Provider 与热更 DLL 读取共用）。
    /// 关闭加密时所有方法都退化为直读，调用方无需分支。
    /// </summary>
    public static class CryptoRuntime
    {
        /// <summary>
        /// 读取文件字节，若为加密格式则就地解密。
        /// </summary>
        public static byte[] ReadAllBytes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            TryDecrypt(bytes);
            return bytes;
        }

        /// <summary>
        /// 对已读入的字节做解密（就地）。
        /// 未开启加密 / 不是加密格式时静默跳过。
        /// </summary>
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
    }
}
