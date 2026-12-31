# GoWind UBA 埋点接入指南

本模板已在 `Assets/Scripts/Common/Uba/` 集成 **GoWind UBA** C# SDK，并提供统一门面 `Common.Analytics.UbaAnalytics`。

## 配置方式

1. 在 Unity 中通过 **Assets → Create → Game → UBA Config** 创建 `Assets/Resources/UbaConfig.asset`。
2. 填写 `endpoint`、`appId`、`appSecret`，勾选 `enabled`。
3. 未创建或未启用 `UbaConfig.asset` 时，`UbaAnalytics` 所有调用自动降级为 no-op。

> 生产环境的 `appSecret` 请勿提交到版本库。

## 调用示例（C#）

```csharp
using System.Collections.Generic;
using Common.Analytics;

UbaAnalytics.Identify(10001);
UbaAnalytics.Track("level_pass", new Dictionary<string, string> { { "stage", "1-1" } });
UbaAnalytics.ResetUser();
await UbaAnalytics.FlushAsync();
```

`GameBootstrap` 启动时会自动调用 `UbaAnalytics.InitFromConfig(this)`。
