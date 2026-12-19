using System.Collections.Generic;
using Common.Localization;

namespace Main.UI
{
    /// <summary>
    /// 框架自带的界面文案表（中文兜底 + 英文对照）。
    ///
    /// 只是给模板的界面一个「切语言能立刻看到效果」的示范：
    /// 业务项目应当删掉这里，改成从配置表/热更资源加载自己的文案。
    /// 所有 key 用「界面.用途」命名，避免和业务 key 撞车。
    /// </summary>
    public static class DefaultLocalization
    {
        /// <summary>中文（默认/兜底）。</summary>
        public static readonly Dictionary<string, string> Zh = new Dictionary<string, string>
        {
            ["ui.settings"] = "设置",
            ["ui.settings.music"] = "音乐",
            ["ui.settings.sfx"] = "音效",
            ["ui.settings.vibration"] = "震动",
            ["ui.settings.on"] = "开",
            ["ui.settings.off"] = "关",
            ["ui.settings.close"] = "关 闭",
            ["ui.settings.hint"] = "开关会立即生效并保存",
            ["ui.settings.language"] = "语言",
            ["ui.settings.frameRate"] = "帧率上限",
            ["ui.settings.cache"] = "缓存占用  {0}",
            ["ui.settings.cacheClear"] = "清理",
            ["ui.settings.cacheConfirm"] = "确认清理？",

            ["ui.menu.title"] = "菜单",
            ["ui.menu.resume"] = "继续",
            ["ui.menu.settings"] = "设置",
            ["ui.menu.returnHall"] = "返回大厅",
            ["ui.menu.confirmReturnTitle"] = "返回大厅？",
            ["ui.menu.confirmReturnHint"] = "确定要离开当前游戏吗",
            ["ui.menu.confirm"] = "确定",
            ["ui.menu.cancel"] = "取消",

            ["ui.patch.loading"] = "正在获取配置…",
            ["ui.patch.step.init"] = "正在初始化…",
            ["ui.patch.step.fetchRegistry"] = "正在获取游戏清单…",
            ["ui.patch.step.registryFailed"] = "获取游戏清单失败（服务器不可达且无内置清单）。\n请确认已执行打包、games.json 已生成且本地服务器已启动。",
            ["ui.patch.step.appTooOld"] = "需要更新 App",
            ["ui.patch.step.appTooOld.message"] = "当前 App 版本 {0} 低于要求的最低版本 {1}，请更新 App 后重试。",
            ["ui.patch.step.initAddressables"] = "正在初始化 Addressables…",
            ["ui.patch.step.addressablesFailed"] = "Addressables 初始化失败：{0}",
            ["ui.patch.step.enterGame"] = "进入 {0}…",
            ["ui.patch.step.downloadGame"] = "下载 {0} v{1}…",
            ["ui.patch.step.loadHotCode"] = "加载 {0} 热更代码…",
            ["ui.patch.step.downloadAssets"] = "下载 {0} 资源…",
            ["ui.patch.step.loadScene"] = "加载 {0} 场景…",
            ["ui.patch.step.error"] = "出错了",
            ["ui.patch.waiting"] = "请稍候…",
            ["ui.patch.retry"] = "重 试",
            ["ui.patch.version"] = "App {0}  |  热更 {1}",
            ["ui.patch.version.env"] = "App {0}  |  热更 {1}  |  {2}",
            ["ui.patch.version.builtin"] = "内置",
            ["ui.patch.settings"] = "设 置",
            ["ui.patch.update"] = "去更新",
            ["ui.patch.step.maintenance"] = "停服维护中",

            ["ui.hall.title"] = "游戏大厅",
            ["ui.flow.loading"] = "加载中… {0}",
            ["ui.flow.loadingPlain"] = "加载中…",
            ["ui.hall.start"] = "进入",
            ["ui.hall.loading"] = "加载中…",
            ["ui.hall.version"] = "清单版本 {0}  |  共 {1} 个游戏",
            ["ui.hall.state.pending"] = "待下载",
            ["ui.hall.state.updatable"] = "可更新",
            ["ui.hall.state.ready"] = "已就绪",

            ["ui.sample.score"] = "分数  {0}",
            ["ui.sample.level"] = "第 {0} 关",
            ["ui.sample.hint"] = "Esc 打开菜单 · 进度自动存档",
            ["ui.sample.add"] = "加一分",
            ["ui.sample.next"] = "下一关",
            ["ui.sample.reset"] = "重置",
            ["ui.sample.slot"] = "存档 {0}",
        };

