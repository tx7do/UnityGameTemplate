namespace AddressablesCrypto
{
    /// <summary>
    /// 加解密算法接口。商业项目可替换实现（AES-CTR / Native 库），
    /// 只要构建期与运行期用的是同一个实现即可。
    ///
    /// 约定：算法必须是「对称 + 按块无关」的，即对同一偏移的字节
    /// 独立加解密，不依赖前序字节的状态（异或、AES-CTR 满足；
    /// CBC 不满足，需要额外改造）。
    /// </summary>
    public interface ICryptoProvider
    {
        /// <summary>算法标识，写入加密文件头，用于运行期自检是否装错实现。</summary>
        byte AlgorithmId { get; }

        /// <summary>
        /// 就地变换一段字节（加密和解密是同一操作）。
        /// </summary>
        /// <param name="buffer">待变换的字节缓冲</param>
        /// <param name="offset">buffer 内的起始下标</param>
        /// <param name="count">变换长度</param>
        /// <param name="streamOffset">这段数据在原始文件中的绝对偏移，用于生成块密钥</param>
        /// <param name="key">密钥字节</param>
        void Transform(byte[] buffer, int offset, int count, long streamOffset, byte[] key);
    }
}
