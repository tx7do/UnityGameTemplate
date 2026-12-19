# Addressables 资源与源码加密

开源模板默认**关闭**加密，代码路径与未装插件完全一致（Provider 直接 `base.Provide` 透传）。
开启后，资源 Bundle 与热更 DLL 都会在构建期被原地加密。

密钥不入版本库。仓库里只有 `CryptoSettings.Sample.asset`，真实密钥的 `CryptoSettings.asset` 在 `.gitignore` 里。

## 快速开始

### 最小可用（加密 + 混淆）

1. 菜单 `AddressablesCrypto/1. 创建/选中 CryptoSettings`
2. 在 Inspector（或 `AddressablesCrypto/打开设置面板`）里勾上 `EnableEncryption`，点「随机」生成密钥
3. 点「挂载到所有 Group」
4. Addressables Settings → `Build and Play Mode Scripts` 里添加 `Encrypted Build Script` 并设为 Active
5. 勾上 `ObfuscateHotUpdateDlls`（想混淆热更 DLL 就勾，首次会装 Obfuz）
6. 走原来的 `HotUpdate/1. Build HotUpdate Package`

> 勾上 `ObfuscateHotUpdateDlls` 后，入口名也会参与混淆，
> 打包工具会把混淆名写进 `games.json` —— 别手改那份产物，见「入口名保护」。

### 再加一档密钥（按需）

- **随清单下发**：勾 `UseRegistryKey`。密钥由打包工具写进 `games.json` 的 `cryptoKey`，客户端自动应用。
- **服务端下发**：勾 `UseServerKey`，服务器放一个 `crypto.key`（或走登录接口注入）。
  见「密钥来源」里的两条接入路。
- **按版本轮换**：勾 `RotateKeyByVersion`。一次泄露只影响那个版本。

两档都开时按 `Server → Registry → Embedded` 顺序回落，弱的自动兜底。

## 配置项

| 字段 | 说明 |
|---|---|
| `EnableEncryption` | 总开关。关闭时全链路透传 |
| `EncryptBundles` | 加密 Addressables 产出的 Bundle 与 catalog |
| `EncryptHotUpdateDlls` | 加密热更 DLL（StreamingAssets 兜底 + 服务器输出） |
| `ObfuscateHotUpdateDlls` | 构建期用 Obfuz 混淆热更 DLL，见「混淆」 |
| `UseRegistryKey` | 启用随 `games.json` 下发的密钥，见「密钥来源」 |
| `UseServerKey` | 启用登录接口下发的密钥，见「密钥来源」 |
| `RotateKeyByVersion` | 按版本轮换密钥，一次泄露不毁全部 |
| `StripHeader` | 去掉自描述头，文件只留 9 字节（魔数+算法+salt） |
| `DetectDebugger` | 反调试检测（检测到打日志） |
| `AbortOnDebugger` | 检测到调试器时中断加载 |
| `QuietLogs` | 发布版静默日志（不泄露路径与内部结构） |
| `Key` | 密钥。留空则加密不生效 |
| `Algorithm` | `ICryptoProvider` 实现的全限定类型名。留空 = 内置 AES-CTR |

## 算法

默认 `AesCtrCryptoProvider`：AES-256-CTR，密钥经 PBKDF2-HMAC-SHA256 派生，每个文件带随机 salt。

### 密钥派生分两层（性能）

```
baseKey = key 去掉末尾 4 字节 fileSalt
AES key = PBKDF2-HMAC-SHA256(baseKey, salt = "ACRCTR" + 2 个 0, 20000 轮, 32 字节)   ← 按 baseKey 缓存
CTR counter = streamOffset / 16 + (uint)fileSalt                                      ← 每文件不同
```

- **PBKDF2 只跟密钥走、与文件无关**：同一批构建里几百个文件共用一次派生。
  派生结果按 `SHA-256(baseKey)` 缓存（LRU，上限 8 条，淘汰即清零）。
- **每文件的 salt 改由 CTR 计数器承担**：`counter` 起点整体错开 `fileSalt` 个块，
  同一密钥下不同文件的密钥流依然不同（否则就是流密码复用）。
