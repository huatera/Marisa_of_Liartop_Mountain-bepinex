using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneViewerMod
{
    /// <summary>
    /// 场景查看器 v7 — MonoBehaviour 轮询，兼容 IL2CPP
    /// 
    /// 操作方式（游戏内按键）：
    ///   F11       = 打开/关闭浏览器
    ///   ↑ / ↓     = 上下移动选中
    ///   → (右)    = 展开当前节点
    ///   ← (左)    = 折叠当前节点
    ///   Space     = 切换选中物体的激活状态
    ///   F5        = 刷新列表
    ///   
    /// 所有输出到 BepInEx 控制台。
    /// </summary>
    [BepInPlugin("com.scene.viewer", "Scene Viewer IL2CPP", "7.0.0")]
    public class SceneViewerPlugin : BasePlugin
    {
        // 修改后
        internal static ManualLogSource PluginLog = null!; // 这里的 null! 也是强制不为空的意思

        public override void Load()
        {
        try { System.Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            PluginLog = Log;
            // 用 AddComponent 而不是 Harmony，确保 IL2CPP 下每帧都能跑
            AddComponent<SceneBrowserComponent>();
            Log.LogInfo("[SceneViewer v7] Console browser mode. Press F11 to toggle.");
        }
    }

    public class SceneBrowserComponent : MonoBehaviour
    {
        // 状态
        private bool _active = false;
        private List<NodeEntry> _flatList = new List<NodeEntry>();
        private int _cursor = 0;
        private HashSet<int> _expanded = new HashSet<int>();
        private bool _needRefresh = true;

        private struct NodeEntry
        {
            public GameObject Go;
            public int Depth;
            public int InstanceId;
            public bool HasChildren;
        }

        void Update()
        {
            try
            {
                // F11: 开关
                if (Input.GetKeyDown(KeyCode.F11))
                {
                    _active = !_active;
                    if (_active)
                    {
                        _needRefresh = true;
                        SceneViewerPlugin.PluginLog?.LogInfo("=== Scene Browser OPENED ===");
                    }
                    else
                    {
                        SceneViewerPlugin.PluginLog?.LogInfo("=== Scene Browser CLOSED ===");
                    }
                }

                if (!_active) return;

                // F5: 强制刷新
                if (Input.GetKeyDown(KeyCode.F5))
                    _needRefresh = true;

                // 刷新列表
                if (_needRefresh)
                {
                    RefreshList();
                    _needRefresh = false;
                    PrintView();
                }

                if (_flatList.Count == 0) return;

                // 导航
                bool moved = false;

                if (Input.GetKeyDown(KeyCode.UpArrow))
                {
                    _cursor = Math.Max(0, _cursor - 1);
                    moved = true;
                }
                if (Input.GetKeyDown(KeyCode.DownArrow))
                {
                    _cursor = Math.Min(_flatList.Count - 1, _cursor + 1);
                    moved = true;
                }

                // 展开 (→)
                if (Input.GetKeyDown(KeyCode.RightArrow))
                {
                    var node = _flatList[_cursor];
                    if (node.HasChildren && !_expanded.Contains(node.InstanceId))
                    {
                        _expanded.Add(node.InstanceId);
                        _needRefresh = true;
                    }
                }

                // 折叠 (←)
                if (Input.GetKeyDown(KeyCode.LeftArrow))
                {
                    var node = _flatList[_cursor];
                    if (_expanded.Contains(node.InstanceId))
                    {
                        _expanded.Remove(node.InstanceId);
                        _needRefresh = true;
                    }
                }

                // Space: 切换激活
                if (Input.GetKeyDown(KeyCode.Space))
                {
                    var node = _flatList[_cursor];
                    if (node.Go != null)
                    {
                        try
                        {
                            bool newState = !node.Go.activeSelf;
                            node.Go.SetActive(newState);
                            SceneViewerPlugin.PluginLog?.LogInfo(
                                $"  >> {(newState ? "ENABLED" : "DISABLED")}: {node.Go.name}");
                            _needRefresh = true;
                        }
                        catch { }
                    }
                }

                if (moved && !_needRefresh)
                    PrintView();
            }
            catch { }
        }

        private void RefreshList()
        {
            _flatList.Clear();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                try
                {
                    var scene = SceneManager.GetSceneAt(s);
                    if (!scene.isLoaded) continue;
                    var roots = scene.GetRootGameObjects();
                    foreach (var go in roots)
                    {
                        if (go == null) continue;
                        AddNode(go, 0);
                    }
                }
                catch { }
            }
            if (_cursor >= _flatList.Count)
                _cursor = Math.Max(0, _flatList.Count - 1);
        }

        private void AddNode(GameObject go, int depth)
        {
            if (go == null) return;
            int id = go.GetInstanceID();
            bool hasKids = go.transform.childCount > 0;

            _flatList.Add(new NodeEntry
            {
                Go = go,
                Depth = depth,
                InstanceId = id,
                HasChildren = hasKids
            });

            // 如果展开了就递归
            if (hasKids && _expanded.Contains(id))
            {
                for (int i = 0; i < go.transform.childCount; i++)
                {
                    try
                    {
                        var child = go.transform.GetChild(i);
                        if (child != null)
                            AddNode(child.gameObject, depth + 1);
                    }
                    catch { }
                }
            }
        }

        /// <summary>
        /// 打印当前视图 — 显示光标周围的 20 行
        /// </summary>
        private void PrintView()
        {
            var log = SceneViewerPlugin.PluginLog;
            if (log == null) return;

            log.LogInfo("───────────── Scene Browser ─────────────");

            int windowSize = 20;
            int start = Math.Max(0, _cursor - windowSize / 2);
            int end = Math.Min(_flatList.Count, start + windowSize);
            if (end - start < windowSize)
                start = Math.Max(0, end - windowSize);

            for (int i = start; i < end; i++)
            {
                var node = _flatList[i];
                bool isCursor = (i == _cursor);
                string indent = new string(' ', node.Depth * 2);
                string pointer = isCursor ? ">>" : "  ";

                string activeStr;
                string name;
                try
                {
                    if (node.Go == null)
                    {
                        activeStr = "[??]";
                        name = "(destroyed)";
                    }
                    else
                    {
                        activeStr = node.Go.activeSelf ? "[ON]" : "[--]";
                        name = node.Go.name;
                    }
                }
                catch
                {
                    activeStr = "[??]";
                    name = "(error)";
                }

                string expand = "";
                if (node.HasChildren)
                    expand = _expanded.Contains(node.InstanceId) ? "▼ " : "▶ ";

                log.LogInfo($"{pointer} {indent}{expand}{activeStr} {name}");
            }

            log.LogInfo($"─── [{_cursor + 1}/{_flatList.Count}] ↑↓=nav →←=expand/collapse Space=toggle F5=refresh ───");
        }
    }
}
