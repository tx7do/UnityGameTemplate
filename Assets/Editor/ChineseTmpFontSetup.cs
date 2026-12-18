using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

/// <summary>一次性：从 NotoSansSC-VF.ttf 生成动态 TMP 字体资产，并设为 TMP Settings 默认字体。</summary>
public static class ChineseTmpFontSetup
{
    private const string FontTtf = "Assets/TextMesh Pro/Fonts/NotoSansSC-Subset.ttf";
    private const string FontAssetPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/NotoSansSC SDF.asset";
    private const string SettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

    [MenuItem("Tools/TMP/生成中文字体资产")]
    public static void Generate()
    {
        var ttf = AssetDatabase.LoadAssetAtPath<Font>(FontTtf);
        if (ttf == null)
        {
            // 兼容老路径：子集字体不存在时退回全量字体
            ttf = AssetDatabase.LoadAssetAtPath<Font>("Assets/TextMesh Pro/Fonts/NotoSansSC-VF.ttf");
            if (ttf == null)
            {
                Debug.LogError("[ChineseTmpFontSetup] 找不到字体: " + FontTtf);
                return;
            }
        }

        var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (asset == null)
        {
            asset = TMP_FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (asset == null)
            {
                Debug.LogError("[ChineseTmpFontSetup] CreateFontAsset 失败");
                return;
            }

            asset.name = Path.GetFileNameWithoutExtension(FontAssetPath);
            AssetDatabase.CreateAsset(asset, FontAssetPath);

            // 子资产：图集纹理与材质
            if (asset.atlasTextures != null)
            {
                foreach (var tex in asset.atlasTextures)
                {
                    if (tex != null && !AssetDatabase.Contains(tex))
                        AssetDatabase.AddObjectToAsset(tex, asset);
                }
            }
            if (asset.material != null && !AssetDatabase.Contains(asset.material))
                AssetDatabase.AddObjectToAsset(asset.material, asset);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // 设为 TMP Settings 的默认字体
        var settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(SettingsPath);
        if (settings != null)
        {
            var so = new SerializedObject(settings);
            var prop = so.FindProperty("m_defaultFontAsset");
            prop.objectReferenceValue = asset;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[ChineseTmpFontSetup] 完成: {FontAssetPath}, default={(TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset.name : "null")}");
    }
}