- **为什么**：早先 salt 进 PBKDF2，导致每个文件的缓存键都不同、全不命中——
  一个小文件也要两万轮。实测 200 个 10 字节文件从 **912ms → 50ms**（见 `CryptoUnitTest`）。

> 旧派生（salt 进 PBKDF2、counter 从 0 起）的产物还在磁盘上（StreamingAssets 内置 DLL、
> 上一版服务器包）。解密端先按新方案解，**解出来不像 PE / UnityFS 时再用旧派生试一次**
> （`AesCtrCryptoProvider.TryTransformLegacy` / `CryptoRuntime.TryDecryptToBodyLegacy`）。
> 判据由调用方给：`HotUpdateLoader` 看 PE 的 `MZ`，`EncryptedAssetBundleProvider` 看 `UnityFS`。
> 新方案的产物解出来总是正常头，不会误触发；旧产物也能直接跑。

> 两者都是流式密码，已知明文都只能还原被覆盖的那段。差别在密钥流来源：
> 异或的密钥流 = `key` 循环 XOR 位置序列（位置序列只依赖偏移，与密钥无关，**攻击者自己就能算**）。
> 所以拿到一小段已知明文（Bundle 头的固定字节）就能反推出 key 循环，进而解出**全文**。
> AES-CTR 的密钥流由 AES 逐块生成，已知明文只能拿到那一块的密钥流，推不出下一块。
> 所以默认用 AES。`XorCryptoProvider` 仍保留，可在 `Algorithm` 里切回去（更省 CPU）。
>
> 实测见 `CryptoStrengthTest`：64 字节已知明文下，异或还原 200/200 字节，AES-CTR 还原 64/200。

要更强的强度，实现 `ICryptoProvider` 后在 `Algorithm` 里填类型名即可：

- 算法必须**对称且按块无关**（异或、AES-CTR 满足；CBC 不满足）
- 构建期与运行期必须用同一个实现，文件头里有算法标识，不一致会直接抛错
- 换算法后要重新构建全部 Bundle 与 DLL

> 加密只提高扒包成本，不防破解。真正的保护要靠混淆与密钥下发。

## 密钥来源（可组合）

客户端加密的命门从来不是算法，而是**密钥放在哪**。
硬编码进包的密钥，解包后 `strings` 一下就能看到——加密再强也白搭。
所以密钥来源做成可插拔，按优先级叠成一条链，弱的自动兜底：

| 来源 | 密钥在哪 | 强度 | 何时用 |
|---|---|---|---|
| `Server` | 登录接口下发，客户端不落盘 | 最强 | 有账号体系 |
| `Registry` | 随 `games.json` 下发 | 中 | 无账号体系 |
| `Embedded` | `CryptoSettings.Key`，随包发布 | 最低 | 开发期 / 单机 |

三者不是单选，而是**按优先级叠加**：

```
Server → Registry → Embedded
```

开启 `UseServerKey` 与 `UseRegistryKey` 后，登录成功就用登录下发的，
登录前自动回落到注册表密钥，两者都没拿到再用内嵌密钥。
代码路径完全一致，切换只是改配置里的开关。

**接入 Registry 密钥**是自动的：打包工具把密钥写进 `games.json` 的 `cryptoKey` 字段，
`GameBootstrap` 拿到清单后会调用 `CryptoSettings.ApplyRegistryKey(...)`。

**接入 Server 密钥**有两条路，按项目有没有账号体系选。

**路一：业务注入**（有登录系统的项目，推荐）

登录成功后直接调，密钥跟着账号走：

```csharp
CryptoKeyFetcher.SetKeyFromLogin(loginResponse.cryptoKey, accountId);
```

第二参数是可选的上下文（账号 id、会话 token），参与派生。
换账号密钥就变，且不需要发版。

**路二：内置拉取**（没有登录体系的项目）

`GameBootstrap` 在注册表就绪后、加载任何加密资源之前，会自动去服务器取：

```
{serverBaseUrl}/crypto.key
```

服务器根目录放一个纯文本文件，内容就是密钥原文（单行）。这样「改服务器就能换钥」，
不用发版。拉取失败不阻断流程——密钥来源链会自己回落到 Registry / Embedded。

