#!/usr/bin/env python3
"""新建一个子游戏：生成热更程序集、入口类、入口场景占位与资源目录，并登记到 games.json。

用法:
    python tools/new_game.py <gameId> [显示名]

之后在 Unity 里：
  1. 打开 Assets/AddressableAssets/Games/<gameId>/Scenes/Main.unity 搭场景
  2. 菜单 HotUpdate/1 + Addressables/2 打包
  3. 菜单 Tools/Addressables/把新场景加入默认组（登记场景为 Addressable）

脚本同时会在 Assets/Editor/GameScenes.json 里登记新场景（见该文件注释），
「把新场景加入默认组」菜单读它来批量登记，所以登记后无需手动拖 AssetGroup。
"""

import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# 场景登记表：GameScenesEditor 读它把场景登记为 Addressable（地址 + label）。
# 新游戏由本脚本追加；已有场景（main）的地址/label 见仓库里这份文件。
SCENES_REGISTRY = os.path.join("Assets", "Editor", "GameScenes.json")


def register_scene(game_id: str, scene_address: str, label: str) -> None:
    """把新场景登记到 GameScenes.json（幂等）。"""
    path = os.path.join(ROOT, SCENES_REGISTRY)
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            data = json.load(f)
    else:
        data = {"scenes": []}

    scenes = data.setdefault("scenes", [])
    if any(item.get("address") == scene_address for item in scenes):
        print(f"  场景已登记（跳过）: {scene_address}")
        return

    scenes.append({"address": scene_address, "label": label})
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=4)
        f.write("\n")
    print(f"  已登记场景: {scene_address} (label={label}) → {SCENES_REGISTRY}")

ASMDEF_TEMPLATE = """{{
    "name": "Hot.Game.{pascal}",
    "rootNamespace": "",
    "references": [
        "Common",
        "HotUpdate",
        "Unity.Addressables",
        "Unity.ResourceManager",
        "Unity.TextMeshPro"
    ],
    "includePlatforms": [],
    "excludePlatforms": [],
    "allowUnsafeCode": false,
    "overrideReferences": false,
    "precompiledReferences": [],
    "autoReferenced": false,
    "defineConstraints": [],
    "versionDefines": [],
    "noEngineReferences": false
}}
"""

ENTRY_TEMPLATE = """using HotUpdate.Game;
using UnityEngine;

namespace Hot.Game.{pascal}
{{
    /// <summary>{display} 的游戏入口（games.json 的 entryClass/entryMethod 指向这里）。</summary>
    public static class GameEntry
    {{
        public static void Run()
        {{
            Debug.Log("[{pascal}] 进入游戏");

            // 返回大厅 / 退出：按 Esc（换成自己的返回逻辑）
            // GameMain.ReturnToHall();

            // 示例：订阅事件（EventBus 类型安全，退出时 GameMain.Exit 会自动 Clear）
            // EventBus.Subscribe<int>(OnScore);
            // 示例：创建对象池（子弹/特效/飘字）
            // var pool = new GameObjectPool(prefab, prewarm: 10);
            // 示例：UI 淡入
            // Tween.FadeTo(canvasGroup, 1f, 0.2f);
        }}

        public static void Exit()
        {{
            Debug.Log("[{pascal}] 退出游戏");
        }}
    }}
}}
"""

SCENE_TEMPLATE = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!29 &1
OcclusionCullingSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 2
  m_OcclusionBakeSettings:
    smallestOccluder: 5
    smallestHole: 0.25
    backfaceThreshold: 100
  m_SceneGUID: 00000000000000000000000000000000
  m_OcclusionCullingData: {fileID: 0}
--- !u!104 &2
RenderSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 10
  m_Fog: 0
  m_FogColor: {r: 0.5, g: 0.5, b: 0.5, a: 1}
  m_FogMode: 3
  m_FogDensity: 0.01
  m_LinearFogStart: 0
  m_LinearFogEnd: 300
  m_AmbientSkyColor: {r: 0.212, g: 0.227, b: 0.259, a: 1}
  m_AmbientEquatorColor: {r: 0.114, g: 0.125, b: 0.133, a: 1}
  m_AmbientGroundColor: {r: 0.047, g: 0.043, b: 0.035, a: 1}
  m_AmbientIntensity: 1
  m_AmbientMode: 3
  m_SubtractiveShadowColor: {r: 0.42, g: 0.478, b: 0.627, a: 1}
  m_SkyboxMaterial: {fileID: 0}
  m_HaloStrength: 0.5
  m_FlareStrength: 1
  m_FlareFadeSpeed: 3
  m_HaloTexture: {fileID: 0}
  m_SpotCookie: {fileID: 10001, guid: 0000000000000000f000000000000000, type: 0}
  m_DefaultReflectionMode: 0
  m_DefaultReflectionResolution: 128
  m_ReflectionBounces: 1
  m_ReflectionIntensity: 1
  m_CustomReflection: {fileID: 0}
  m_Sun: {fileID: 0}
  m_UseRadianceAmbientProbe: 0
