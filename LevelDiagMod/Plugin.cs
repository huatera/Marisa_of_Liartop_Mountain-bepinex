using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using Pele;
using Pele.Core.Event;
using Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Threading;
using System.Text;

namespace LevelDiagMod;

[BepInPlugin("dev.huatera.leveldiag", "LevelDiag Console", "2.0.0")]
public class LevelDiagPlugin : BasePlugin
{
    public override void Load()
    {
        try { System.Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        Log.LogInfo("=== LevelDiag Console ===");
        Log.LogInfo("  F8 = 显示/隐藏控制台");
  
        AddComponent<DebugConsoleCore>();
        PeleHttpServer.Start();

        // 🌐 自动打开浏览器（Windows / macOS / Linux 通用）
        try
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                System.Threading.Thread.Sleep(1500); // 等 HTTP 服务起来
                try
                {
                    int port = PeleHttpServer.ActivePort;
                    if (port == 0) { Log.LogInfo("  ✗ HTTP 服务未启动，跳过开浏览器"); return; }
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = $"http://localhost:{port}/",
                        UseShellExecute = true
                    };
                    System.Diagnostics.Process.Start(psi);
                    Log.LogInfo($"  ✓ 已自动打开浏览器 http://localhost:{port}/");
                }
                catch (Exception ex) { Log.LogInfo($"  ✗ 自动打开浏览器失败: {ex.Message}（请手动访问 http://localhost:{PeleHttpServer.ActivePort}/）"); }
            });
        }
        catch { }
    }
}

public class DebugConsoleCore : MonoBehaviour
{
    bool _show = false;
    Rect _windowRect = new Rect(20, 20, 760, 580);
    Vector2 _scrollMethods = Vector2.zero;
    Vector2 _scrollLog = Vector2.zero;
    string _filter = "";

    class MethodEntry
    {
        public MethodInfo Method = null!;
        public string Display = "";
        public string[] ParamInputs = Array.Empty<string>();
        public bool Expanded;
    }
    List<MethodEntry> _methods = new();
    bool _methodsLoaded = false;

    readonly List<string> _log = new();
    const int LOG_MAX = 100;

    void AddLog(string s)
    {
        _log.Add($"[{DateTime.Now:HH:mm:ss}] {s}");
        if (_log.Count > LOG_MAX) _log.RemoveAt(0);
        _scrollLog = new Vector2(0, float.MaxValue);
        Debug.Log($"[DC] {s}");
    }