开关就是 `CryptoSettings.UseServerKey`。两条路都写进 `ServerKeySource`，
之后由密钥来源链统一取用，代码路径完全一致。

**为什么 Server 档最强**：密钥不在包里、不在注册表里，客户端启动时才去问服务器拿。
攻击者要么抓包重放，要么打进客户端内存。而且换账号/换会话密钥就变——
抓一次只能解一个账号。

> 代价：多一次网络请求，且要处理「拉不到怎么办」。
> 拉不到就回落下一档，不会卡住启动。

**按版本轮换**（`RotateKeyByVersion`）：实际密钥 = `Hash(密钥 + 注册表 version)`。
这样某次抓到了密钥也只影响那一个版本。构建期与运行期都用同一个 version 派生，必然一致。

> 注意：`Registry` 密钥仍在启动时被下载到客户端，抓包可见，属于中等强度。
> 真要藏，用 `Server` 那一档。

## 清单签名

`games.json` 是明文清单，里面的 MD5 只防传输损坏——能改清单的人把 MD5 一起改掉就行。
签名把清单和「只有你有的私钥」绑在一起：客户端内置公钥，验签通过才认这份清单，
改一个字都过不了。

**开法（两条命令）：**

1. 菜单 `Game/清单签名/生成密钥对`——生成 2048 位 RSA 密钥对：
   私钥放 `HybridCLRData/Signing/registry-signing-key.xml`（HybridCLRData 已 gitignore，**私钥不入库**），
   公钥自动写进 HotUpdateConfig 资产
2. 把 HotUpdateConfig 的「清单签名 → 策略」设为：

| 策略 | 行为 |
|------|------|
| `Off` | 不验签（默认；清单可被篡改） |
| `Warn` | 验签失败只警告，照常用清单 |
| `Enforce` | 验不过就**拒收远程清单**，回落到随包内置的那份 |

只要私钥在打包机上，每次 `HotUpdate/1` 打包都会自动给两份 games.json 签名
（签名内容覆盖：版本、门禁、停服、去更新地址、密钥、每个游戏的入口/场景/DLL MD5）。

**注意两个前提：**

- `Enforce` 下，打包机上没有私钥会直接报错拒绝打包——那样打出来的清单会被自己的客户端拒收。
- 重新生成密钥对等于换锁：已安装的客户端里是旧公钥，`Enforce` 策略下会拒收新清单。换钥前先想清楚老版本。

`RegistrySignature.BuildPayload` 把清单拼成规范文本（字段顺序固定、控制字符转义）再签 RSA-SHA256；
签名本身存在清单的 `signature` 字段里，验签时先摘掉再拼文本。

## 入口名保护

`games.json` 是明文清单，里面写着入口类名 `HotUpdate.Home.GameMain` 和方法名 `Run`。
攻击者看一眼清单就知道该往哪打——哪怕 DLL 混淆了，入口名是固定的靶子。

做法：**入口名也参与混淆，清单里存混淆名**。

1. `GameMain` 不加 `ObfuzIgnore`，跟其它类型一样被改名
2. 构建期从 Obfuz 映射表读出混淆名（`ObfuzMappingReader`）
3. 写进 `games.json` 的 `entryClass` / `entryMethod` / `exitMethod`
4. 运行期容器按清单里的混淆名反射调用

实测效果：

```json
"entryClass": "$B.$b",
"entryMethod": "$F",
"exitMethod": "$g"
```

清单里再也看不到真名。

**注意两个前提**：

- 混淆名每次打包可能变，所以 `games.json` 必须和 DLL **同批产出**。
  打包工具本来就是连着的，这条自然满足。
- 没开混淆的项目查不到映射表，`ObfuzMappingReader` 原样返回，照常工作。

## 文件格式

两种布局，靠魔数区分，运行期自动识别：

| 格式 | 魔数 | 头长 | 内容 |
|---|---|---|---|
| 自描述（默认） | `ACR1` | 32 字节 | 魔数 + 算法 + salt + 长度 + 垃圾填充 |
| 紧凑（`StripHeader`） | `ACR2` | 9 字节 | 魔数 + 算法 + salt |

