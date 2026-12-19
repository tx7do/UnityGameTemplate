using System.Runtime.CompilerServices;

// 让 EditorTests 能访问 Main 的 internal 成员（GameUpdateManager.SwapInStaged 等构建期内部逻辑）
[assembly: InternalsVisibleTo("EditorTests")]