    // [已清理] 敌人嗅探器已删除

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F8))
        {
            _show = !_show;
            AddLog($"控制台: {(_show ? "开" : "关")}");
            if (_show) { Cursor.visible = true; Cursor.lockState = CursorLockMode.None; }
        }

        // 处理 HTTP 排队的调用（必须在主线程）
        PeleHttpServer.ProcessPending();

        // [已清理] 嗅探逻辑已删除
        }
    

    void OnGUI()
    {
        if (!_show) return;
        if (!_methodsLoaded) LoadMethods();
        _windowRect = GUI.Window(91234, _windowRect, (GUI.WindowFunction)DrawWindow, "Pele Debug Console (F8关闭)");
    }

    static string SimpleTypeName(Type t)
    {
        if (t == typeof(void)) return "void";
        if (t == typeof(int)) return "int";
        if (t == typeof(float)) return "float";
        if (t == typeof(bool)) return "bool";
        if (t == typeof(string)) return "string";
        return t.Name;
    }

    void LoadMethods()
    {
        _methods = new List<MethodEntry>();
        try
        {
            var t = typeof(PeleScriptProvider);
            var methods = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            foreach (var m in methods)
            {
                if (m.IsSpecialName) continue;
                if (!(m.Name.StartsWith("SetClient_") || m.Name.StartsWith("SetCliant_")
                    || m.Name.StartsWith("SetCient_") || m.Name.StartsWith("GetClient_")
                    || m.Name.StartsWith("GetCient_"))) continue;

                var ps = m.GetParameters();
                var sb = new System.Text.StringBuilder();
                sb.Append(SimpleTypeName(m.ReturnType)).Append("  ").Append(m.Name).Append("(");
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(SimpleTypeName(ps[i].ParameterType)).Append(" ").Append(ps[i].Name);
                }
                sb.Append(")");
                _methods.Add(new MethodEntry
                {
                    Method = m,
                    Display = sb.ToString(),
                    ParamInputs = new string[ps.Length]
                });
            }
            _methods = _methods.OrderBy(e => e.Method.Name).ToList();
            AddLog($"加载了 {_methods.Count} 个方法");
        }
        catch (Exception ex) { AddLog($"加载方法失败: {ex.Message}"); }
        _methodsLoaded = true;
    }

    // ===== 调用执行 =====
    object ConvertArg(string input, Type type)
    {
        input = input ?? "";
        if (type == typeof(string)) return input;
        if (type == typeof(int))
            return int.TryParse(input, out var i) ? i : 0;
        if (type == typeof(float))
            return float.TryParse(input, out var f) ? f : 0f;
        if (type == typeof(bool))
        {
            var s = input.Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "t" || s == "yes";
        }
        // 默认尝试 string
        return input;
    }

    void Invoke(MethodEntry e)
    {
        try
        {
            var psp = Singleton<PeleScriptProvider>.Instance;
            if (psp == null) { AddLog("✗ PeleScriptProvider == null"); return; }

            var ps = e.Method.GetParameters();
            var args = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++)
                args[i] = ConvertArg(e.ParamInputs[i], ps[i].ParameterType);

            var argStr = string.Join(", ", args.Select(a => a is string ? $"\"{a}\"" : (a?.ToString() ?? "null")));
            var ret = e.Method.Invoke(psp, args);
            if (e.Method.ReturnType == typeof(void))
                AddLog($"✓ {e.Method.Name}({argStr})");
            else
                AddLog($"✓ {e.Method.Name}({argStr}) => {ret ?? "null"}");
        }
        catch (TargetInvocationException tie)
        {
            AddLog($"✗ {e.Method.Name}: {tie.InnerException?.Message ?? tie.Message}");
        }
        catch (Exception ex) { AddLog($"✗ {e.Method.Name}: {ex.Message}"); }
    }

    void QuickInvoke(string methodName, params object[] args)
    {
        try
        {
            var psp = Singleton<PeleScriptProvider>.Instance;
            if (psp == null) { AddLog($"✗ {methodName}: PSP null"); return; }
            var t = typeof(PeleScriptProvider);
            // 优先按名称+参数个数匹配
            var m = t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .FirstOrDefault(x => x.Name == methodName && x.GetParameters().Length == args.Length);
            if (m == null) { AddLog($"✗ 方法不存在: {methodName}"); return; }
            var ret = m.Invoke(psp, args);
            var argStr = string.Join(", ", args.Select(a => a is string ? $"\"{a}\"" : (a?.ToString() ?? "null")));
            if (m.ReturnType == typeof(void))
                AddLog($"✓ {methodName}({argStr})");
            else
                AddLog($"✓ {methodName}({argStr}) => {ret ?? "null"}");
        }
        catch (TargetInvocationException tie)
        {
            AddLog($"✗ {methodName}: {tie.InnerException?.Message ?? tie.Message}");
        }
        catch (Exception ex) { AddLog($"✗ {methodName}: {ex.Message}"); }
    }

    void DoDump()
    {
        try
        {
            // IL2CPP 下不能用泛型 FindObjectOfType，改用非泛型 + Cast
            AdventureLayer al = null;
            try
            {
                var arr = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<AdventureLayer>());
                if (arr != null && arr.Length > 0)
                    al = arr[0].Cast<AdventureLayer>();
            }
            catch (Exception ex) { AddLog($"Find AdventureLayer err: {ex.Message}"); }

            if (al != null)
                AddLog($"AdventureLayer: HP={al.m_NowHp}/{al.m_NowHpMax} CP={al.m_NowCp}");
            else
                AddLog("AdventureLayer: 未找到（不在冒险场景）");

            var psp = Singleton<PeleScriptProvider>.Instance;
            if (psp != null)
            {
                AddLog($"PlayerATK = {psp.GetClient_GetPlayerATK()}");
                AddLog($"PlayerCP  = {psp.GetClient_GetPlayerCP()}");
                AddLog($"MaxDice   = {psp.GetClient_GetMaxDiceOwned()}");
                AddLog($"OwnedDice = {psp.SetClient_GetOwnedDiceNum()}");
            }
        }
        catch (Exception ex) { AddLog($"Dump err: {ex.Message}"); }
    }

    int GetMaxDicePlusOne()
    {
        try
        {
            var psp = Singleton<PeleScriptProvider>.Instance;
            if (psp != null) return psp.GetClient_GetMaxDiceOwned() + 1;
        }
        catch { }
        return 1;
    }

    // ===== UI: 纯按钮式(无TextField, 避免strip崩溃) =====
    int _tab = 0;
    float _logH2 = 0f;

    // 🎛️ 自定义标签页的可调数值
    int _customCp = 25;
    int _customAtk = 50;
    int _customMaxHp = 100;
    int _customExp = 10;

    void DrawWindow(int id)
    {
        float W = _windowRect.width;
        float H = _windowRect.height;
        float pad = 4f;
        float lh = 26f;
        float y = 24f;

        // PSP 状态
        bool pspOK = false;
        try { pspOK = Singleton<PeleScriptProvider>.Instance != null; } catch { }
        GUI.color = pspOK ? Color.green : Color.red;
        GUI.Label(new Rect(pad, y, 80, lh), pspOK ? "PSP:OK" : "PSP:null");
        GUI.color = Color.white;

        // 标签页
        string[] tabs = { "快捷", "属性", "骰子", "自定义", "日志" };
        float tw = (W - 90 - pad) / tabs.Length;
        for (int i = 0; i < tabs.Length; i++)
        {
            if (_tab == i) GUI.color = Color.yellow;
            if (GUI.Button(new Rect(90 + tw * i, y, tw - 2, lh), tabs[i])) _tab = i;
            GUI.color = Color.white;
        }
        y += lh + pad;

        // === 标签页内容区 ===
        float bodyH = H - y - pad;
        float bw2 = (W - pad * 2) / 2 - 2;

        if (_tab == 0) // 快捷
        {
            GUI.Box(new Rect(pad, y, W - pad * 2, bodyH), "");
            float by = y + 6;
            GUI.Label(new Rect(pad + 8, by, W, lh), "== 经验/CP =="); by += lh;
            Btn(pad+4,by,W-pad*2-8,lh,"+Exp 10","SetCliant_AddExp",10); by+=lh+2;
            BtnCp(pad+4,by,bw2,lh,"💎 +CP 10",10);
            BtnCp(pad+bw2+8,by,bw2,lh,"💎 +CP 50",50); by+=lh+6;

            GUI.Label(new Rect(pad + 8, by, W, lh), "== 属性 =="); by += lh;
            Btn(pad+4,by,bw2,lh,"+Atk 4","SetCliant_AddAtk",4);
            Btn(pad+bw2+8,by,bw2,lh,"+Atk 20","SetCliant_AddAtk",20); by+=lh+2;
            Btn(pad+4,by,bw2,lh,"+MaxHP 10","SetCliant_AddMaxHP",10);
            Btn(pad+bw2+8,by,bw2,lh,"+MaxHP 50","SetCliant_AddMaxHP",50); by+=lh+6;

            GUI.Label(new Rect(pad + 8, by, W, lh), "== 骰子 =="); by += lh;
            Btn0(pad+4,by,bw2,lh,"MaxDice +1","SetClient_SetMaxDiceOwned",GetMaxDicePlusOne);
            Btn(pad+bw2+8,by,bw2,lh,"CopyDice","SetClient_ShowCopyDiceWindow"); by+=lh+2;
            Btn(pad+4,by,bw2,lh,"RepairDice","SetClient_ShowRepairDiceWindow");
            Btn(pad+bw2+8,by,bw2,lh,"ReuseDice","SetClient_ShowReuseDiceWindow"); by+=lh+6;

            GUI.Label(new Rect(pad + 8, by, W, lh), "== 信息 =="); by += lh;
            if (GUI.Button(new Rect(pad+4,by,bw2,lh), "Dump运行时")) DoDump();
            Btn(pad+bw2+8,by,bw2,lh,"读ATK","GetClient_GetPlayerATK"); by+=lh+2;
            Btn(pad+4,by,bw2,lh,"读CP","GetClient_GetPlayerCP");
            Btn(pad+bw2+8,by,bw2,lh,"读MaxDice","GetClient_GetMaxDiceOwned");
        }
        else if (_tab == 1) // 属性
        {
            GUI.Box(new Rect(pad, y, W - pad * 2, bodyH), "");
            float by = y + 6;
            int[] vals = {1, 2, 4, 10, 20, 50, 100};
            GUI.Label(new Rect(pad+8,by,W,lh),"AddAtk:"); by+=lh;
            float bw3 = (W-pad*2-8)/vals.Length;
            for(int i=0;i<vals.Length;i++)
                Btn(pad+4+bw3*i,by,bw3-2,lh,$"+{vals[i]}","SetCliant_AddAtk",vals[i]);
            by+=lh+4;
            GUI.Label(new Rect(pad+8,by,W,lh),"AddMaxHP:"); by+=lh;
            for(int i=0;i<vals.Length;i++)
                Btn(pad+4+bw3*i,by,bw3-2,lh,$"+{vals[i]}","SetCliant_AddMaxHP",vals[i]);
            by+=lh+4;
            GUI.Label(new Rect(pad+8,by,W,lh),"AddExp:"); by+=lh;
            int[] evals = {10, 20, 30, 40, 50, 100}; // 经验只能小幅累加，>10 容易溢出导致升级失效
            for(int i=0;i<evals.Length;i++)
                Btn(pad+4+bw3*i,by,bw3-2,lh,$"+{evals[i]}","SetCliant_AddExp",evals[i]);
        }
        else if (_tab == 2) // 骰子
        {
            GUI.Box(new Rect(pad, y, W - pad * 2, bodyH), "");
            float by = y + 6;
            Btn0(pad+4,by,bw2,lh,"MaxDice +1","SetClient_SetMaxDiceOwned",GetMaxDicePlusOne);
            Btn(pad+bw2+8,by,bw2,lh,"读OwnedDice","SetClient_GetOwnedDiceNum"); by+=lh+2;
            Btn(pad+4,by,bw2,lh,"CopyDice窗","SetClient_ShowCopyDiceWindow");
            Btn(pad+bw2+8,by,bw2,lh,"RepairDice窗","SetClient_ShowRepairDiceWindow"); by+=lh+2;
            Btn(pad+4,by,bw2,lh,"ReuseDice窗","SetClient_ShowReuseDiceWindow");
            Btn(pad+bw2+8,by,bw2,lh,"读UsedDice","GetClient_GetUsedDiceNum");
        }
        else if (_tab == 3) // 自定义
        {
            GUI.Box(new Rect(pad, y, W - pad * 2, bodyH), "");
            float by = y + 6;
            float cw = (W - pad * 2 - 8) / 8f;
            int[] deltas = {-100, -10, -1, 0, 1, 10, 100};
            string[] dLabels = {"-100","-10","-1","归零","+1","+10","+100"};

            // CP
            GUI.Label(new Rect(pad+8,by,W,lh), $"💎 CP: {_customCp}"); by+=lh;
            for(int i=0;i<7;i++){
                if(GUI.Button(new Rect(pad+4+cw*i,by,cw-2,lh), dLabels[i]))
                    _customCp = deltas[i]==0 ? 0 : _customCp+deltas[i];
            }
            GUI.color=Color.green;
            if(GUI.Button(new Rect(pad+4+cw*7,by,cw-2,lh),"应用!")) ApplyCp(_customCp);
            GUI.color=Color.white; by+=lh+4;

            // Atk
            GUI.Label(new Rect(pad+8,by,W,lh), $"⚔️ Atk: {_customAtk}"); by+=lh;
            for(int i=0;i<7;i++){
                if(GUI.Button(new Rect(pad+4+cw*i,by,cw-2,lh), dLabels[i]))
                    _customAtk = deltas[i]==0 ? 0 : _customAtk+deltas[i];
            }
            GUI.color=Color.green;
            if(GUI.Button(new Rect(pad+4+cw*7,by,cw-2,lh),"应用!")) QuickInvoke("SetCliant_AddAtk",_customAtk);
            GUI.color=Color.white; by+=lh+4;

            // MaxHP
            GUI.Label(new Rect(pad+8,by,W,lh), $"❤️ MaxHP: {_customMaxHp}"); by+=lh;
            for(int i=0;i<7;i++){
                if(GUI.Button(new Rect(pad+4+cw*i,by,cw-2,lh), dLabels[i]))
                    _customMaxHp = deltas[i]==0 ? 0 : _customMaxHp+deltas[i];
            }
            GUI.color=Color.green;
            if(GUI.Button(new Rect(pad+4+cw*7,by,cw-2,lh),"应用!")) QuickInvoke("SetCliant_AddMaxHP",_customMaxHp);
            GUI.color=Color.white; by+=lh+4;

            // Exp
            GUI.Label(new Rect(pad+8,by,W,lh), $"⭐ Exp: {_customExp} (>10易溢出)"); by+=lh;
            for(int i=0;i<7;i++){
                if(GUI.Button(new Rect(pad+4+cw*i,by,cw-2,lh), dLabels[i]))
                    _customExp = deltas[i]==0 ? 0 : _customExp+deltas[i];
            }
            GUI.color=Color.green;
            if(GUI.Button(new Rect(pad+4+cw*7,by,cw-2,lh),"应用!")) QuickInvoke("SetCliant_AddExp",_customExp);
            GUI.color=Color.white; by+=lh+6;

            GUI.Label(new Rect(pad+8,by,W-pad*2,lh), "💡 调好数值后点[应用!]生效。负数=减少。");
        }
        else if (_tab == 4) // 日志
        {
            GUI.Box(new Rect(pad, y, W - pad * 2, bodyH), "");
            _logH2 = _log.Count * 20f;
            float logH = bodyH - lh - 6;
            _scrollLog = GUI.BeginScrollView(
                new Rect(pad, y + 2, W - pad * 2, logH),
                _scrollLog, new Rect(0, 0, W - pad * 2 - 20, _logH2));
            float ly = 0;
            foreach (var line in _log) { GUI.Label(new Rect(2, ly, W - 40, 20), line); ly += 20; }
            GUI.EndScrollView();
            if (GUI.Button(new Rect(pad, y + logH + 2, W - pad * 2, lh), "清空日志")) _log.Clear();
        }

        GUI.DragWindow(new Rect(0, 0, 10000, 22));
    }

    // 快捷按钮辅助方法
    void Btn(float x, float y, float w, float h, string label, string method, params object[] args)
    {
        if (GUI.Button(new Rect(x, y, w, h), label)) QuickInvoke(method, args);
    }
    void Btn0(float x, float y, float w, float h, string label, string method, Func<int> argFn)
    {
        if (GUI.Button(new Rect(x, y, w, h), label)) QuickInvoke(method, argFn());
    }

    // 💎 加 CP 按钮：直接调 RoomObjectManager.PlayerAddCp
    void BtnCp(float x, float y, float w, float h, string label, int cpValue)
    {
        if (GUI.Button(new Rect(x, y, w, h), label))
        {
            try
            {
                var rom = Core.MonoSingleton<Pele.RoomObjectManager>.Instance;
                if (rom != null) { rom.PlayerAddCp(cpValue); AddLog($"✓ +CP {cpValue}"); }
                else AddLog("✗ +CP 失败: RoomObjectManager=null（不在冒险场景）");
            }
            catch (Exception ex) { AddLog($"✗ +CP 失败: {ex.Message}"); }
        }
    }

    // 💎 自定义面板用：应用 CP 值
    void ApplyCp(int cpValue)
    {
        try
        {
            var rom = Core.MonoSingleton<Pele.RoomObjectManager>.Instance;
            if (rom != null) { rom.PlayerAddCp(cpValue); AddLog($"✓ +CP {cpValue}"); }
            else AddLog("✗ +CP 失败: RoomObjectManager=null（不在冒险场景）");
        }
        catch (Exception ex) { AddLog($"✗ +CP 失败: {ex.Message}"); }
    }
}

