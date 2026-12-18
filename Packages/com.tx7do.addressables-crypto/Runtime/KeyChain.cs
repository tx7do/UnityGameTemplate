using System;
using System.Collections.Generic;

namespace AddressablesCrypto
{
    /// <summary>
    /// 密钥来源链：按注册顺序依次尝试，第一个就绪的胜出。
    ///
    /// 这是「可组合」的落点——不强制单选，而是按优先级叠：
    ///
    ///   1. Server   （登录接口下发，最强）
    ///   2. Registry （games.json 下发）
    ///   3. Embedded （CryptoSettings.Key，兜底）
    ///
    /// 这样配的好处：有账号体系的项目用 Server，登录前也能靠 Embedded 兜底；
    /// 没账号的项目只配 Registry + Embedded；单机项目只留 Embedded。
    /// 代码路径完全一致，切换只是改配置里的来源顺序。
    /// </summary>
    public sealed class KeyChain : IKeySource
    {
        public string Name => "Chain";

        private readonly List<IKeySource> _sources = new List<IKeySource>();

        /// <summary>当前实际生效的来源（用于日志排查）。</summary>
        public IKeySource Active { get; private set; }

        public int Count => _sources.Count;

        /// <summary>按顺序追加一个来源。</summary>
        public KeyChain Add(IKeySource source)
        {
            if (source != null)
            {
                _sources.Add(source);
            }

            return this;
        }

        public bool IsReady
        {
            get
            {
                if (Active != null && Active.IsReady)
                {
                    return true;
                }

                // Active 可能还没走过（或上一次返回 null 但 Server 刚就绪），
                // 真去走一遍；否则 IsReady 会一直 false，
                // 依赖它的 CryptoSettings.IsActive 就恒为 false。
                return GetKeyBytes() != null;
            }
        }

        public byte[] GetKeyBytes()
        {
            // 每次重新走一遍：Server 可能晚于首次调用才就绪（登录之后）
            foreach (var source in _sources)
            {
                if (!source.IsReady)
                {
                    continue;
                }

                var key = source.GetKeyBytes();
                if (key != null && key.Length > 0)
                {
                    Active = source;
                    return key;
                }
            }

            Active = null;
            return null;
        }

        /// <summary>按序号取来源（供配置后注入，如注册表密钥）。</summary>
        public IKeySource SourceAt(int index)
        {
            return index >= 0 && index < _sources.Count ? _sources[index] : null;
        }

        /// <summary>清空所有来源（测试用）。</summary>
        public void Clear()
        {
            _sources.Clear();
            Active = null;
        }
    }
}
