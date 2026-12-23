using Obfuz;
using Obfuz.EncryptionVM;
using UnityEngine;

/// <summary>
/// Obfuz 运行时初始化。
///
/// 热更 DLL 经过 Obfuz 混淆后，常量/字符串解密会调用
/// <c>EncryptionService&lt;DefaultStaticEncryptionScope&gt;</c> 等静态入口，
/// 这些入口依赖 <c>_encryptor</c>。Obfuz 不会自动赋值，必须在首个场景加载前
/// 用 <c>Resources/Obfuz/</c> 下的密钥文件创建 <see cref="GeneratedEncryptionVirtualMachine"/>。
///
/// 放在 Assets/Scripts 根目录（默认 Assembly-CSharp），因为
/// GeneratedEncryptionVirtualMachine 由 Obfuz 生成在默认程序集中，
/// 普通 asmdef 无法反向引用 Assembly-CSharp。
/// </summary>
public static class ObfuzStartup
{
    private const string StaticKeyResource = "Obfuz/defaultStaticSecretKey";
    private const string DynamicKeyResource = "Obfuz/defaultDynamicSecretKey";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    public static void Init()
    {
        if (EncryptionService<DefaultStaticEncryptionScope>.Encryptor != null &&
            EncryptionService<DefaultDynamicEncryptionScope>.Encryptor != null)
        {
            return;
        }

        var staticKey = LoadKey(StaticKeyResource);
        if (staticKey != null)
        {
            EncryptionService<DefaultStaticEncryptionScope>.Encryptor =
                new GeneratedEncryptionVirtualMachine(staticKey);
        }
        else
        {
            Debug.LogError($"[ObfuzStartup] 找不到静态密钥资源: {StaticKeyResource}");
        }

        var dynamicKey = LoadKey(DynamicKeyResource);
        if (dynamicKey != null)
        {
            EncryptionService<DefaultDynamicEncryptionScope>.Encryptor =
                new GeneratedEncryptionVirtualMachine(dynamicKey);
        }
        else
        {
            Debug.LogError($"[ObfuzStartup] 找不到动态密钥资源: {DynamicKeyResource}");
        }

        Debug.Log("[ObfuzStartup] Obfuz 加密虚拟机已初始化");
    }

    private static byte[] LoadKey(string resourcePath)
    {
        var asset = Resources.Load<TextAsset>(resourcePath);
        return asset != null ? asset.bytes : null;
    }
}