// ==================== HTTP 服务器 ====================
public static class PeleHttpServer
{
    static HttpListener _listener = null!;
    static Thread _thread = null!;
    static readonly List<string> _pendingCalls = new();
    static readonly List<string> _results = new();
    static readonly object _lock = new();

    // 方法缓存
    static MethodInfo[]? _methodCache;

    // 方法分类：方法名 → 分类标签
    // 分类: cheat info dice battle story show audio visual flag easter other
    static readonly Dictionary<string, string> CAT = new()
    {
        ["SetCliant_AddExp"] = "cheat",
        ["SetCliant_AddAtk"] = "cheat",
        ["SetCliant_AddMaxHP"] = "cheat",
        ["SetCliant_AddHp"] = "cheat",
        ["SetCliant_AddCp"] = "cheat",
        ["SetClient_GetItem"] = "cheat",
        ["SetClient_SetMaxDiceOwned"] = "cheat",
        ["SetClient_TestReward"] = "suspect",
        ["SetClient_GetEndReward"] = "cheat",
        ["GetClient_GetPlayerATK"] = "info",
        ["GetClient_GetPlayerCP"] = "info",
        ["GetClient_GetItemNum"] = "info",
        ["GetClient_GetItemName"] = "info",
        ["GetClient_ShowItemInfo"] = "info",
        ["GetClient_GetMaxDiceOwned"] = "info",
        ["SetClient_GetOwnedDiceNum"] = "info",
        ["GetClient_GetUsedDiceNum"] = "info",
        ["SetClient_GetLuaFileName"] = "info",
        ["SetClient_GetChapterName"] = "info",
        ["SetClient_GetBeforeRoomId"] = "info",
        ["SetClient_GetCurrentParagraph"] = "info",
        ["SetClient_GetCurrentParagraphDontStopContinue"] = "info",
        ["SetClient_GetText"] = "info",
        ["SetClient_GetTextCount"] = "info",
        ["SetCliant_GetCurrentCamera"] = "info",
        ["SetClient_ShowCopyDiceWindow"] = "dice",
        ["SetClient_ShowRepairDiceWindow"] = "dice",
        ["SetClient_ShowReuseDiceWindow"] = "dice",
        ["SetClient_AddHpEnemy"] = "battle",
        ["SetClient_ChangeMaxHP"] = "battle",
        ["SetClient_GoToNotification"] = "easter",
    };