开启 `StripHeader` 后，文件里**没有长度等可利用的元数据**——攻击者拿到密文，
连「原文多长、用什么算法」都要自己试。代价是运行期不能再用长度做完整性校验，
换算法要全量重打。日常用默认的自描述格式即可。

**紧凑格式也保留了 salt**，而且每文件随机。salt 不能省：
流密码的密钥流只取决于密钥与偏移，同一密钥下所有文件若同 salt，
就都从同一个偏移开始 → 密钥流完全一样。两份密文异或即可消掉密钥流，
还原明文差异（流密码复用）。

> salt 的作用点变了（从「进 PBKDF2」变成「当 CTR 计数器偏移」），但**没被省掉**——
> 上面这条流密码复用的理由对新旧方案同样成立。

## 混淆

加密管「文件打不开」，混淆管「打开了也读不懂」。只加密不混淆，攻击者剥掉加密后
拿到的 DLL 符号完整、逻辑可读，改起来毫无门槛。所以两者要一起用。

勾上 `ObfuscateHotUpdateDlls` 后，`HotUpdateBuildEditor` 会在加密**之前**对热更 DLL 跑 Obfuz。
顺序不能反：先混淆后加密，混淆改变内容，MD5 也记在最后。

依赖：`Packages/manifest.json` 里已有 `com.code-philosophy.obfuz`。
首次使用会自动生成加密虚拟机代码与密钥文件（`Assets/Obfuz/`、`Assets/Resources/Obfuz/`），
这些产物**必须提交**，否则重新生成后旧包解不开。

注意 Obfuz 密钥（`Assets/Resources/Obfuz/*.bytes`）与 `ProjectSettings/Obfuz.asset` 会进仓库。
它们保护的是字符串与代码，不是文件本身，公开不致命；真要藏，就在正式项目里把它们加进 `.gitignore`
并另存一份私密副本。`CryptoSettings.asset`（真正的密钥）仍然默认忽略。

**入口名参与混淆**（见「入口名保护」）。容器按 `games.json` 里的混淆名反射调用，
清单里不再出现真名。不需要给入口加 `ObfuzIgnore` —— 加了反而把名字暴露了。

**但靠反射查找的名字仍要标 `ObfuzIgnore`。** 例如 `Type.GetType("...")`、
`GetField("...")` 这类硬编码字符串的反射，混淆改名后就找不到了：

```csharp
[Obfuz.ObfuzIgnore(Obfuz.ObfuzScope.TypeName | Obfuz.ObfuzScope.MethodName)]
```

`Obfuz.Runtime` 不参与混淆（它由 AOT 侧提供，混淆它会让所有引用方都要登记）。

**符号映射表不入库。** `Assets/Obfuz/SymbolObfus/symbol-mapping.xml` 是混淆前后的
名称对照表（800+ 条），入库等于把混淆白送人。它是 Obfuz 的输入（保证改名稳定），
不能删，已加进 `.gitignore`。

**重复混淆会自动跳过。** 混淆是原地覆盖源 DLL 的，而 HybridCLR 的编译输出目录
可能被重建。不做判重的话每打包一次就在已混淆的产物上再叠一层，类型名越滚越乱。
混淆器把产物哈希记在 `Library/Obfuz/hotupdate-obfuscated.md5`，内容没变就跳过。
构建期钩子依赖 `ProjectSettings/Obfuz.asset` 存在，缺失会在 AOT 裁剪阶段空引用，
`HotUpdateObfuscator.Prepare()` 会在流程最前面把它补齐并落盘。

## 密钥生命周期

`GetKeyBytes()` **每次返回副本**，调用方用完立刻 `Array.Clear`，不让明文密钥在托管堆上长期驻留。
各 `IKeySource` 内部持有的密钥也只在 `GetKeyBytes()` 时克隆一份出去，擦副本不会伤到来源。

这么做的原因：内存 dump 工具一扫就能在堆里搜出密钥字节，密钥驻留时间越短越好。
代价是每次加解密都克隆一次，可忽略。

## 完整性校验

