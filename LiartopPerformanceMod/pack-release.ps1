# 一键打包发布脚本
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$version = "1.0"
$outDir = Join-Path $root "release"
$pkgName = "LiartopPerformanceMod-v$version"
$pkgDir = Join-Path $outDir $pkgName

# 清理旧的
if (Test-Path $pkgDir) { Remove-Item $pkgDir -Recurse -Force }
New-Item -ItemType Directory -Path $pkgDir | Out-Null

# 构建 Release（如果还没构建过会自动构建）
dotnet build "$root\LiartopPerformanceMod.csproj" -c Release | Out-Null

# 找到 dll
$dll = Get-ChildItem "$root\bin\Release\net6.0\LiartopPerformanceMod.dll" -ErrorAction SilentlyContinue
if (-not $dll) {
    $dll = Get-ChildItem "$root\bin\Debug\net6.0\LiartopPerformanceMod.dll"
    Write-Host "[警告] 未找到 Release 构建，使用 Debug 版本" -ForegroundColor Yellow
}

# 复制 dll 到 BepInEx/plugins 结构
$pluginDir = Join-Path $pkgDir "BepInEx\plugins"
New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null
Copy-Item $dll.FullName $pluginDir

# 生成 README
$readme = @"
================================================
Liartop Performance Mod v$version
骗人山的魔理沙 性能优化 Mod
================================================

【功能】
- F1 菜单：实时调节渲染分辨率、阴影、特效、帧率
- F3 切换：FPS 显示模式
- 启动自动：移除选项按钮和角色头像的逐个出现延迟

【需求】
- 游戏版本：1.0.5（其他版本未测试）
- BepInEx 6 IL2CPP-x86

【安装】
1. 装好 BepInEx 6 IL2CPP-x86 到游戏根目录
2. 首次启动游戏让 BepInEx 生成 plugins 文件夹
3. 关闭游戏
4. 把 BepInEx 文件夹整体合并到游戏目录
5. 启动游戏，按 F1 打开菜单

【配置文件】
<游戏目录>\BepInEx\config\LiartopPerfMod.json

【已知问题】
- 不支持 Switch 版
- 改窗口分辨率会破坏无边框模式，已移除
- 选项过渡动画速度与帧率相关，无法修复
"@
$readme | Out-File -FilePath (Join-Path $pkgDir "README.txt") -Encoding UTF8

# 打包 zip
$zipPath = Join-Path $outDir "$pkgName.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$pkgDir\*" -DestinationPath $zipPath

Write-Host ""
Write-Host "打包完成！" -ForegroundColor Green
Write-Host "输出：$zipPath" -ForegroundColor Cyan
Write-Host "大小：$([math]::Round((Get-Item $zipPath).Length / 1KB, 2)) KB"