        /// <summary>英文对照（只覆盖框架自带界面）。</summary>
        public static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            ["ui.settings"] = "Settings",
            ["ui.settings.music"] = "Music",
            ["ui.settings.sfx"] = "SFX",
            ["ui.settings.vibration"] = "Vibration",
            ["ui.settings.on"] = "On",
            ["ui.settings.off"] = "Off",
            ["ui.settings.close"] = "Close",
            ["ui.settings.hint"] = "Changes apply immediately and are saved",
            ["ui.settings.language"] = "Language",
            ["ui.settings.frameRate"] = "Frame rate",
            ["ui.settings.cache"] = "Cache  {0}",
            ["ui.settings.cacheClear"] = "Clear",
            ["ui.settings.cacheConfirm"] = "Confirm?",

            ["ui.menu.title"] = "Menu",
            ["ui.menu.resume"] = "Resume",
            ["ui.menu.settings"] = "Settings",
            ["ui.menu.returnHall"] = "Back to Hall",
            ["ui.menu.confirmReturnTitle"] = "Back to hall?",
            ["ui.menu.confirmReturnHint"] = "Leave the current game?",
            ["ui.menu.confirm"] = "OK",
            ["ui.menu.cancel"] = "Cancel",

            ["ui.patch.loading"] = "Loading configuration…",
            ["ui.patch.step.init"] = "Initializing…",
            ["ui.patch.step.fetchRegistry"] = "Fetching game registry…",
            ["ui.patch.step.registryFailed"] = "Failed to fetch game registry (server unreachable and no built-in registry).\nMake sure the build is done, games.json exists and the local server is running.",
            ["ui.patch.step.appTooOld"] = "App update required",
            ["ui.patch.step.appTooOld.message"] = "Current App version {0} is below the minimum required {1}. Please update the App and retry.",
            ["ui.patch.step.initAddressables"] = "Initializing Addressables…",
            ["ui.patch.step.addressablesFailed"] = "Addressables initialization failed: {0}",
            ["ui.patch.step.enterGame"] = "Entering {0}…",
            ["ui.patch.step.downloadGame"] = "Downloading {0} v{1}…",
            ["ui.patch.step.loadHotCode"] = "Loading {0} hot-update code…",
            ["ui.patch.step.downloadAssets"] = "Downloading {0} assets…",
            ["ui.patch.step.loadScene"] = "Loading {0} scene…",
            ["ui.patch.step.error"] = "Something went wrong",
            ["ui.patch.waiting"] = "Please wait…",
            ["ui.patch.retry"] = "Retry",
            ["ui.patch.version"] = "App {0}  |  Hot {1}",
            ["ui.patch.version.env"] = "App {0}  |  Hot {1}  |  {2}",
            ["ui.patch.version.builtin"] = "Builtin",
            ["ui.patch.settings"] = "Settings",
            ["ui.patch.update"] = "Update",
            ["ui.patch.step.maintenance"] = "Under maintenance",

            ["ui.hall.title"] = "Game Hall",
            ["ui.flow.loading"] = "Loading… {0}",
            ["ui.flow.loadingPlain"] = "Loading…",
            ["ui.hall.start"] = "Start",
            ["ui.hall.loading"] = "Loading…",
            ["ui.hall.version"] = "Registry {0}  |  {1} games",
            ["ui.hall.state.pending"] = "Pending",
            ["ui.hall.state.updatable"] = "Updatable",
            ["ui.hall.state.ready"] = "Ready",

            ["ui.sample.score"] = "Score  {0}",
            ["ui.sample.level"] = "Level {0}",
            ["ui.sample.hint"] = "Esc for menu · progress auto-saved",
            ["ui.sample.add"] = "Add 1",
            ["ui.sample.next"] = "Next Level",
            ["ui.sample.reset"] = "Reset",
            ["ui.sample.slot"] = "Slot {0}",
        };

        /// <summary>把默认文案登记进 Localization（幂等，可重复调用）。</summary>
        public static void Register()
        {
            foreach (var pair in Zh)
            {
                Localization.SetFallback(pair.Key, pair.Value);
            }

            Localization.SetTable("zh-CN", Zh);
            Localization.SetTable("en", En);
        }

        /// <summary>取文案（简写，等价于 Localization.Get）。</summary>
        public static string Get(string key) => Localization.Get(key);

        /// <summary>取带占位符的文案（{0}、{1}…）。</summary>
        public static string Format(string key, params object[] args)
        {
            var pattern = Localization.Get(key);
            try
            {
                return string.Format(pattern, args);
            }
            catch (System.FormatException)
            {
                return pattern;
            }
        }
    }
}