下载时按 `games.json` 里的 MD5 校验过一遍，但那只管「刚下下来的」。
本地 `Data/games/{id}/dlls/` 下的 DLL 能被随手替换，所以**加载前再复验一次**：
`GameUpdateManager.VerifyLocal` 对不上就拒绝加载，让上层重新下载。

挡不住有心人（他能连注册表一起改），挡的是「随手替换」和「下载损坏」。

## 擦 PE 头

热更 DLL 解密后是一份完整 PE 映像，堆上留着 `MZ` + `PE\0\0` 特征，内存扫描器一扫就能揪出来。
`PeHeaderWiper` 把那 64 字节清零，扫描器就找不到「这里是一份 PE」。

**做法**：加载前 `GCHandle.Alloc(bytes, Pinned)` 钉住数组拿到地址，
`Assembly.Load` 之后清零那块内存的头部。

**一个反直觉的点**：不能用 `Marshal.GetHINSTANCE`。
`Assembly.Load(byte[])` 得到的是动态程序集，没有 OS 模块句柄，实测返回 `-1`。
必须自己钉住原数组拿地址。

**局限**：擦的是「我们传进去的那个数组」。`Assembly.Load` 会拷贝一份内部映像，
那份够不着（要写得写原生插件扫堆）。所以擦掉的是最容易被抓的那一份，不是全部。

## 反调试

`DetectDebugger` 开启后，加载热更 DLL 与 Bundle 前会检查是否挂着调试器：

- Editor / Mono：`Debugger.IsAttached`
- Android：读 `/proc/self/status` 的 `TracerPid`
- IL2CPP：`Debugger.IsAttached` 恒为 `false`，**真机上基本无效**

默认只打日志，勾上 `AbortOnDebugger` 才拒绝加载。

**定位**：尽力而为，不是安全边界。能挡住挂调试器慢慢看的人，挡不住有耐心的人
（他可以跳过检测、改配置，或者干脆不调试只 dump 内存）。

## 日志

日志里带路径、类名、密钥来源这些内部结构，发布版被人翻日志面板就能看出
「这里在做加密、密钥从哪来」。勾上 `QuietLogs` 后 `CryptoLog.Info` 静默，
错误与警告照常输出（出了问题还是要知道的）。

## 实现要点

**为什么不像常见做法那样继承 `FileStream` 重写 `Read`？**
`AssetBundle.LoadFromStreamAsync` 底层是 native 读流，托管 `Stream` 的 `Read` 重写不被调用，Android 上会拿到密文。
所以本插件走「整块读入 → 剥头 → 就地解密 → `LoadFromStreamAsync(MemoryStream)`」。
代价是 Bundle 会完整进内存一次，加载完成后清零。

**为什么不用 `LoadFromFile(path, crc, offset)` 跳过头部？**
实测过，`offset` 只是**跳过字节**，不会解密。正文在磁盘上是密文，Unity 按 `UnityFS` 解析直接失败
（`Unable to read header from archive file`）。
只有「头部垃圾 + 明文正文」才能纯 offset 加载，那样正文等于没加密。
所以头部保留只为让格式自描述与幂等，正文一律走解密。

**为什么必须关 CRC？**
加密改变了文件内容，catalog 里的 CRC 必然失配。挂载 Provider 时会自动关掉 `UseAssetBundleCrc`。

**文件格式**：`ACR1` + 算法标识 + 4 字节 salt + 4 字节原始长度 + 随机填充，头部固定 32 字节，其后为密文。
头部明文保留，便于自校验与幂等判断；剥掉头部后解密，得到的字节流与原始文件完全一致。

**幂等**：构建期加密会检查魔数，已加密的文件跳过，增量构建安全。

## 热更 DLL 的链路

`HotUpdateBuildEditor.EncryptPublishedDlls` 在注册表生成**之后**加密（对 StreamingAssets 内置兜底
与服务器输出两处的 DLL 原地加密），随后 `RefreshPublishedDllHashes` 会**按磁盘上的最终文件回填**
两份 games.json 里的 MD5 与大小——客户端下载校验的对象就是密文，两边永远一致。
（没有这一步的话，清单里记的就是加密前的哈希，一开加密下载校验就全挂，Editor 下还测不出来。）
最后 `HotUpdateSigning.SignPublishedRegistries` 给清单签名（生成过密钥对才会签）。

