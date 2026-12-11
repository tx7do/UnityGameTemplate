namespace Hot.Game.Shared
{
    /// <summary>
    /// 公共层占位：所有子游戏共用的代码放这里（UI 组件、网络、数值表、存档模型……）。
    ///
    /// 公共层是独立热更程序集，只在首次进入任一游戏时下载一次，
    /// 所以 games.json 每条游戏的 dlls 都把它排在第一位。
    /// 会话内已加载的程序集不会重复加载 —— 改了公共层要重启客户端才生效。
    /// </summary>
    public static class SharedInfo
    {
        /// <summary>公共层版本号，调试时打日志用。</summary>
        public const string Version = "1.0.0";
    }
}
