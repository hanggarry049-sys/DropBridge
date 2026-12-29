# DropBridge2

把文件夹拖进屏幕角落，随时双击气泡打开。常用的气泡会长大，闲置的会慢慢缩小并向角落靠拢。

**[下载 Windows x64 免安装版](https://github.com/hanggarry049-sys/DropBridge/releases/download/v2.8.0/DropBridge2-v2.8.0-win-x64.zip)** · [v2.8.0 更新说明](https://github.com/hanggarry049-sys/DropBridge/releases/tag/v2.8.0) · [使用与构建](DropBridge2/DropBridge2-2.8.0.md)

<p align="center">
  <img src="DropBridge2/docs/DropBridge2-preview.webp" width="800" alt="DropBridge2 操作动画。把文件夹拖进桌面一角，双击气泡打开，常用的气泡会逐渐长大。">
</p>

**下载宣传片**（27.5 秒，1080p）　[中文横屏](https://github.com/hanggarry049-sys/DropBridge/releases/download/v2.8.0/Promo-DropBridge2-ZH-16x9.mp4) · [中文竖屏](https://github.com/hanggarry049-sys/DropBridge/releases/download/v2.8.0/Promo-DropBridge2-ZH-9x16.mp4) · [English](https://github.com/hanggarry049-sys/DropBridge/releases/download/v2.8.0/Promo-DropBridge2-EN-16x9.mp4)

动画使用示例文件夹，压缩了时间来展示气泡的变化。[查看程序实际渲染效果](DropBridge2/docs/preview-2.8.0.png)

## 开始使用

1. 在 Windows 10 或 11 x64 上解压下载包，运行 `DropBridge2.exe`。已包含 .NET 运行时。
2. 打开一个未最大化的资源管理器窗口，把文件夹拖到屏幕角落亮起的扇形区域。
3. 双击气泡打开文件夹。在扇区内拖动可以调整位置，右键托盘图标可以进入设置和预览。

**拖放提示**　拖到 Windows 桌面空白处只创建快捷方式。拖入普通资源管理器窗口时，Windows 可能移动或复制原文件夹，包括在窗口里打开的「桌面」目录。按 Esc 可取消。

[DropBridge2 源码与测试](DropBridge2/) · [旧版侧边栏下载](https://github.com/hanggarry049-sys/DropBridge/releases/tag/v1.0.1)

---

## DropBridge 1.0.1 侧边栏

以下说明适用于旧版 `DropBridge.exe`。两个版本的数据分别保存。

把常用文件夹"挂"在屏幕边缘，随资源管理器出现、随时取用。

拖动一个文件夹到屏幕侧边的区域，它就变成一个悬浮图标停在那儿。之后你在任何一个文件夹里干活，只要切回资源管理器，这些图标就在手边——双击即打开。长时间没用的会缓慢下沉（默认只累计电脑运行时的时长，关机 / 睡眠期间不计入），重要的可以放到顶部常驻区，永不下沉。

**⬇ [下载旧版 v1.0.1](https://github.com/hanggarry049-sys/DropBridge/releases/tag/v1.0.1)** ｜ Windows 10 / 11 · x64 · 免安装 · 无需预装 .NET

<p align="center">
  <img src="docs/overview.svg" width="820" alt="DropBridge 界面示意图：左侧贴边的悬浮条 + 右侧资源管理器窗口">
</p>
<p align="center"><sub>示意图（非截图）</sub></p>

## 快速开始

1. 从 [Releases](https://github.com/hanggarry049-sys/DropBridge/releases/tag/v1.0.1) 下载 `DropBridge-vX.Y.Z-win-x64.zip` 并解压。**免安装**，不需要管理员权限。
2. 双击 `DropBridge.exe`。程序常驻系统托盘，不占任务栏。
3. 打开任意资源管理器窗口，把想常驻的文件夹拖到屏幕**侧边区域**。
4. 松手，图标就留在那儿了。

> **首次运行会被 Windows 拦一下。** 程序没有购买代码签名证书，SmartScreen 会提示「Windows 已保护你的电脑」。点 **更多信息 → 仍要运行** 即可。
> 想确认安全，可以先核对压缩包里的 `SHA256.txt`，程序不提权、只在你主动开启自启时才碰注册表。

## 用法

| 操作 | 效果 |
| --- | --- |
| 拖动文件夹到侧边区域 | 添加悬浮图标 |
| 双击悬浮图标 | 打开该文件夹 |
| 拖动图标到资源管理器窗口 | 同盘 = 移动（图标随之移除）；跨盘 = 复制（图标保留） |
| 拖动图标到顶部**常驻区** | 固定，永不下沉 |
| 拖动图标到底部**移除区** | 移除图标（不影响原文件夹） |
| 右键托盘图标 | 设置 / 打开数据目录 / 暂停下沉 / 整理排列 / 清空 / 退出 |

悬浮条**只在资源管理器位于前台且未最大化时出现**，切到别的程序立即隐藏。常驻区和移除区平时不可见，只有拖动图标时才会显现。

## 设置项

托盘图标右键 → 设置：

- 停靠侧（左 / 右）
- 下沉速度（像素 / 小时，0 = 不老化）
- 关机时段的下沉计时（不计入 / 按 20% / 按 50% / 照常计入）
- 侧边区域宽度（占屏宽 5% ~ 40%）
- 顶部常驻区占比（0 ~ 50%）
- 图标尺寸（48 / 64 / 80）
- 开机自启
- 暂停下沉

设置与图标数据保存在 `%LOCALAPPDATA%\DropBridge`。

## 系统要求

- Windows 10（1607 及以上）/ Windows 11
- x64
- **无需预装 .NET** —— exe 已自包含运行时，解压即用

## 卸载

程序不装服务、不留后台进程。退出托盘图标后：

1. 删除 `DropBridge.exe`
2. 删除 `%LOCALAPPDATA%\DropBridge` 目录

如果开过「开机自启」，勾掉设置里的开关即可移除注册表项
（`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `DropBridge`）。

## 已知限制

- 只在**主显示器**上显示，按主屏工作区定位。
- 资源管理器**最大化时隐藏** —— 需要悬浮条的通常是多窗口并排搬运的场景。
- 拖回资源管理器走的是同盘「移动」语义：文件夹被搬走后，原来的记录自然失效。
- 不监听文件夹在系统里的改名 / 移动，被改动过的记录需要移除后重新拖入。

## 从源码构建

需要 .NET 8 SDK（<https://dotnet.microsoft.com/download/dotnet/8.0>）。

```bat
:: 双击运行即可，产物落在 publish\DropBridge.exe
publish.bat
```

`build.bat` 只编译不打包，调试用。

## 许可

[MIT](LICENSE) —— 随便用、随便改、随便转发，保留版权声明就行。