    static string GetCategory(string name)
    {
        if (CAT.TryGetValue(name, out var c)) return c;
        var n = name.ToLowerInvariant();
        if (n.Contains("bgm") || n.Contains("_playse") || n.Contains("_stopse") || n.Contains("loopse") || n.Contains("sound") || n.Contains("voice")) return "audio";
        if (n.Contains("anim") || n.Contains("fade") || n.Contains("camera") || n.Contains("objenable") || n.Contains("picture") || n.Contains("standing")) return "visual";
        if (n.Contains("flag")) return "flag";
        if (n.Contains("dice")) return "dice";
        if (n.Contains("enemy") || n.Contains("hpgauge") || n.Contains("hpenemy")) return "battle";
        if (n.Contains("text") || n.Contains("display") || n.Contains("paragraph") || n.Contains("choice") || n.Contains("chapter")) return "story";
        return "other";
    }

    // 方法中文说明（方法名 → 说明）
    static readonly Dictionary<string, string> DESC = new()
    {
        // === 经验/属性 ===
        ["SetCliant_AddExp"] = "加经验（触发升级流程）",
        ["SetCliant_AddAtk"] = "加攻击力",
        ["SetCliant_AddMaxHP"] = "加最大HP上限",
        ["SetCliant_AddHp"] = "加当前HP（需要key/段落/房间参数）",
        ["SetCliant_AddCp"] = "加当前CP（需要key/段落参数）",
        ["GetClient_GetPlayerATK"] = "读取当前攻击力（实时）",
        ["GetClient_GetPlayerCP"] = "读取当前CP（实时）",
        // === 骰子/物品 ===
        ["SetClient_GetItem"] = "直接给物品/骰子（key=物品ID, value=数量）",
        ["GetClient_GetItemNum"] = "查询物品数量",
        ["GetClient_GetItemName"] = "查询物品名称",
        ["GetClient_ShowItemInfo"] = "显示物品信息弹窗",
        ["SetClient_SetMaxDiceOwned"] = "设置骰子持有上限",
        ["GetClient_GetMaxDiceOwned"] = "读取骰子上限",
        ["SetClient_GetOwnedDiceNum"] = "读取当前持有骰子数",
        ["GetClient_GetUsedDiceNum"] = "读取已使用骰子数",
        ["SetClient_ShowCopyDiceWindow"] = "打开复制骰子窗口",
        ["SetClient_ShowRepairDiceWindow"] = "打开修复骰子窗口",
        ["SetClient_ShowReuseDiceWindow"] = "打开重用骰子窗口",
        // === 战斗 ===
        ["SetClient_AddHpEnemy"] = "修改敌人HP（负数=扣血）",
        ["SetClient_ChangeMaxHP"] = "改敌人最大HP",
        ["SetClient_HpGaugeEnable"] = "显示/隐藏HP血条",
        ["SetClient_GetObjHPRatio"] = "读取对象HP比例(0~1)",
        ["SetClient_TestReward"] = "测试奖励（疑似无用：点击后暂未观察到效果）",
        ["SetClient_GetEndReward"] = "获取章节结束奖励",
        // === 流程控制 ===
        ["SetClient_SetGameFlag"] = "设置游戏flag（剧情分支开关）",
        ["SetClient_GetGameFlag"] = "读取游戏flag",
        ["SetClient_GetGameFlagID"] = "通过名称查flag编号",
        ["SetClient_JumpParagraph"] = "跳转到指定剧情段落",
        ["SetClient_SetCurrentParagraph"] = "设置当前段落",
        ["SetClient_GetCurrentParagraph"] = "读取当前段落ID",
        ["SetClient_StartChapterClear"] = "强制章节通关",
        ["SetClient_EndChapterClear"] = "结束章节通关流程",
        // === 剧情演出 ===
        ["SetClient_DisplayText"] = "显示剧情文本",
        ["SetClient_DisplayChoice"] = "显示选项分支",
        ["SetClient_DisplayChoiceTimeLimit"] = "显示限时选项",
        ["SetCient_DisplayChoiceDice"] = "显示骰子选择面板",
        ["GetClient_DisplayChoice"] = "读取玩家选了哪个选项",
        ["GetCient_DisplayChoiceDice"] = "读取玩家选了哪个骰子选项",
        ["SetClient_ProcResult"] = "处理选项结果",
        ["SetClient_GetText"] = "获取本地化文本",
        ["SetClient_GetTextCount"] = "获取文本条数",
        ["SetClient_PageClear"] = "清空文本页面",
        ["SetClient_Wait"] = "等待N秒（脚本暂停）",
        // === 音频 ===
        ["SetClient_PlayBGM"] = "播放BGM",
        ["SetClient_StopBGM"] = "停止BGM",
        ["SetClient_PlaySe"] = "播放音效",
        ["SetClient_PlaySeOld"] = "播放音效(旧版)",
        ["SetClient_PlayBGMCrossFadeIn"] = "BGM渐入",
        ["SetClient_PlayBGMCrossFadeOut"] = "BGM渐出",
        ["SetClient_PlayBGMOneByOne"] = "BGM连播",
        ["SetClient_PlayBGMOneByOneCrossFadeIn"] = "BGM连播渐入",
        ["SetClient_PlayBGMOneByOneCrossFadeOut"] = "BGM连播渐出",
        ["SetClient_StopLoopSe"] = "停止循环音效",
        ["SetClient_PlayLoopSe"] = "播放循环音效",
        ["SetClient_StopSe"] = "停止音效",
        // === 视觉/UI ===
        ["SetClient_StartFade"] = "开始屏幕淡入淡出",
        ["SetCliant_StartAnimation"] = "播放动画",
        ["SetCliant_StopAnimation"] = "停止动画",
        ["SetCliant_SetObjEnable"] = "显示/隐藏场景对象",
        ["SetCliant_SetBackgroundObjEnable"] = "显示/隐藏背景对象",
        ["SetCliant_SetBackgroundObjEnableAll"] = "显示/隐藏所有背景对象",
        ["SetCliant_ShowDebuffMessage"] = "显示debuff提示",
        ["SetCliant_GetCurrentCamera"] = "获取当前摄像机名",
        ["SetClient_SetEnableDisplayDestIcon"] = "显示/隐藏目的地图标",
        ["SetClient_SetConnectEnable"] = "启用/禁用连接点",
        ["SetClient_GetLuaFileName"] = "获取当前Lua脚本文件名",
        ["SetClient_GetChapterName"] = "获取当前章节名",
        ["SetClient_GetBeforeRoomId"] = "获取上一个房间ID",
        ["SetClient_GetCurrentParagraphDontStopContinue"] = "获取当前段落(不中断)",
    };

