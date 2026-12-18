using UnityEditor;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 加密设置面板：状态一目了然，密钥默认脱敏显示。
    /// </summary>
    public class CryptoSettingsWindow : EditorWindow
    {
        private CryptoSettings _settings;

        private bool _showKey;

        private Vector2 _scroll;

        private void OnEnable()
        {
            _settings = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("Addressables Crypto", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "密钥不入版本库。CryptoSettings.asset 应加入 .gitignore，仓库只保留 Sample。",
                MessageType.Info);

            EditorGUILayout.Space();

            if (_settings == null)
            {
                EditorGUILayout.HelpBox("尚未创建配置。", MessageType.Warning);
                if (GUILayout.Button("创建 CryptoSettings"))
                {
                    CryptoEditorMenu.CreateOrSelectSettings();
                    _settings = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
                }

                EditorGUILayout.EndScrollView();
                return;
            }

            var so = new SerializedObject(_settings);
            so.Update();

            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.EnableEncryption)));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.EncryptBundles)));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.EncryptHotUpdateDlls)));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("密钥", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                var keyProp = so.FindProperty(nameof(CryptoSettings.Key));
                if (_showKey)
                {
                    EditorGUILayout.PropertyField(keyProp, GUIContent.none);
                }
                else
                {
                    var masked = string.IsNullOrEmpty(keyProp.stringValue)
                        ? ""
                        : new string('•', Mathf.Min(keyProp.stringValue.Length, 32));
                    EditorGUILayout.LabelField(masked, EditorStyles.textField);
                }

                if (GUILayout.Button(_showKey ? "隐藏" : "显示", GUILayout.Width(48)))
                {
                    _showKey = !_showKey;
                }

                if (GUILayout.Button("随机", GUILayout.Width(48)))
                {
                    keyProp.stringValue = System.Guid.NewGuid().ToString("N");
                }
            }

            if (string.IsNullOrEmpty(_settings.Key))
            {
                EditorGUILayout.HelpBox("密钥为空，加密不会生效。", MessageType.Warning);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("密钥来源（可叠加，强的优先）", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.UseServerKey)),
                new GUIContent("登录下发（最强）", "业务侧登录成功后调 ServerKeySource.SetKey 注入"));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.UseRegistryKey)),
                new GUIContent("随注册表下发", "密钥写进 games.json，改服务器即可换钥"));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.RotateKeyByVersion)),
                new GUIContent("按版本轮换", "实际密钥 = Hash(密钥 + 版本)，一次泄露不毁全部"));
            EditorGUILayout.HelpBox(
                "始终保留「内嵌密钥」作为兜底：上面两个来源都拿不到时会回落到 Key 字段。",
                MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("文件格式", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.StripHeader)),
                new GUIContent("去掉自描述头", "文件里只剩 9 字节（魔数+算法+salt），不写长度；换算法需全量重打"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("反调试", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.DetectDebugger)),
                new GUIContent("检测调试器", "检测到调试器时打日志；IL2CPP 下 Debugger.IsAttached 恒为 false"));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.AbortOnDebugger)),
                new GUIContent("检测到即中断加载", "默认只打日志，勾上后拒绝加载"));
            EditorGUILayout.HelpBox(
                "尽力而为，不是安全边界：能挡住挂调试器慢慢看的人，挡不住有耐心的人。",
                MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("日志", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(so.FindProperty(nameof(CryptoSettings.QuietLogs)),
                new GUIContent("发布版静默日志", "关掉加载/解密相关日志，避免泄露路径与内部结构"));

            var algoProp = so.FindProperty(nameof(CryptoSettings.Algorithm));
            EditorGUILayout.PropertyField(algoProp, new GUIContent("算法类型（留空=内置 AES-CTR）"));

            // 常用算法快捷填充，省得手敲类型全名
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("AES-CTR（推荐）"))
            {
                algoProp.stringValue = typeof(AesCtrCryptoProvider).FullName;
            }

            if (GUILayout.Button("异或（兼容旧产物）"))
            {
                algoProp.stringValue = typeof(XorCryptoProvider).FullName;
            }

            EditorGUILayout.EndHorizontal();

            if (so.ApplyModifiedProperties())
            {
                // 运行期读 Resources 副本，改动后立即同步，否则改了等于没改
                CryptoEditorMenu.SyncToResources();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("挂载", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("挂载到所有 Group"))
                {
                    CryptoEditorMenu.AttachProvider();
                }

                if (GUILayout.Button("还原为原生 Provider"))
                {
                    CryptoEditorMenu.DetachProvider();
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("热更 DLL", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("加密 StreamingAssets DLL"))
                {
                    CryptoEditorMenu.EncryptStreamingDlls();
                }

                if (GUILayout.Button("全部解密（调试）"))
                {
                    CryptoEditorMenu.DecryptAll();
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "构建资源时请使用 Active Build Script = Encrypted Build Script，\n" +
                "否则 Bundle 不会被加密。",
                MessageType.None);

            EditorGUILayout.EndScrollView();
        }
    }
}
