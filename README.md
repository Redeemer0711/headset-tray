# 耳机连接小工具（HeadsetTray）

一个 Windows 托盘小工具：**一眼看出蓝牙耳机有没有连上电脑**，可以替代 SoundSwitch 的“看耳机状态”功能。

![图标预览](图标预览.png)

## 功能

- 托盘图标实时显示状态：
  - 🟢 绿色耳机：耳机已连上，正在用它出声
  - 🟠 橙色耳机：耳机已连上，但默认输出还不是它
  - ⚪ 灰色喇叭：未连接耳机
- 耳机连上 / 断开时自动弹出**自绘通知卡片**（右下角淡入淡出，默认显示 5 秒自动消失，深/浅色主题自动跟随系统，不抢键盘焦点，点一下可立刻关闭），两行格式：`耳机 (vivo TWS 5)` / `已连接`（断开时为 `已断开`）；左侧是 vivo TWS 5 **简单白** 透明底产品效果图，第二行状态文字颜色随状态变化（绿=已连接 / 橙=已连接但非默认 / 红=已断开）
- 左键点图标：弹出当前状态详情
- 右键菜单：状态、默认输出、**开机自动启动**（一键开关）、打开蓝牙设置 / 声音设置、立即刷新、退出
- 单实例运行；无需安装任何运行库（只用 Windows 自带的 .NET Framework 4.x）

## 判断原理

通过 Windows 的 Core Audio API 探测：

1. 当前默认播放设备的名字属于“耳机类”（含 耳机 / Headphone / Headset / TWS / Buds / AirPods 等字样）→ **已连接且正在使用**
2. 默认输出不是耳机，但存在处于“活动”状态的耳机类输出端点 → **已连接，但不是默认输出**
3. 都没有 → **未连接耳机**

> 局限：判断的是“耳机是否作为音频设备连到这台电脑上”；耳机只连着手机不算。

## 使用

直接双击 `HeadsetTray.exe`（发布页附件或本地运行 `build.ps1` 编译生成）。

- Windows 11 默认会把新图标收进任务栏的 **^**（显示隐藏的图标）里，把它拖到任务栏上即可常驻。
- 开机自启：右键托盘图标 → 勾选 **开机自动启动**（写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，不需要管理员权限）。

完整图文说明见 [使用说明.md](使用说明.md)。

## 编译

需要 Windows 自带的 .NET Framework 4.x（`csc.exe`），不需要装任何 SDK：

```powershell
pwsh -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` 会：

1. 用 Windows 自带的 **Segoe Fluent Icons** 矢量图标字体渲染托盘图标（绿/橙耳机、灰喇叭）和程序图标（青绿渐变圆角徽章）
2. 打包成 16–256 多尺寸 `.ico`
3. 用 `csc` 编译 `HeadsetTray.cs`，把图标资源、通知用的 `earbuds_vivo_tws5.png` 与 DPI 感知清单内嵌进 `HeadsetTray.exe`

## 通知产品图素材来源

通知左侧耳机图为 **简单白** 配色，画面取自 [vivo TWS 5 官网](https://www.vivo.com.cn/vivo/vivotws5/) 官方配色展示视频（简单白款开盖耳机+双耳机悬浮渲染画面），抠成透明背景并补少量留白后保存为 `earbuds_vivo_tws5.png`，作为资源内嵌进程序。版权归 vivo 所有，仅作个人本地使用。

## 文件说明

| 文件 | 说明 |
|---|---|
| `HeadsetTray.cs` | 源代码（C# 5 / WinForms，无第三方依赖） |
| `build.ps1` | 生成图标 + 编译脚本 |
| `app.manifest` | DPI 感知清单（高分屏下托盘图标按实际像素清晰显示） |
| `earbuds_vivo_tws5.png` | 通知左侧的 vivo TWS 5 简单白透明底产品图（已内嵌进 exe） |
| `使用说明.md` | 详细使用说明 |
| `图标预览.png` | 新图标效果预览 |
| `HeadsetTray.exe`、`*.ico` | 编译产物（已 `.gitignore`，由 `build.ps1` 生成） |