`HotUpdateLoader.ReadAndDecrypt` 在 `Assembly.Load` 前解密，
已下载的 DLL 与 StreamingAssets 兜底 DLL 走同一条解密路径。

`HotUpdateLoader.EnsureLoaded` 的完整顺序：

```
1. GameUpdateManager.VerifyLocal   ← 按 games.json 的 MD5 复验本地文件，坏文件回落 dlls.prev
2. DebuggerDetector.Check          ← 反调试（可选）
3. 逐个 DLL：ReadAndDecrypt        ← 读密文 → 剥头 → 解密 → 清零临时缓冲
4. GCHandle.Alloc(bytes, Pinned)   ← 钉住数组拿地址
5. Assembly.Load                   ← 加载
6. PeHeaderWiper.Wipe              ← 擦掉数组里的 PE 头
7. Array.Clear                     ← 清零原数组
```

第 4–6 步是「擦 PE 头」的实现，见下文。

**构建期顺序**（顺序不能颠倒）：

```
编译热更 DLL → Obfuz 混淆 → 拷贝并生成 games.json（记 MD5） → 加密 DLL → 按密文回填 MD5 → 签名清单
```

混淆必须早于加密（混淆改变内容）；MD5 必须记最终形态（密文），所以加密后统一回填；
清单签名放在回填之后，签的是最终内容。

## 商业项目建议

密钥最终一定在客户端里，静态写死只能防路人。按投入递增，本插件已经做到：

1. **算法用 AES-CTR**（默认即是）。异或的密钥流可被已知明文延展，拿到 Bundle 头就能解全文
2. **密钥服务端下发**（`UseServerKey`），密钥不落盘，换账号密钥就变
3. **混淆热更 DLL**（`ObfuscateHotUpdateDlls`），含字符串加密
4. **入口名参与混淆**，清单里不出现真名
5. **擦 PE 头、密钥即擦**，缩短内存里的明文窗口

再往上就是边际收益了，按需再加：

- 核心算法下沉到 C++ Native 插件（要维护三套平台原生库，模板里刻意没做）
- 白盒密码（把密钥融进算法里，工程量大、性能差）

## 自检

全部测试套件（退出码 0 = 通过）：

| 入口 | 验证什么 |
|---|---|
| `AddressablesCrypto.Editor.CryptoSmokeTest.Run` | 加解密往返、幂等、明文识别 |
| `AddressablesCrypto.Editor.CryptoStrengthTest.Run` | AES-CTR 与异或的强度对比 |
| `AddressablesCrypto.Editor.CryptoE2ETest.Run` | 端到端打包 → 解密 → 加载 |
| `AddressablesCrypto.Editor.CryptoUnitTest.Run` | 25 项单测：格式、边界、缓存上限、派生缓存命中（性能）、旧派生兼容 |
| `AddressablesCrypto.Editor.KeySourceTest.Run` | 三级密钥来源与回落 |
| `AddressablesCrypto.Editor.HardeningTest.Run` | 密钥副本隔离、擦 PE 头、反调试开关、MD5 复验 |
| `EditorTools.RegistryKeyE2ETest.Run` | 注册表密钥端到端（构建 → games.json → 运行期取钥） |
| `EditorTools.ObfuscateSmokeTest.Run` | 混淆生效、字符串被加密 |
| `EditorTools.VerifyDllTest.Run` | 混淆+加密的 DLL 能解密回有效 PE 并反射到入口 |
| `EditorTools.EntryNameTest.Run` | 入口名保护：清单存混淆名、按混淆名反射 |
| `EditorTests.RegistrySignatureTests` | 清单签名：签名/验签往返、篡改检测、JSON 往返 payload 稳定性、特殊字符转义 |

```bash
Unity.exe -batchmode -quit -projectPath <工程路径> \
  -executeMethod AddressablesCrypto.Editor.CryptoSmokeTest.Run
```

## 卸载

菜单 `AddressablesCrypto/3. 卸载`，然后把 Active Build Script 换回 `Packed Mode`。
已加密的旧产物需要重新构建。