--- !u!157 &3
LightmapSettings:
  m_ObjectHideFlags: 0
  serializedVersion: 12
  m_GIWorkflowMode: 1
  m_GISettings:
    serializedVersion: 2
    m_BounceScale: 1
    m_IndirectOutputScale: 1
    m_AlbedoBoost: 1
    m_EnvironmentLightingMode: 0
    m_EnableBakedLightmaps: 1
    m_EnableRealtimeLightmaps: 0
  m_LightmapEditorSettings:
    serializedVersion: 12
    m_Resolution: 2
    m_BakeResolution: 40
    m_AtlasSize: 1024
    m_AO: 0
    m_AOMaxDistance: 1
    m_CompAOExponent: 1
    m_CompAOExponentDirect: 0
    m_ExtractAmbientOcclusion: 0
    m_Padding: 2
    m_LightmapParameters: {fileID: 0}
    m_LightmapsBakeMode: 1
    m_TextureCompression: 1
    m_ReflectionCompression: 2
    m_MixedBakeMode: 2
    m_BakeBackend: 1
    m_PVRSampling: 1
    m_PVRDirectSampleCount: 32
    m_PVRSampleCount: 512
    m_PVRBounces: 2
    m_PVREnvironmentSampleCount: 256
    m_PVREnvironmentReferencePointCount: 2048
    m_PVRFilteringMode: 1
    m_PVRDenoiserTypeDirect: 1
    m_PVRDenoiserTypeIndirect: 1
    m_PVRDenoiserTypeAO: 1
    m_PVRFilterTypeDirect: 0
    m_PVRFilterTypeIndirect: 0
    m_PVRFilterTypeAO: 0
    m_PVREnvironmentMIS: 1
    m_PVRCulling: 1
    m_PVRFilteringGaussRadiusDirect: 1
    m_PVRFilteringGaussRadiusIndirect: 5
    m_PVRFilteringGaussRadiusAO: 2
    m_PVRFilteringAtrousPositionSigmaDirect: 0.5
    m_PVRFilteringAtrousPositionSigmaIndirect: 2
    m_PVRFilteringAtrousPositionSigmaAO: 1
    m_ExportTrainingData: 0
    m_TrainingDataDestination: TrainingData
    m_LightProbeSampleCountMultiplier: 4
  m_LightingDataAsset: {fileID: 0}
  m_LightingSettings: {fileID: 0}
--- !u!196 &4
NavMeshSettings:
  serializedVersion: 2
  m_ObjectHideFlags: 0
  m_BuildSettings:
    serializedVersion: 3
    agentTypeID: 0
    agentRadius: 0.5
    agentHeight: 2
    agentSlope: 45
    agentClimb: 0.4
    ledgeDropHeight: 0
    maxJumpAcrossDistance: 0
    minRegionArea: 2
    manualCellSize: 0
    cellSize: 0.16666667
    manualTileSize: 0
    tileSize: 256
    buildHeightMesh: 0
    maxJobWorkers: 0
    preserveTilesOutsideBounds: 0
    debug:
      m_Flags: 0
  m_NavMeshData: {fileID: 0}
--- !u!1 &100000
GameObject:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  serializedVersion: 6
  m_Component:
  - component: {fileID: 100003}
  - component: {fileID: 100001}
  - component: {fileID: 100002}
  m_Layer: 0
  m_Name: Main Camera
  m_TagString: MainCamera
  m_Icon: {fileID: 0}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
