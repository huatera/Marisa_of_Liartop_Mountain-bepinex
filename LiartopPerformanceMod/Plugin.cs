using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.IO;
using System.Text.Json;

namespace LiartopPerformanceMod;

public class PerfConfig
{
    public float RenderScale { get; set; } = 1f;
    public float WindowScale { get; set; } = 1f;
    public float ShadowDist { get; set; } = 50f;
    public float Speed { get; set; } = 1f;
    public bool Shadow { get; set; } = true;
    public bool SoftShadow { get; set; } = true;
    public bool Hdr { get; set; } = true;
    public bool Msaa { get; set; } = true;
    public bool Aniso { get; set; } = true;
    public bool PostFx { get; set; } = true;
    public bool ReflProbe { get; set; } = true;
    public bool RoomLight { get; set; } = true;
    public bool VFog { get; set; } = true;
    public int FpsMode { get; set; } = 0;
public int TargetFps { get; set; } = -1;
    public int TextureLod { get; set; } = 0;


static string ConfigPath => Path.Combine(
BepInEx.Paths.ConfigPath, "LiartopPerfMod.json");

    public static PerfConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<PerfConfig>(json);
                if (cfg != null) return cfg;
            }
        }
        catch (System.Exception ex)
        {
            UnityEngine.Debug.LogWarning($"[PerfMod] 读取配置失败: {ex.Message}");
        }
        return new PerfConfig();
    }

    public void Save()
    {
        try
        {
            var opts = new JsonSerializerOptions { WriteIndented = true };
            var json = JsonSerializer.Serialize(this, opts);
            File.WriteAllText(ConfigPath, json);
        }
        catch (System.Exception ex)
        {
            UnityEngine.Debug.LogWarning($"[PerfMod] 保存配置失败: {ex.Message}");
        }
    }
}

