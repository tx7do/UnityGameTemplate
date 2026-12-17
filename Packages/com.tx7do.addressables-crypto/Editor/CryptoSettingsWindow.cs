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