    public static int ActivePort = 0; // 实际监听的端口，0=未启动

    public static void Start(int port = 8899, int tryCount = 10)
    {
        // 端口自动 fallback：8899 占用就试 8900、8901... 最多试 tryCount 个
        for (int i = 0; i < tryCount; i++)
        {
            int tryPort = port + i;
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{tryPort}/");
                _listener.Prefixes.Add($"http://127.0.0.1:{tryPort}/");
                _listener.Start();
                _thread = new Thread(ListenLoop) { IsBackground = true, Name = "PeleHTTP" };
                _thread.Start();
                ActivePort = tryPort;
                Debug.Log($"[DC-HTTP] 启动: http://localhost:{tryPort}/" + (i > 0 ? $" (原端口{port}被占用，自动切换)" : ""));
                return;
            }
            catch (Exception ex)
            {
                Debug.Log($"[DC-HTTP] 端口 {tryPort} 启动失败: {ex.Message}");
                try { _listener?.Close(); } catch { }
                _listener = null!;
            }
        }
        Debug.Log($"[DC-HTTP] 致命错误：尝试了 {tryCount} 个端口 ({port}~{port+tryCount-1}) 全部失败");
    }

    static void ListenLoop()
    {
        while (_listener.IsListening)
        {
            try
            {
                var ctx = _listener.GetContext();
                HandleRequest(ctx);
            }
            catch { }
        }
    }

    static MethodInfo[] GetMethods()
    {
        if (_methodCache != null) return _methodCache;
        var t = typeof(PeleScriptProvider);
        _methodCache = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && (m.Name.StartsWith("Set") || m.Name.StartsWith("Get")))
            .OrderBy(m => m.Name).ToArray();
        return _methodCache;
    }

    static void HandleRequest(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        resp.AddHeader("Access-Control-Allow-Origin", "*");
        resp.AddHeader("Access-Control-Allow-Methods", "GET,POST,OPTIONS");
        resp.AddHeader("Access-Control-Allow-Headers", "Content-Type");

        if (req.HttpMethod == "OPTIONS") { resp.StatusCode = 200; resp.Close(); return; }

        string path = req.Url?.AbsolutePath ?? "/";
        string body = "";
        try
        {
            if (path == "/") { ServeHtml(resp); return; }
            if (path == "/api/methods") { ServeMethods(resp); return; }
            if (path == "/api/invoke") { ServeInvoke(req, resp); return; }
            if (path == "/api/status") { ServeStatus(resp); return; }
            if (path == "/api/inventory") { ServeInventory(resp); return; }
	            // [已清理] /api/enemies, /api/setdice 路由已删除
                if (path == "/api/addcp")
                {
                    var qs2 = req.QueryString;
                    string cpStr = qs2["value"] ?? qs2["v"] ?? "10";
                    string rk = Guid.NewGuid().ToString("N");
                    lock (_lock) { _pendingCalls.Add($"__addcp|{rk}|{cpStr}"); }
                    string? r2 = null;
                    for (int w = 0; w < 50; w++) { Thread.Sleep(20); lock (_lock) { r2 = _results.FirstOrDefault(x => x.StartsWith(rk + "|")); if (r2 != null) _results.Remove(r2); } if (r2 != null) break; }
                    WriteJson(resp, 200, r2 != null ? r2.Substring(rk.Length + 1) : "{\"ok\":false,\"error\":\"timeout\"}");
                    return;
                }
            // [已清理] /api/sniffed-keys 路由已删除
            resp.StatusCode = 404;
            body = "{\"error\":\"not found\"}";
        }
        catch (Exception ex) { body = $"{{\"error\":\"{Esc(ex.Message)}\"}}"; resp.StatusCode = 500; }
        finally
        {
            if (body.Length > 0)
            {
                var buf = Encoding.UTF8.GetBytes(body);
                resp.ContentType = "application/json; charset=utf-8";
                resp.OutputStream.Write(buf, 0, buf.Length);
            }
            resp.Close();
        }
    }

    static void ServeMethods(HttpListenerResponse resp)
    {
        var ms = GetMethods();
        var sb = new StringBuilder("[");
        for (int i = 0; i < ms.Length; i++)
        {
            var m = ms[i];
            if (i > 0) sb.Append(",");
            var desc = DESC.TryGetValue(m.Name, out var d) ? d : "";
            var cat = GetCategory(m.Name);
            sb.Append("{\"name\":\"").Append(m.Name).Append("\",\"ret\":\"")
              .Append(m.ReturnType == typeof(void) ? "void" : m.ReturnType.Name)
              .Append("\",\"desc\":\"").Append(Esc(desc))
              .Append("\",\"cat\":\"").Append(cat)
              .Append("\",\"params\":[");
            var ps = m.GetParameters();
            for (int j = 0; j < ps.Length; j++)
            {
                if (j > 0) sb.Append(",");
                sb.Append("{\"name\":\"").Append(ps[j].Name)
                  .Append("\",\"type\":\"").Append(ps[j].ParameterType.Name).Append("\"}");
            }
            sb.Append("]}");
        }
        sb.Append("]");
        var buf = Encoding.UTF8.GetBytes(sb.ToString());
        resp.ContentType = "application/json; charset=utf-8";
        resp.OutputStream.Write(buf, 0, buf.Length);
    }

    static void ServeInvoke(HttpListenerRequest req, HttpListenerResponse resp)
    {
        // 从 query string 读: ?method=xxx&arg0=123&arg1=hello
        string methodName = req.QueryString["method"] ?? "";
        var ms = GetMethods();
        // 找方法（可能有多个重载，用参数数量区分）
        var candidates = ms.Where(m => m.Name == methodName).ToList();
        if (candidates.Count == 0)
        {
            WriteJson(resp, 404, $"{{\"error\":\"method not found: {Esc(methodName)}\"}}");
            return;
        }

        // 收集 arg0..argN
        var argList = new List<string>();
        for (int i = 0; ; i++)
        {
            var v = req.QueryString[$"arg{i}"];
            if (v == null) break;
            argList.Add(v);
        }

        var method = candidates.FirstOrDefault(m => m.GetParameters().Length == argList.Count)
                     ?? candidates[0];
        var ps2 = method.GetParameters();
        var args = new object[ps2.Length];
        for (int i = 0; i < ps2.Length; i++)
        {
            var s = i < argList.Count ? argList[i] : "";
            args[i] = ConvArg(s, ps2[i].ParameterType);
        }

        // 必须在主线程调用——排队
        string resultKey = Guid.NewGuid().ToString("N");
        string callStr = $"{methodName}|{resultKey}|{string.Join("|", argList)}";

        lock (_lock) { _pendingCalls.Add(callStr); }

        // 等结果（最多5秒）
        string? result = null;
        for (int w = 0; w < 50; w++)
        {
            Thread.Sleep(100);
            lock (_lock)
            {
                var found = _results.FirstOrDefault(r => r.StartsWith(resultKey + "|"));
                if (found != null) { _results.Remove(found); result = found[(resultKey.Length + 1)..]; break; }
            }
        }

        if (result != null)
            WriteJson(resp, 200, $"{{\"ok\":true,\"result\":{result}}}");
        else
            WriteJson(resp, 504, "{\"error\":\"timeout\"}");
    }

    // [已清理] ServeSniffedKeys 已删除

        static void ServeStatus(HttpListenerResponse resp)
    {
        bool pspOK = false;
        try { pspOK = Singleton<PeleScriptProvider>.Instance != null; } catch { }
        WriteJson(resp, 200, $"{{\"psp\":{(pspOK ? "true" : "false")}}}");
    }

    // 主线程每帧调用：处理排队的调用
    public static void ProcessPending()
    {
        List<string> calls;
        lock (_lock) { calls = new(_pendingCalls); _pendingCalls.Clear(); }
        foreach (var c in calls)
        {
            var parts = c.Split('|');
            if (parts.Length < 2) continue;
            string mName = parts[0];
            string rKey = parts[1];
            var argStrs = parts.Skip(2).ToList();

				// 特殊命令：读库存
				if (mName == "__inventory")
				{
					var json = ReadInventoryJson();
					lock (_lock) { _results.Add($"{rKey}|{json}"); }
					continue;
				}
                // [已清理] __enemies 特殊命令已删除
                // 特殊命令：加CP __addcp|rKey|value
                if (mName == "__addcp")
                {
                    try
                    {
                        int cpVal = argStrs.Count > 0 ? int.Parse(argStrs[0]) : 10;
                        var rom = Core.MonoSingleton<Pele.RoomObjectManager>.Instance;
                        if (rom != null)
                        {
                            rom.PlayerAddCp(cpVal);
                            lock (_lock) { _results.Add($"{rKey}|{{\"ok\":true,\"added\":{cpVal}}}"); }
                        }
                        else
                            lock (_lock) { _results.Add($"{rKey}|{{\"ok\":false,\"error\":\"RoomObjectManager null\"}}"); }
                    }
                    catch (Exception ex)
                    {
                        lock (_lock) { _results.Add($"{rKey}|{{\"ok\":false,\"error\":\"{Esc(ex.Message)}\"}}"); }
                    }
                    continue;
                }
                // [已清理] __setdice 特殊命令已删除

            string resultJson;
            try
            {
                var psp = Singleton<PeleScriptProvider>.Instance;
                if (psp == null) { resultJson = "\"PSP null\""; }
                else
                {
                    var ms = GetMethods();
                    var method = ms.FirstOrDefault(m => m.Name == mName && m.GetParameters().Length == argStrs.Count)
                                 ?? ms.FirstOrDefault(m => m.Name == mName);
                    if (method == null) { resultJson = "\"method not found\""; }
                    else
                    {
                        var ps2 = method.GetParameters();
                        var args = new object[ps2.Length];
                        for (int i = 0; i < ps2.Length; i++)
                            args[i] = ConvArg(i < argStrs.Count ? argStrs[i] : "", ps2[i].ParameterType);
                        var ret = method.Invoke(psp, args);
                        resultJson = ret == null ? "null" : $"\"{Esc(ret.ToString()!)}\"";
                    }
                }
            }
            catch (Exception ex) { resultJson = $"\"error: {Esc(ex.InnerException?.Message ?? ex.Message)}\""; }

            lock (_lock) { _results.Add($"{rKey}|{resultJson}"); }
        }
    }

		// [已清理] ServeEnemies, SetDiceCheat, ServeSetDice, ReadEnemiesJson 已删除（骰子作弊不可行，敌人HP操控无效）

		// [已清理] ServeEnemies/SetDiceCheat/ServeSetDice/ReadEnemiesJson 四个函数已全部删除

		static void ServeInventory(HttpListenerResponse resp)
		{
			// 排队到主线程执行（需要访问游戏对象）
			string resultKey = Guid.NewGuid().ToString("N");
			lock (_lock) { _pendingCalls.Add($"__inventory|{resultKey}|"); }
        
        string? result = null;
        for (int w = 0; w < 50; w++)
        {
            Thread.Sleep(100);
            lock (_lock)
            {
                var found = _results.FirstOrDefault(r => r.StartsWith(resultKey + "|"));
                if (found != null) { _results.Remove(found); result = found[(resultKey.Length + 1)..]; break; }
            }
        }
        if (result != null)
            WriteJson(resp, 200, result);
        else
            WriteJson(resp, 504, "{\"error\":\"timeout\"}");
    }

    // 在主线程中执行库存读取
    public static string ReadInventoryJson()
    {
        try
        {
            var gd = Singleton<GameData>.Instance;
            if (gd == null) return "{\"error\":\"GameData null\"}";
            var pd = gd.PlayerData;
            if (pd == null) return "{\"error\":\"PlayerData null\"}";
            var inv = pd.Inventory;
            if (inv == null) return "{\"error\":\"Inventory null\"}";

            var sb = new StringBuilder("{\"dices\":[");
            try
            {
                var dices = inv.Dices;
                if (dices != null)
                {
                    for (int i = 0; i < dices.Count; i++)
                    {
                        var d = dices[i];
                        if (i > 0) sb.Append(",");
                        sb.Append("{\"id\":\"").Append(Esc(d.itemID ?? "")).Append("\",\"uses\":").Append(d.canUseNum).Append("}");
                    }
                }
            }
            catch (Exception ex) { sb.Append("\"err_dice:").Append(Esc(ex.Message)).Append("\""); }
            
            sb.Append("],\"items\":[");
            try
            {
                var items = inv.Items;
                if (items != null)
                {
                    bool first = true;
                    foreach (var kv in items)
                    {
                        if (!first) sb.Append(",");
                        first = false;
                        sb.Append("{\"key\":\"").Append(Esc(kv.Key ?? "")).Append("\",\"qty\":").Append(kv.Value?.quantity ?? 0).Append("}");
                    }
                }
            }
            catch (Exception ex) { sb.Append("\"err_item:").Append(Esc(ex.Message)).Append("\""); }
            
            sb.Append("]}");
            return sb.ToString();
        }
        catch (Exception ex) { return $"{{\"error\":\"{Esc(ex.Message)}\"}}"; }
    }

    static object ConvArg(string s, Type t)
    {
        if (t == typeof(string)) return s;
        if (t == typeof(int)) return int.TryParse(s, out var i) ? i : 0;
        if (t == typeof(float)) return float.TryParse(s, out var f) ? f : 0f;
        if (t == typeof(bool)) return s == "true" || s == "1";
        return s;
    }

    static void WriteJson(HttpListenerResponse resp, int code, string json)
    {
        resp.StatusCode = code;
        resp.ContentType = "application/json; charset=utf-8";
        var buf = Encoding.UTF8.GetBytes(json);
        resp.OutputStream.Write(buf, 0, buf.Length);
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");

    static void ServeHtml(HttpListenerResponse resp)
    {
        resp.ContentType = "text/html; charset=utf-8";
        string? html = null;
        string debugInfo = "";

        // ① 优先：从嵌入资源读取（编译进 DLL 的 console.html）
        try
        {
            var asm = typeof(PeleHttpServer).Assembly;
            var allNames = asm.GetManifestResourceNames();
            debugInfo += $"[资源数={allNames.Length}]";
            string? resName = null;
            for (int i = 0; i < allNames.Length; i++)
            {
                debugInfo += $"[{allNames[i]}]";
                if (allNames[i].EndsWith("console.html")) { resName = allNames[i]; break; }
            }
            if (resName != null)
            {
                var stream = asm.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    using (stream)
                    using (var reader = new System.IO.StreamReader(stream, Encoding.UTF8))
                    {
                        html = reader.ReadToEnd();
                    }
                    debugInfo += $"[读取成功 len={html?.Length}]";
                }
                else debugInfo += "[stream=null]";
            }
            else debugInfo += "[未找到console.html资源]";
        }
        catch (Exception ex) { debugInfo += $"[EX1:{ex.GetType().Name}:{ex.Message}]"; }

        // ② Fallback：从 DLL 同目录读外部 console.html（开发时方便改）
        if (html == null)
        {
            try
            {
                var dllDir = System.IO.Path.GetDirectoryName(typeof(PeleHttpServer).Assembly.Location) ?? "";
                var htmlPath = System.IO.Path.Combine(dllDir, "console.html");
                debugInfo += $"[dllDir={dllDir}][外部存在={System.IO.File.Exists(htmlPath)}]";
                if (System.IO.File.Exists(htmlPath))
                    html = System.IO.File.ReadAllText(htmlPath, Encoding.UTF8);
            }
            catch (Exception ex) { debugInfo += $"[EX2:{ex.Message}]"; }
        }

        // 把调试信息打到 BepInEx 日志，方便排查
        // ⚠️ HTTP 线程不能调 Unity Debug.Log（会触发 IL2CPP access violation 0xC0000005）
        // 改成写文件,主线程从文件读
        try { System.IO.File.AppendAllText("BepInEx/LogOutput.log", $"\n[DC-HTTP] ServeHtml: {debugInfo}\n"); } catch { }

        // ③ 最终 fallback：内嵌简易版
        if (html == null) html = FALLBACK_HTML;

        var buf = Encoding.UTF8.GetBytes(html);
        resp.OutputStream.Write(buf, 0, buf.Length);
    }

    const string FALLBACK_HTML = @"<!DOCTYPE html><html><head><meta charset=utf-8><title>Pele Debug</title>
