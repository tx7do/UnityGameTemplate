using HybridCLR.Installer;
using UnityEditor;

namespace EditorTools
{
    /// <summary>
    /// 给批处理（CI / 命令行）用的 HybridCLR 安装与组合入口：
    /// 新机器 clone 完仓库后，一条命令完成「装 HybridCLR → 一键热更打包」，
    /// 不用打开编辑器点菜单。
    /// </summary>
    public static class HybridClrCliInstaller
    {
        /// <summary>
        /// 安装 HybridCLR 本机环境（已装则跳过）。对应菜单 HybridCLR/Installer… → Install。
        /// </summary>
        public static void Install()
        {
            var installer = new InstallerController();
            if (installer.HasInstalledHybridCLR())
            {
                UnityEngine.Debug.Log($"[HybridClrCli] HybridCLR 已安装（il2cpp_plus {installer.Il2cppPlusLocalVersion ?? "?"}），跳过");
                return;
            }

            UnityEngine.Debug.Log("[HybridClrCli] 开始安装 HybridCLR 本机环境（clone hybridclr + il2cpp_plus，几分钟）");
            installer.InstallDefaultHybridCLR();
            UnityEngine.Debug.Log("[HybridClrCli] 安装完成");
        }

        /// <summary>装 HybridCLR（需要时装）→ 一键热更打包。CI 全流程的固定入口。</summary>
        public static void InstallThenBuildHotUpdate()
        {
            Install();
            HotUpdateBuildEditor.BuildHotUpdatePackageCore(showDialogs: false);
        }
    }
}
