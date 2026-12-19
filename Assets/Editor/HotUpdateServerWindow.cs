using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 本地热更服务器窗口（菜单 Game/本地热更服务器）：启停、端口、局域网访问、自动启动、请求日志。
    /// 实现（TcpListener serve ServerOutput）在 <see cref="HotUpdateLocalServer"/>，窗口只管交互。
    /// </summary>
    public class HotUpdateServerWindow : EditorWindow
    {
        private int _portField;
        private Vector2 _scroll;

        [MenuItem("Game/本地热更服务器", priority = 11)]
        public static void Open()
        {
            var window = GetWindow<HotUpdateServerWindow>("本地热更服务器");
            window.minSize = new Vector2(440f, 300f);
        }

        private void OnEnable()
        {
            _portField = HotUpdateLocalServer.SavedPort;
            HotUpdateLocalServer.StateChanged += Repaint;
        }

        private void OnDisable()
        {
            HotUpdateLocalServer.StateChanged -= Repaint;
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (HotUpdateLocalServer.IsRunning)
                {
                    if (GUILayout.Button("停止", EditorStyles.toolbarButton, GUILayout.Width(80)))
                    {
                        HotUpdateLocalServer.Stop();
                    }

                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"运行中 · 端口 {HotUpdateLocalServer.Port}", EditorStyles.toolbarButton);
                }
                else
                {
                    if (GUILayout.Button("启动", EditorStyles.toolbarButton, GUILayout.Width(80)))
                    {
                        HotUpdateLocalServer.SavedPort = _portField;
                        HotUpdateLocalServer.StartWithSavedSettings();
                    }

                    GUILayout.FlexibleSpace();
                    GUILayout.Label("已停止", EditorStyles.toolbarButton);
                }
            }

            EditorGUILayout.Space(6);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("端口");
                var parsed = EditorGUILayout.IntField(_portField);
                _portField = Mathf.Clamp(parsed, 1024, 65535);
            }

            using (var check = new EditorGUI.ChangeCheckScope())
            {
                var lan = EditorGUILayout.ToggleLeft(
                    new GUIContent("允许局域网访问（真机调试用）",
                        "绑定 0.0.0.0 而不是 127.0.0.1。手机连电脑 IP 才能访问；别在不可信网络里开。"),
                    HotUpdateLocalServer.AllowLan);
                if (check.changed)
                {
                    HotUpdateLocalServer.AllowLan = lan;
                }
            }

            using (var check = new EditorGUI.ChangeCheckScope())
            {
                var auto = EditorGUILayout.ToggleLeft(
                    new GUIContent("进入 Play 时自动启动", "没在运行时，一进 Play 就按上面的端口设置拉起来；退出 Play 自动停。"),
                    HotUpdateLocalServer.AutoStartEnabled);
                if (check.changed)
                {
                    HotUpdateLocalServer.AutoStartEnabled = auto;
                }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("服务目录", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(HotUpdateLocalServer.ServeDir, EditorStyles.wordWrappedMiniLabel);
            if (!Directory.Exists(HotUpdateLocalServer.ServeDir))
            {
                EditorGUILayout.HelpBox("目录还不存在：先执行 HotUpdate/1. Build HotUpdate Package。", MessageType.Warning);
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("访问地址", EditorStyles.boldLabel);
            if (HotUpdateLocalServer.IsRunning)
            {
                EditorGUILayout.LabelField("本机:  ", HotUpdateLocalServer.LocalUrl);
                if (HotUpdateLocalServer.AllowLan)
                {
                    EditorGUILayout.LabelField("局域网:", HotUpdateLocalServer.LanUrl);
                }
            }
            else
            {
                EditorGUILayout.LabelField("（未运行）", EditorStyles.centeredGreyMiniLabel);
            }

            if (!string.IsNullOrEmpty(HotUpdateLocalServer.LastError))
            {
                EditorGUILayout.HelpBox(HotUpdateLocalServer.LastError, MessageType.Warning);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("请求日志（最近 200 条）", EditorStyles.boldLabel);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            var log = HotUpdateLocalServer.GetLog();
            for (var i = log.Count - 1; i >= 0; i--)
            {
                EditorGUILayout.LabelField(log[i], EditorStyles.miniLabel);
            }

            if (log.Count == 0)
            {
                GUILayout.Label("还没有请求", EditorStyles.centeredGreyMiniLabel);
            }

            GUILayout.EndScrollView();
        }
    }
}