--- !u!20 &100001
Camera:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 100000}
  m_Enabled: 1
  serializedVersion: 2
  m_ClearFlags: 1
  m_BackGroundColor: {r: 0.192, g: 0.302, b: 0.475, a: 1}
  m_projectionMatrixMode: 1
  m_GateFitMode: 2
  m_FOVAxisMode: 0
  m_SensorSize: {x: 36, y: 24}
  m_LensShift: {x: 0, y: 0}
  m_FocalLength: 50
  m_NormalizedViewPortRect:
    serializedVersion: 2
    x: 0
    y: 0
    width: 1
    height: 1
  near clip plane: 0.3
  far clip plane: 1000
  field of view: 60
  orthographic: 0
  orthographic size: 5
  m_Depth: -1
  m_CullingMask:
    serializedVersion: 2
    m_Bits: 4294967295
  m_RenderingPath: -1
  m_TargetTexture: {fileID: 0}
  m_TargetDisplay: 0
  m_TargetEye: 3
  m_HDR: 1
  m_AllowMSAA: 1
  m_AllowDynamicResolution: 0
  m_ForceIntoRT: 0
  m_OcclusionCulling: 1
  m_StereoConvergence: 10
  m_StereoSeparation: 0.022
--- !u!81 &100002
AudioListener:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 100000}
  m_Enabled: 1
--- !u!4 &100003
Transform:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 100000}
  serializedVersion: 2
  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
  m_LocalPosition: {x: 0, y: 0, z: -10}
  m_LocalScale: {x: 1, y: 1, z: 1}
  m_ConstrainProportionsScale: 0
  m_Children: []
  m_Father: {fileID: 0}
  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}
--- !u!1660057539 &9223372036854775807
SceneRoots:
  m_ObjectHideFlags: 0
  m_Roots:
  - {fileID: 100003}
"""


def pascal(game_id: str) -> str:
    return "".join(part.capitalize() for part in game_id.replace("-", "_").split("_"))


def write(path: str, content: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if os.path.exists(path):
        print(f"  跳过（已存在）: {os.path.relpath(path, ROOT)}")
        return
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(content)
    print(f"  创建: {os.path.relpath(path, ROOT)}")


def main() -> int:
    if len(sys.argv) < 2:
        print(__doc__)
        return 1

    game_id = sys.argv[1].strip().lower()
    display = sys.argv[2].strip() if len(sys.argv) > 2 else game_id
    name = pascal(game_id)
    asm = f"Hot.Game.{name}"

    print(f"新建游戏 {game_id} ({display}) → 程序集 {asm}")

    write(
        os.path.join(ROOT, "Assets", "Scripts", "HotUpdate", "Games", name, f"{asm}.asmdef"),
        ASMDEF_TEMPLATE.format(pascal=name),
    )
    write(
        os.path.join(ROOT, "Assets", "Scripts", "HotUpdate", "Games", name, "GameEntry.cs"),
        ENTRY_TEMPLATE.format(pascal=name, display=display),
    )
    write(
        os.path.join(ROOT, "Assets", "AddressableAssets", "Games", game_id, "Scenes", "Main.unity"),
        SCENE_TEMPLATE,
    )
    register_scene(game_id, f"games/{game_id}/Scenes/Main", f"games/{game_id}")
    os.makedirs(os.path.join(ROOT, "Assets", "AddressableAssets", "Games", game_id, "Prefabs"), exist_ok=True)
    os.makedirs(os.path.join(ROOT, "Assets", "AddressableAssets", "Games", game_id, "Audio"), exist_ok=True)

    games_path = os.path.join(ROOT, "Assets", "HotUpdate", "games.json")
    with open(games_path, encoding="utf-8") as f:
        manifest = json.load(f)

    if any(g.get("id") == game_id for g in manifest.get("games", [])):
        print(f"games.json 已有 {game_id}，跳过登记")
    else:
        manifest.setdefault("games", []).append(
            {
                "id": game_id,
                "name": display,
                "dlls": ["Hot.Game.Shared.dll", f"{asm}.dll"],
                "entryAssembly": asm,
                "entryClass": f"Hot.Game.{name}.GameEntry",
                "entryMethod": "Run",
                "exitMethod": "Exit",
                "scene": f"games/{game_id}/Scenes/Main",
                "label": f"games/{game_id}",
            }
        )
        with open(games_path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(manifest, f, ensure_ascii=False, indent=4)
            f.write("\n")
        print("  已登记到 Assets/HotUpdate/games.json")

    print("\n下一步：")
    print(f"  1. 在 Unity 中打开 Assets/AddressableAssets/Games/{game_id}/Scenes/Main.unity 搭场景")
    print("  2. 菜单 Tools/Addressables/把新场景加入默认组（登记为 Addressable）")
    print("  3. 菜单 HotUpdate/1. Build HotUpdate Package")
    print("  4. 菜单 HotUpdate/Addressables/2. Build Addressables")
    return 0


if __name__ == "__main__":
    sys.exit(main())
