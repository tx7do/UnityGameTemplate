using System.Runtime.CompilerServices;

// 让 EditorTests 能访问 Editor 程序集的 internal 成员
// （HotUpdateBuildEditor.RefreshDllHashesIn / HotUpdateSigning.SignRegistryIn / HotUpdateLocalServer 等）
[assembly: InternalsVisibleTo("EditorTests")]
