# Addressables Asset & Hot-Update DLL Encryption

Encryption is **disabled by default** (providers pass straight through to `base.Provide`). When enabled, both Addressables bundles and hot-update DLLs are encrypted in place during build.

Secrets are **not committed**. Only `CryptoSettings.Sample.asset` lives in git; `CryptoSettings.asset` and `symbol-mapping.xml` are gitignored.

## Quick Start

1. Menu **AddressablesCrypto / 1. Create / Select CryptoSettings**.
2. Enable `EnableEncryption` and generate a random key.
3. Click **Attach to All Groups**.
4. In Addressables Settings → *Build and Play Mode Scripts*, add **Encrypted Build Script** and set it active.
5. Optionally enable `ObfuscateHotUpdateDlls` (Obfuz obfuscation + string encryption).
6. Run **HotUpdate / 1. Build HotUpdate Package**.

## Key Configuration Fields

| Field | Description |
|---|---|
| `EnableEncryption` | Master toggle |
| `EncryptBundles` / `EncryptHotUpdateDlls` | Select targets to encrypt |
| `ObfuscateHotUpdateDlls` | Run Obfuz before encryption |
| `UseRegistryKey` / `UseServerKey` | Enable remote key delivery tiers |
| `RotateKeyByVersion` | Mix registry `version` into key derivation |
| `StripHeader` | Compact 9-byte header (`ACR2`) instead of 32-byte self-describing header (`ACR1`) |
| `DetectDebugger` / `AbortOnDebugger` | Best-effort debugger check |
| `QuietLogs` | Suppress internal paths/structure in release logs |
| `Algorithm` | `ICryptoProvider` type name (blank = built-in `AesCtrCryptoProvider`) |

## Algorithm & 2-Layer Key Derivation

Default: **AES-256-CTR** with PBKDF2-HMAC-SHA256 (20,000 iterations, LRU-cached by `SHA-256(baseKey)`) and per-file random `fileSalt` applied as a CTR counter offset so every file uses a distinct keystream without paying PBKDF2 cost per file.

Legacy derivation fallback (`TryTransformLegacy`) remains supported so older bundles/DLLs stay readable.

## 3-Tier Key Delivery

```text
Server → Registry → Embedded
```

1. **Server** (strongest): inject via `CryptoKeyFetcher.SetKeyFromLogin(key, accountId)` after login, or serve `{serverBaseUrl}/crypto.key`.
2. **Registry** (medium): `games.json` → `cryptoKey`.
3. **Embedded** (lowest): `CryptoSettings.Key` (dev/offline fallback).

## Manifest Signing (RSA-SHA256)

1. Menu **Game / Manifest Signing / Generate Keypair** — writes private key to `HybridCLRData/Signing/registry-signing-key.xml` (gitignored) and embeds public key in `HotUpdateConfig`.
2. Set policy to `Off`, `Warn`, or `Enforce`. Under `Enforce`, missing private keys fail the build and invalid remote manifests fall back to the bundled manifest.

## Entry-Name Protection & Obfuscation

When `ObfuscateHotUpdateDlls` is enabled:
- Obfuscation always runs **before** encryption; MD5 hashes are backfilled **after** encryption; signing runs **last**.
- `GameMain` is obfuscated too — `ObfuzMappingReader` writes obfuscated `entryClass` / `entryMethod` / `exitMethod` into `games.json`.
- Always deploy `games.json` and hot-update DLLs from the **same build batch**.
- Mark reflection targets with `[Obfuz.ObfuzIgnore(...)]`.

## Memory & Integrity Hardening

- `GetKeyBytes()` returns copies cleared immediately after use via `Array.Clear`.
- `GameUpdateManager.VerifyLocal` re-verifies local DLL MD5 hashes before loading (falling back to `dlls.prev/`).
- `PeHeaderWiper` zeroes the pinned byte array's PE header immediately after `Assembly.Load`.
- Bundles decrypt into memory and load via `LoadFromStreamAsync(MemoryStream)` with `UseAssetBundleCrc` disabled.

## Self-Check Suites

- `AddressablesCrypto.Editor.CryptoSmokeTest.Run`
- `AddressablesCrypto.Editor.CryptoStrengthTest.Run`
- `AddressablesCrypto.Editor.CryptoE2ETest.Run`
