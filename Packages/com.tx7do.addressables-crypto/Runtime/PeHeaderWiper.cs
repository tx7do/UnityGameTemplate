using System;
using System.Runtime.InteropServices;

namespace AddressablesCrypto
{
    /// <summary>
    /// 擦掉 PE 头。
    ///
    /// 为什么有用：热更 DLL 解密后是一份完整的 PE 映像，堆上还留着
    /// "MZ" + "PE\0\0" 这些特征。内存扫描工具一扫就能把它揪出来。
    /// 把头部那几十字节清零，扫描器就找不到「这里是一份 PE」了。
    ///
    /// 做法：加载前用 GCHandle 钉住字节数组，拿到它的地址，Assembly.Load 之后
    /// 把那块内存的头部清零。
    ///
    /// 注意一个反直觉的点：**不能**用 Marshal.GetHINSTANCE。
    /// Assembly.Load(byte[]) 得到的是动态程序集，没有 OS 模块句柄，
    /// GetHINSTANCE 返回 -1（实测）。必须自己钉住原数组拿地址。
    ///
    /// 擦的是「我们传进去的那个数组」；Assembly.Load 会拷贝一份内部映像，
    /// 那份我们够不着（除非写原生插件扫堆）。所以这里擦掉的是最容易
    /// 被抓的那一份，不是全部。
    /// </summary>
    public static class PeHeaderWiper
    {
        /// <summary>擦掉的字节数。够覆盖 DOS 头 + PE 签名 + 可选头开头。</summary>
        public const int DefaultWipeSize = 64;

        /// <summary>
        /// 在钉住的内存上擦掉 PE 头。
        ///
        /// 用法：
        /// <code>
        /// var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        /// var assembly = Assembly.Load(bytes);
        /// PeHeaderWiper.Wipe(handle.AddrOfPinnedObject(), bytes.Length);
        /// handle.Free();
        /// </code>
        /// </summary>
        /// <returns>true 表示确实擦到了 PE 头</returns>
        public static bool Wipe(IntPtr address, int length, int wipeSize = DefaultWipeSize)
        {
            if (address == IntPtr.Zero || length < 2)
            {
                return false;
            }

            // 只有确实是 PE 才擦：擦错了地方会破坏别的数据
            if (Marshal.ReadByte(address, 0) != 0x4D || Marshal.ReadByte(address, 1) != 0x5A)
            {
                return false;
            }

            var count = Math.Min(wipeSize, length);
            for (var i = 0; i < count; i++)
            {
                Marshal.WriteByte(address, i, 0);
            }

            return true;
        }

        /// <summary>
        /// 钉住数组、擦头、再放开。适合「数组用完就不管」的场景。
        /// 数组本身不会被清零 —— 要清请另外 Array.Clear。
        /// </summary>
        public static bool WipePinned(byte[] bytes, int wipeSize = DefaultWipeSize)
        {
            if (bytes == null || bytes.Length < 2)
            {
                return false;
            }

            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                return Wipe(handle.AddrOfPinnedObject(), bytes.Length, wipeSize);
            }
            finally
            {
                handle.Free();
            }
        }
    }
}