[BepInPlugin("com.huatera.liartop.perfmod", "Liartop Performance Mod", "1.0")]
public class Plugin : BasePlugin
{
    public override void Load()
    {
        try { System.Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
        Log.LogInfo("=== Liartop Performance Mod ===");
        AddComponent<PerfCore>();
        Log.LogInfo("F1=菜单  F3=FPS角标");

        // 运行时 patch GameAssembly.dll: 把按钮淡入协程里的 jbe 改成 jmp
        // 让选项按钮瞬间出现，省去逐个错开的延迟
        TryPatchUiAnim();
    }

    private const uint PAGE_EXECUTE_READWRITE = 0x40;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(System.IntPtr lpAddress, System.UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    private static extern System.IntPtr GetModuleHandleA(string lpModuleName);

    private void TryPatchUiAnim()
    {
        try
        {
            System.IntPtr baseAddr = GetModuleHandleA("GameAssembly.dll");
            if (baseAddr == System.IntPtr.Zero)
            {
                Log.LogWarning("[UIAnimPatch] GameAssembly.dll 未找到，跳过");
                return;
            }
            Log.LogInfo($"[UIAnimPatch] GameAssembly.dll base = 0x{baseAddr.ToInt64():X}");

            // FadeDispSelectButton.MoveNext 与 OpenChatIcon.MoveNext 里的 jbe (条件等待)
            // 把 jbe (0x76) 改成 jmp (0xEB)，让按钮淡入跳过逐个延迟
            int[] rvas = new int[] { 0x3D4D24, 0x3D4D73, 0x3D5A4F };

            foreach (int rva in rvas)
            {
                System.IntPtr addr = new System.IntPtr(baseAddr.ToInt64() + rva);
                byte cur = System.Runtime.InteropServices.Marshal.ReadByte(addr);
                if (cur != 0x76)
                {
                    Log.LogWarning($"[UIAnimPatch] RVA 0x{rva:X}: 期望 0x76 (jbe)，实际 0x{cur:X2}，跳过");
                    continue;
                }
                if (!VirtualProtect(addr, (System.UIntPtr)1, PAGE_EXECUTE_READWRITE, out uint oldProtect))
                {
                    Log.LogWarning($"[UIAnimPatch] RVA 0x{rva:X}: VirtualProtect 失败");
                    continue;
                }
                System.Runtime.InteropServices.Marshal.WriteByte(addr, 0xEB);
                VirtualProtect(addr, (System.UIntPtr)1, oldProtect, out _);
                Log.LogInfo($"[UIAnimPatch] RVA 0x{rva:X}: 0x76 -> 0xEB OK");
            }
        }
        catch (System.Exception ex)
        {
            Log.LogError($"[UIAnimPatch] 异常: {ex}");
        }
    }
}

public class PerfCore : MonoBehaviour
{
    bool _menuOpen;
    int _fpsMode = 0; // 0=全显示 1=只FPS数字 2=全隐藏
    float _fps; float _fpsT; int _fpsCnt;
    float _fpsGuardT = 0f;
    bool _startupApplied = false;
    // 场景切换事件驱动，不再用巡检计时器

    // 渲染参数
    float _rs = 1f, _ws = 1f, _sd = 50f, _spd = 1f;
    bool _shadow = true, _ss = true, _hdr = true, _msaa = true, _aniso = true;
    bool _postfx = true, _reflProbe = true, _roomLight = true, _vfog = true;


    int _texLod = 0; // 0=原始 1=1/2 2=1/4 3=1/8
    int _fpsLimit = -1; // -1=不限制 其他=帧率上限
//string _fpsInput = ""; // 自定义帧率输入框文本


Vector2 _scroll = Vector2.zero;
    float _menuX = 20f, _menuY = 60f; // 菜单位置（可拖动）
    bool _dragging = false;
    Vector2 _dragOffset;

    // 原始值
    bool _origDone; float _oRS = 1f; int _oSR, _oMsaa; bool _oHdr, _oSS; float _oSD = 50f;
    int _oW, _oH; bool _oFS;

    bool _sceneJustLoaded = false;
    float _sceneLoadDelay = 0f;

    void Start()
    {
        CaptureOrig();
        LoadConfig();
        // 注册场景加载事件
        try
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += new System.Action<
                UnityEngine.SceneManagement.Scene,
                UnityEngine.SceneManagement.LoadSceneMode>(OnSceneLoaded);
            Debug.Log("[PerfMod] 已注册场景加载事件监听");
            // 监听 LocalSaveData: Serialize 日志 —— 切场景信号
            Application.add_logMessageReceived((Application.LogCallback)((string condition, string stackTrace, LogType type) =>
            {
                if (condition != null && condition.Contains("LocalSaveData: Serialize"))
                {
                    _lightPending = true;
                    _lightDelay = 0f;
                }
            }));
            Debug.Log("[PerfMod] 已注册日志监听 (LocalSaveData)");
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[PerfMod] 注册场景事件失败，回退到定时巡检: {ex.Message}");
        }
    }

    bool _lightPending = false;
    float _lightDelay = 0f;

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        _sceneJustLoaded = true;
        _sceneLoadDelay = 0.1f;
    }

    void Update()
    {
        _fpsCnt++; _fpsT += Time.unscaledDeltaTime;
        if (_fpsT >= 0.5f) { _fps = _fpsCnt / _fpsT; _fpsCnt = 0; _fpsT = 0; }
        // 场景加载后的延迟应用
        if (_sceneJustLoaded)
        {
            _sceneLoadDelay -= Time.unscaledDeltaTime;
            if (_sceneLoadDelay <= 0f)
            {
                _sceneJustLoaded = false;

                ApplyCompsHeavy();
                Debug.Log("[PerfMod] 场景切换后自动应用特效设置");
            }
        }

        // 日志触发的延迟应用（LocalSaveData: Serialize start）
        if (_lightPending)
        {
            _lightDelay -= Time.unscaledDeltaTime;
            if (_lightDelay <= 0f)
            {
                _lightPending = false;
                ApplyCompsLight();
            }
        }





if (Input.GetKeyDown(KeyCode.F1)) _menuOpen = !_menuOpen;
            if (Input.GetKeyDown(KeyCode.F3)) { _fpsMode = (_fpsMode + 1) % 3; SaveConfig(); }

            // 启动后延迟一次性应用（游戏初始化完后再 Apply，避免被覆盖）
            if (!_startupApplied)
            {
                _fpsGuardT += Time.unscaledDeltaTime;
                if (_fpsGuardT >= 2f)
                {
                    _startupApplied = true;
                    Apply();
                    Debug.Log("[PerfMod] 启动延迟应用完成");
                }
            }
}

