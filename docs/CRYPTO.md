# Addressables 资源与源码加密

开源模板默认**关闭**加密，代码路径与未装插件完全一致（Provider 直接 `base.Provide` 透传）。
开启后，资源 Bundle 与热更 DLL 都会在构建期被原地加密。

密钥不入版本库。仓库里只有 `CryptoSettings.Sample.asset`，真实密钥的 `CryptoSettings.asset` 在 `.gitignore` 里。

## 快速开始

1. 菜单 `AddressablesCrypto/1. 创建/选中 CryptoSettings`
2. 在 Inspector（或 `AddressablesCrypto/打开设置面板`）里勾上 `EnableEncryption`，点「随机」生成密钥
3. 点「挂载到所有 Group」
4. Addressables Settings → `Build and Play Mode Scripts` 里添加 `Encrypted Build Script` 并设为 Active
5. 走原来的 `HotUpdate/1. Build HotUpdate Package`

## 配置项

| 字段 | 说明 |
|---|---|
| `EnableEncryption` | 总开关。关闭时全链路透传 |
| `EncryptBundles` | 加密 Addressables 产出的 Bundle 与 catalog |
| `EncryptHotUpdateDlls` | 加密热更 DLL（StreamingAssets 兜底 + 服务器输出） |
| `ObfuscateHotUpdateDlls` | 构建期用 Obfuz 混淆热更 DLL，见「混淆」 |
| `Key` | 密钥。留空则加密不生效 |
| `Algorithm` | `ICryptoProvider` 实现的全限定类型名。留空 = 内置 AES-CTR |

## 算法

默认 `AesCtrCryptoProvider`：AES-256-CTR，密钥经 PBKDF2-HMAC-SHA256 派生，每个文件带随机 salt。

> 两者都是流式密码，已知明文都只能还原被覆盖的那段。差别在密钥流来源：
> 异或的密钥流是密钥本身循环，**密钥一泄露等于全泄**；AES 的密钥流由 AES 生成，密钥不可反推。
> 所以默认用 AES。`XorCryptoProvider` 仍保留，可在 `Algorithm` 里切回去（更省 CPU）。

要更强的强度，实现 `ICryptoProvider` 后在 `Algorithm` 里填类型名即可：

- 算法必须**对称且按块无关**（异或、AES-CTR 满足；CBC 不满足）
- 构建期与运行期必须用同一个实现，文件头里有算法标识，不一致会直接抛错
- 换算法后要重新构建全部 Bundle 与 DLL

> 加密只提高扒包成本，不防破解。真正的保护要靠混淆与密钥下发。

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

**入口必须保留符号。** 容器按全名反射调用 `games.json` 里的 `entryClass/entryMethod`，
混淆会改名。所以热更入口类型要标：

```csharp
[Obfuz.ObfuzIgnore(Obfuz.ObfuzScope.TypeName | Obfuz.ObfuzScope.MethodName)]
public static class GameMain
```

方法体照常混淆，不影响保护强度。同理，任何靠 `Type.GetType` / 反射查找的名字都要标。

`Obfuz.Runtime` 不参与混淆（它由 AOT 侧提供，混淆它会让所有引用方都要登记）。
构建期钩子依赖 `ProjectSettings/Obfuz.asset` 存在，缺失会在 AOT 裁剪阶段空引用，
`HotUpdateObfuscator.Prepare()` 会在流程最前面把它补齐并落盘。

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

`HotUpdateBuildEditor.EncryptPublishedDlls` 在 MD5 写入注册表**之后**加密，
所以 `games.json` 里的 MD5 记的是密文，与服务器上的文件一致，下载校验不受影响。

`HotUpdateLoader.ReadAndDecrypt` 在 `Assembly.Load` 前解密，
已下载的 DLL 与 StreamingAssets 兜底 DLL 走同一条路径。

## 商业项目建议

密钥最终一定在客户端里，静态写死只能防路人。想提高强度，按投入递增：

1. 密钥改由服务端下发（挂在已有的 `GameUpdateManager` 配置拉取流程上），本地做一次派生
2. 核心算法下沉到 C++ Native 插件，或上 `Obfuz` 混淆

## 自检

```
Unity.exe -batchmode -quit -projectPath <工程路径> -executeMethod AddressablesCrypto.Editor.CryptoSmokeTest.Run
```
验证加解密往返、幂等、明文识别。退出码 0 = 通过。

## 卸载

菜单 `AddressablesCrypto/3. 卸载`，然后把 Active Build Script 换回 `Packed Mode`。
已加密的旧产物需要重新构建。