<style>body{font:14px monospace;background:#1a1a2e;color:#eee;padding:12px}button{font:13px monospace;padding:4px 8px;background:#0f3460;color:#eee;border:1px solid #444;cursor:pointer;border-radius:3px}button:hover{background:#e94560}input{font:13px monospace;padding:4px;background:#16213e;color:#eee;border:1px solid #444}#log{height:200px;overflow-y:auto;border:1px solid #333;padding:4px;margin-top:8px;background:#0f0f23;font-size:12px}.ok{color:#0f8}.err{color:#f44}</style></head><body>
<h2>Pele Debug Console</h2><p>把 <b>console.html</b> 放到插件 DLL 同目录可获得完整 UI</p>
<div><button onclick=""q('SetCliant_AddExp',9999)"">+Exp 9999</button> <button onclick=""q('SetCliant_AddAtk',4)"">+Atk 4</button> <button onclick=""q('SetCliant_AddMaxHP',10)"">+MaxHP 10</button> <button onclick=""q('GetClient_GetPlayerATK')"">读ATK</button></div><details><summary>疑似无用</summary><p>测试奖励：点击后暂未观察到效果。</p><button onclick=""q('SetClient_TestReward')"">TestReward</button></details><div id=log></div>
<script>async function q(n,...a){let u='http://localhost:8899/api/invoke?method='+n;a.forEach((v,i)=>u+='&arg'+i+'='+v);try{let r=await(await fetch(u)).json();lg(r.ok?'✓ '+n+' => '+JSON.stringify(r.result):'✗ '+(r.error||''),r.ok?'ok':'err')}catch(e){lg('✗ '+e,'err')}}function lg(m,c){let d=document.createElement('div');d.className=c||'ok';d.textContent='['+new Date().toLocaleTimeString()+'] '+m;let l=document.getElementById('log');l.appendChild(d);l.scrollTop=l.scrollHeight}</script></body></html>";
}
