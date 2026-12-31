# GoWind UBA Analytics Guide

This template integrates the **GoWind UBA** C# SDK under `Assets/Scripts/Common/Uba/` with a unified facade (`Common.Analytics.UbaAnalytics`).

## Configuration

1. In Unity, create `Assets/Resources/UbaConfig.asset` via **Assets → Create → Game → UBA Config**.
2. Fill in `endpoint`, `appId`, and `appSecret`, and check `enabled`.
3. When `Resources/UbaConfig.asset` is missing or disabled, all calls to `UbaAnalytics` safely no-op.

> Do **not** commit production `appSecret` values to source control.

## Usage (C#)

```csharp
using System.Collections.Generic;
using Common.Analytics;

UbaAnalytics.Identify(10001);
UbaAnalytics.Track("level_pass", new Dictionary<string, string> { { "stage", "1-1" } });
UbaAnalytics.ResetUser();
await UbaAnalytics.FlushAsync();
```

`GameBootstrap` automatically calls `UbaAnalytics.InitFromConfig(this)` on startup.