    void CaptureOrig()
    {
        if (_origDone) return;
        try
        {
            _oW = Screen.width; _oH = Screen.height; _oFS = Screen.fullScreen;
            var rp = GraphicsSettings.currentRenderPipeline;
            var u = rp?.TryCast<UniversalRenderPipelineAsset>();
            if (u != null)
            {
                _oRS = u.renderScale; _oSR = u.mainLightShadowmapResolution;
                _oMsaa = u.msaaSampleCount; _oHdr = u.supportsHDR;
                _oSS = u.supportsSoftShadows; _oSD = u.shadowDistance;
                _rs = _oRS; _hdr = _oHdr; _ss = _oSS; _msaa = _oMsaa > 1; _sd = _oSD;
            }
            _origDone = true;
            Debug.Log($"[PerfMod] 原始分辨率: {_oW}x{_oH} fullscreen={_oFS}");
        }
        catch (System.Exception ex) { Debug.LogError($"[PerfMod-Apply-NRE] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
    }

    void SetPreset(bool on)
    {
        if (on) { _rs = _oRS; _ws = 1f; _sd = _oSD; _texLod = 0; } else { _sd = 0f; _texLod = 2; }
        _shadow = on; _ss = on && _oSS; _hdr = on && _oHdr;
        _msaa = on && _oMsaa > 1; _aniso = on;
        _postfx = on; _reflProbe = on; _roomLight = on; _vfog = on;
        _spd = 1f;
    }

    void Apply()
    {
        try
        {
            CaptureOrig();
            var rp = GraphicsSettings.currentRenderPipeline;
            var u = rp?.TryCast<UniversalRenderPipelineAsset>();
            if (u != null)
            {
                u.renderScale = Mathf.Clamp(_rs, 0.05f, 4f);
                u.supportsHDR = _hdr; u.supportsSoftShadows = _ss;
                u.shadowDistance = _shadow ? _sd : 0f;
                u.msaaSampleCount = _msaa ? (_oMsaa > 1 ? _oMsaa : 2) : 1;
                u.mainLightShadowmapResolution = _shadow ? _oSR
                    : (int)UnityEngine.Rendering.Universal.ShadowResolution._256;
            }
            QualitySettings.shadows = _shadow ? UnityEngine.ShadowQuality.All : UnityEngine.ShadowQuality.Disable;
            QualitySettings.anisotropicFiltering = _aniso ? AnisotropicFiltering.Enable : AnisotropicFiltering.Disable;
            QualitySettings.pixelLightCount = _shadow ? 4 : 0;
            QualitySettings.globalTextureMipmapLimit = _texLod;
            Application.targetFrameRate = _fpsLimit;
            if (_fpsLimit > 0) QualitySettings.vSyncCount = 0;
            // 窗口分辨率不再处理（会破坏游戏的无边框模式，已移除）
            Time.timeScale = Mathf.Clamp(_spd, 0.05f, 20f);
            ApplyComps();
            Debug.Log($"[PerfMod] Applied rs={_rs:F2} spd={_spd:F1}x");
            SaveConfig();
        }
        catch (System.Exception ex) { Debug.LogError($"[PerfMod] {ex}"); }
    }

    void LoadConfig()
    {
        var c = PerfConfig.Load();
        _rs = c.RenderScale; _ws = c.WindowScale; _sd = c.ShadowDist; _spd = c.Speed;
        _shadow = c.Shadow; _ss = c.SoftShadow; _hdr = c.Hdr; _msaa = c.Msaa; _aniso = c.Aniso;
        _postfx = c.PostFx; _reflProbe = c.ReflProbe; _roomLight = c.RoomLight; _vfog = c.VFog;
        _fpsMode = c.FpsMode;
_texLod = c.TextureLod;
        _fpsLimit = c.TargetFps;
Debug.Log("[PerfMod] 已从配置文件加载设置");
        Apply();
    }

    void SaveConfig()
    {
        var c = new PerfConfig
        {
            RenderScale = _rs, WindowScale = _ws, ShadowDist = _sd, Speed = _spd,
            Shadow = _shadow, SoftShadow = _ss, Hdr = _hdr, Msaa = _msaa, Aniso = _aniso,
            PostFx = _postfx, ReflProbe = _reflProbe, RoomLight = _roomLight, VFog = _vfog,
            FpsMode = _fpsMode,
TextureLod = _texLod,
            TargetFps = _fpsLimit,
};
c.Save();
    }


    // 完整应用（首次/手动调用时用）
    void ApplyComps()
    {
        ApplyCompsHeavy();
        ApplyCompsLight();
    }

    // 重对象（PostFX/ReflProbe）——根级稳定对象，场景切换事件触发即可
    void ApplyCompsHeavy()
    {
        try
        {
            var gos = FindObjectsOfType<GameObject>(true);
            foreach (var g in gos)
            {
                if (g == null) continue;
                if (g.name.Contains("Reflection Probe"))
                {
                    if (g.activeSelf != _reflProbe) g.SetActive(_reflProbe);
                }
                else if (g.name.Contains("PostFX"))
                {
                    var comps = g.GetComponentsInChildren<MonoBehaviour>(true);
                    foreach (var comp in comps)
                    {
                        if (comp != null && comp.enabled != _postfx) comp.enabled = _postfx;
                    }
                }
            }
        }
        catch (System.Exception ex) { Debug.LogError($"[PerfMod-Heavy-NRE] {ex.GetType().Name}: {ex.Message}"); }
    }

    // 轻对象（RoomLight/VFog）——动态子对象，需持续巡检
    void ApplyCompsLight()
    {
        try
        {
            var gos = FindObjectsOfType<GameObject>(true);
            foreach (var g in gos)
            {
                if (g == null) continue;
                if (g.name == "light" && g.transform.parent != null && g.transform.parent.name == "RoomRoot")
                {
                    if (g.activeSelf != _roomLight) g.SetActive(_roomLight);
                }
            }
            var mbs = FindObjectsOfType<MonoBehaviour>(true);
            foreach (var m in mbs)
            {
                if (m == null) continue;
                var t = m.GetIl2CppType()?.Name ?? "";
                if (t.Contains("VolumetricFog") || t.Contains("FogVoid")) { if (m.enabled != _vfog) m.enabled = _vfog; }
            }
        }
        catch (System.Exception ex) { Debug.LogError($"[PerfMod-Light-NRE] {ex.GetType().Name}: {ex.Message}"); }
    }
    void OnGUI()
    {
        // FPS 角标: 0=全显示 1=只FPS 2=全隐藏
        if (_fpsMode <= 1)
        {
            var s = new GUIStyle();
            s.fontSize = 18;
            s.normal.textColor = _fps >= 30 ? Color.green : _fps >= 15 ? Color.yellow : Color.red;
            GUI.Label(new Rect(10, 10, 200, 25), $"FPS: {_fps:F0}", s);
            if (_fpsMode == 0)
            {
                s.fontSize = 11; s.normal.textColor = new Color(0.7f, 0.7f, 0.7f);
                GUI.Label(new Rect(10, 32, 400, 16),
                    $"rs={_rs:F2} spd={_spd:F1}x  F1=菜单 F3=隐藏", s);
            }
        }

        if (!_menuOpen) return;

// 菜单背景 - 自适应屏幕高度，内容超出时用 ScrollView 滚动
float mx = _menuX, my = _menuY;
float mw = Mathf.Max(280, Mathf.Min(360, Screen.width - 40));
float panelH = Mathf.Max(200, Mathf.Min(680, Screen.height - my - 20));
GUI.Box(new Rect(mx, my, mw, panelH), "");
GUI.Box(new Rect(mx, my, mw, 22), "Liartop 性能调节(F1 关闭)");
// 标题栏拖动
Rect titleBar = new Rect(mx, my, mw, 22);
if (Event.current != null)
{
    if (Event.current.type == EventType.MouseDown && titleBar.Contains(Event.current.mousePosition))
    {
        _dragging = true;
        _dragOffset = Event.current.mousePosition - new Vector2(mx, my);
        Event.current.Use();
    }
    if (_dragging && Event.current.type == EventType.MouseDrag)
    {
        _menuX = Event.current.mousePosition.x - _dragOffset.x;
        _menuY = Event.current.mousePosition.y - _dragOffset.y;
        Event.current.Use();
    }
    if (Event.current.type == EventType.MouseUp) _dragging = false;
}

// 手动滚动（IL2CPP 剥离了 BeginScrollView，只能用 BeginGroup + 自己处理滚动）
const float contentH = 590f;
float viewH = panelH - 22;
float maxScroll = Mathf.Max(0, contentH - viewH);

// 鼠标滚轮调整滚动位置（仅当鼠标悬停在面板内）
Vector2 mp = Event.current != null ? Event.current.mousePosition : Vector2.zero;
bool hover = mp.x >= mx && mp.x <= mx + mw && mp.y >= my + 22 && mp.y <= my + panelH;
if (hover && Event.current != null && Event.current.type == EventType.ScrollWheel)
{
    _scroll.y = Mathf.Clamp(_scroll.y + Event.current.delta.y * 20f, 0, maxScroll);
    Event.current.Use();
}

// 右侧自绘滚动条
if (maxScroll > 0.5f)
{
    float sbX = mx + mw - 14, sbY = my + 22;
    GUI.Box(new Rect(sbX, sbY, 12, viewH), "");
    float thumbH = Mathf.Max(20, viewH * viewH / contentH);
    float thumbY = sbY + (viewH - thumbH) * (_scroll.y / maxScroll);
    GUI.Box(new Rect(sbX + 1, thumbY, 10, thumbH), "█");
}

Rect viewRect = new Rect(mx, my + 22, mw - 16, viewH);
GUI.BeginGroup(viewRect);
float x = 4, w = viewRect.width - 8;
float y = -_scroll.y + 4; // 内容根据滚动位置偏移

        y += 24;
        // 预设
        if (GUI.Button(new Rect(x, y, 100, 22), "原始")) { SetPreset(true); Apply(); }
        if (GUI.Button(new Rect(x+105, y, 100, 22), "性能"))
            { 
                SetPreset(false); 
                _rs=0.5f;
                _texLod = 1;
                Apply(); }
        if (GUI.Button(new Rect(x+210, y, 100, 22), "极限"))
            { SetPreset(false); _rs=0.25f; Apply(); }
        y += 28;


        // renderScale
        GUI.Label(new Rect(x, y, w, 20), $"渲染分辨率: {_rs:F2}");
        y += 18;
        _rs = GUI.HorizontalSlider(new Rect(x, y, w, 18), _rs, 0f, 2f);
        y += 22;

        // 渲染开关
        GUI.Label(new Rect(x, y, w, 20), "── 渲染设置 ──"); y += 20;
        _shadow = GUI.Toggle(new Rect(x, y, w, 18), _shadow, " 阴影"); y += 20;
        _ss = GUI.Toggle(new Rect(x, y, w, 18), _ss, " 软阴影"); y += 20;
        if (_shadow)
        {
            GUI.Label(new Rect(x, y, w, 18), $"  阴影距离: {_sd:F0}"); y += 18;
            _sd = GUI.HorizontalSlider(new Rect(x, y, w, 18), _sd, 0, 200); y += 22;
        }
        _hdr = GUI.Toggle(new Rect(x, y, w, 18), _hdr, " HDR"); y += 20;
        _msaa = GUI.Toggle(new Rect(x, y, w, 18), _msaa, " MSAA"); y += 20;
        _aniso = GUI.Toggle(new Rect(x, y, w, 18), _aniso, " 各向异性"); y += 20;
        string[] texLabels = {"原始", "1/2", "1/4", "1/8", "16/1"};
        GUI.Label(new Rect(x, y, w, 18), $"纹理精度: {texLabels[_texLod]} (越低越省显存)"); y += 18;
        _texLod = (int)GUI.HorizontalSlider(new Rect(x, y, w, 18), _texLod, 0f, 4f); y += 24;

        // 特效
        GUI.Label(new Rect(x, y, w, 20), "── 特效组件 ──"); y += 20;
        _postfx = GUI.Toggle(new Rect(x, y, w, 18), _postfx, " PostFX (关掉提升最大!)"); y += 20;
        _reflProbe = GUI.Toggle(new Rect(x, y, w, 18), _reflProbe, " 反射探针 (基本无效果)"); y += 20;
        _roomLight = GUI.Toggle(new Rect(x, y, w, 18), _roomLight, " 房间灯光 (省2帧)"); y += 20;
        _vfog = GUI.Toggle(new Rect(x, y, w, 18), _vfog, " 体积雾 (基本无效果)"); y += 20;

        // 倍速
        GUI.Label(new Rect(x, y, w, 18), $"── 倍速: {_spd:F2}x ──"); y += 18;
        _spd = GUI.HorizontalSlider(new Rect(x, y, w, 18), _spd, 0.25f, 10f); y += 22;
        float bw = 55;
        if (GUI.Button(new Rect(x, y, bw, 20), "0.5x")) _spd = 0.5f;
        if (GUI.Button(new Rect(x+bw+4, y, bw, 20), "1x")) _spd = 1f;
        if (GUI.Button(new Rect(x+bw*2+8, y, bw, 20), "2x")) _spd = 2f;
        if (GUI.Button(new Rect(x+bw*3+12, y, bw, 20), "4x")) _spd = 4f;
        if (GUI.Button(new Rect(x+bw*4+16, y, bw, 20), "8x")) _spd = 8f;
        y += 28;
// 帧率限制
GUI.Label(new Rect(x, y, w, 20), $"── 帧率上限: {(_fpsLimit > 0 ? _fpsLimit.ToString() : "不限")} ──"); y += 20;
float fbw = 50;
if (GUI.Button(new Rect(x, y, fbw, 22), "不限")) _fpsLimit = -1;
if (GUI.Button(new Rect(x+fbw+4, y, fbw, 22), "20")) _fpsLimit = 20;
if (GUI.Button(new Rect(x+fbw*2+8, y, fbw, 22), "24")) _fpsLimit = 24;
if (GUI.Button(new Rect(x+fbw*3+12, y, fbw, 22), "30")) _fpsLimit = 30;
if (GUI.Button(new Rect(x+fbw*4+16, y, fbw, 22), "45")) _fpsLimit = 45;
if (GUI.Button(new Rect(x+fbw*5+20, y, fbw, 22), "60")) _fpsLimit = 60;
y += 26;
// 第二行预设：常见高刷
if (GUI.Button(new Rect(x, y, fbw, 22), "75")) _fpsLimit = 75;
if (GUI.Button(new Rect(x+fbw+4, y, fbw, 22), "90")) _fpsLimit = 90;
if (GUI.Button(new Rect(x+fbw*2+8, y, fbw, 22), "120")) _fpsLimit = 120;
if (GUI.Button(new Rect(x+fbw*3+12, y, fbw, 22), "144")) _fpsLimit = 144;
if (GUI.Button(new Rect(x+fbw*4+16, y, fbw, 22), "240")) _fpsLimit = 240;
if (GUI.Button(new Rect(x+fbw*5+20, y, fbw, 22), "999")) _fpsLimit = 999;
y += 26;
// 微调（按住可连续调整）
GUI.Label(new Rect(x, y, 40, 22), "微调:");
if (GUI.RepeatButton(new Rect(x+42, y, 36, 22), "-10") && _fpsLimit > 0) _fpsLimit = Mathf.Max(1, _fpsLimit - 10);
if (GUI.RepeatButton(new Rect(x+82, y, 30, 22), "-1") && _fpsLimit > 0) _fpsLimit = Mathf.Max(1, _fpsLimit - 1);
if (GUI.RepeatButton(new Rect(x+116, y, 30, 22), "+1") && _fpsLimit > 0) _fpsLimit = Mathf.Min(999, _fpsLimit + 1);
if (GUI.RepeatButton(new Rect(x+150, y, 36, 22), "+10") && _fpsLimit > 0) _fpsLimit = Mathf.Min(999, _fpsLimit + 10);
y += 28;

// 应用
if (GUI.Button(new Rect(x, y, w, 30), "应 用 设 置"))
Apply();
GUI.EndGroup();
}
}
