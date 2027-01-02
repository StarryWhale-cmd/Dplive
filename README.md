# Dplive

<p align="center"><img src="mobile/unity/DeskPetMobile/Assets/Art/AppIcon/source.png" alt="Dplive 手机版 App 图标" width="160"></p>

Dplive 是一个由 **Live2D 模型驱动**的桌宠程序，包含两个端：**Dplive 桌面版**（Windows，Electron + Live2D，支持 **Live2D Cubism 4/5** 模型）和 **Dplive 手机版**（Android，Unity + Live2D Cubism SDK，支持 **Live2D Cubism 3/4/5** 模型）。两端共享同一套剧情/聊天/多人剧场数据格式；模型不随仓库分发，APIKey 由用户自填。

> 本仓库为干净公开仓库；**不包含任何皮套/模型、贴图、APIKey、用户聊天/设置数据、测试截图/日志或构建产物**。模型请自行从作者发布页获取并遵守作者授权。

## 下载

| 版本 | 平台 | GitHub Release | 附件 | 说明 |
|---|---|---|---|---|
| **Dplive 桌面版 v0.1.2** | Windows 10/11 x64 | [release-0.1.2](https://github.com/StarryWhale-cmd/Dplive/releases/tag/release-0.1.2) | `Dplive-桌面版-v0.1.2-win64.zip` | 便携包：解压后双击 `Dplive.exe`；首次启动选择模型文件夹；v0.1.2 含剧情选项/结局预设、聊天头像、会话独立设置、选项台词回复、引号聚焦与剧情口型修复等 |
| **Dplive 手机版 v0.3.37** | Android 7+ | [release-0.3.37](https://github.com/StarryWhale-cmd/Dplive/releases/tag/release-0.3.37) | `DeskPet-release-0.3.37.apk` | 单 APK；支持 Cubism 3/4/5；含工作台「」工具栏与剧情固定说话时长；已知输入框问题与临时办法见手机版说明 |

- 桌面 zip：解压后目录内含 `Dplive.exe`、Electron 运行库、`resources/app/`、`使用前必读.txt`、`第三方声明与许可.txt`、`LICENSE.txt`、`版本信息.txt`。**不要单独拷走 exe 运行**（缺运行库无法启动）。
- 手机 APK SHA256：`626785270cea78d81ad08afc1748d72e7b43115c5e69bec5be46a64c57cea88b`（30,655,128 bytes）。
- 桌面 zip SHA256：`bbbfa34f4a0f277a444e1c1888da5adc9355ed5e1cadce09603df7c3a1aab306`（115,167,634 bytes）；Release 附件创建后以此为准。

## 仓库结构

```
Dplive/
├─ README.md                本文件（双端总览/下载/许可）
├─ LICENSE                  项目自身许可（PolyForm Noncommercial 1.0.0）
├─ THIRD_PARTY_NOTICES.md   合并版第三方组件、模型、Live2D 等声明
├─ desktop/                 Dplive 桌面版（Electron/JS 源码 + 文档 + 打包脚本）
│  ├─ README.md / 使用说明.md / 开发记录.md / 参数说明.md
│  ├─ main.js / preload*.js / devserver.js / package*.json
│  ├─ renderer/ / tools/ / assets/icon.png
│  └─ docs/                 实现要点/踩坑/物理/M3 修复/跨端指南等
└─ mobile/                  Dplive 手机版（Unity 工程 + 文档）
   ├─ unity/DeskPetMobile/  Assets/Scripts、Assets/Editor、ProjectSettings、Packages 等
   └─ docs/                 手机端使用说明/工作日志/踩坑手册/设计/物理/跨端指南等
```

## 快速开始（桌面版）

1. 从 [Release release-0.1.2](https://github.com/StarryWhale-cmd/Dplive/releases/tag/release-0.1.2) 下载 `Dplive-桌面版-v0.1.2-win64.zip` 并完整解压（不要直接在压缩包里运行）。
2. 双击 `Dplive.exe`。首次启动会弹出向导：选择包含 `model3.json` 的模型文件夹（模型需自备并遵守作者授权，仓库/Release 都不附带模型）。
3. 右键桌宠打开设置；聊天/多人剧场等需要大模型 API 的功能请自行在设置里填写 APIKey（只保存在本机，不上传仓库）。
4. 详细操作见 [desktop/使用说明.md](desktop/使用说明.md)、[desktop/README.md](desktop/README.md)；开发维护/踩坑见 [desktop/开发记录.md](desktop/开发记录.md)。

开发调试：`cd desktop && npm install && npm start`；Windows 打包脚本见 `desktop/打包便携版.bat` / `desktop/打包分发版.bat`。

## 快速开始（手机版）

- 从 [Release release-0.3.37](https://github.com/StarryWhale-cmd/Dplive/releases/tag/release-0.3.37) 下载 APK 安装；支持 Android 7+，实测 Android 16/17（8GB/9GB 内存机型未覆盖）。
- 首次使用请按手机版说明导入自己的模型/授权文件；手机端同样**不附带模型、不附带 APIKey**。
- 已知问题：多人剧场的输入框连续点击有时不弹出键盘（P1，用户已知并接受不修；Help/说明里有临时办法），后续版本必须修；详见 [mobile/docs/手机端使用说明.md](mobile/docs/手机端使用说明.md)。
- 其他文档：`mobile/docs/工作日志.md`、`mobile/docs/手机端踩坑与决策手册.md`、`mobile/docs/design/M3-物理效果与实现.md`、`mobile/docs/聊天与多人剧情-实现要点.md`、`mobile/docs/剧情模式实现与避坑指导（来自桌面端）.md`。

## 已知问题与边界

- **只提供程序，不提供模型**：模型「DeepSeek-chan（大肥鱼）」等由各自作者发布，授权禁止重新分发；请自行从作者原始发布页下载并在程序中导入。仓库与 Release 不包含 `.moc3`/`.model3.json`/贴图/exp3/motion3 或降采样贴图。
- **不提供 APIKey**：聊天/多人/AI 功能需要用户自填 OpenAI 兼容 API；密钥仅保存在本机，不提交仓库。
- **桌面版**：Windows / Electron 33 便携版，未做代码签名（首次运行可能有 SmartScreen 提示），无自动更新；模型能力因模型而异（大肥鱼完整支持，其他模型按参数/表情/动作降级）；AI 表情依赖所选大模型，用户明确要求做表情但 AI 漏写标签时有本地兜底；语境视线为本地自动规则（不是 AI 输出）。
- **手机版**：Android 7+；已知输入框 P1 + 临时办法；其余模型/设备兼容性边界以手机版说明为准。
- 公开内容仅程序源码与文本开发资料；测试截图、录屏、QA 证据、`Logs/`、`debug/`、模型/Key/本地设置均不进入仓库。

## 开发文档索引

- 桌面：`desktop/README.md`、`desktop/使用说明.md`、`desktop/开发记录.md`、`desktop/发布与备份.md`、`desktop/参数说明.md`
- 桌面实现/踩坑：`desktop/docs/聊天与多人剧情-实现要点.md`、`desktop/docs/聊天与多人-稳定性修复汇总.md`、`desktop/docs/剧情模式实现与避坑指导（来自桌面端）.md`、`desktop/docs/通用开发经验.md`、`desktop/docs/M3-物理效果与实现（来自手机端）.md`、`desktop/docs/M3-修复-艾莲眨眼带动身体抽动（来自桌面端）.md`
- 手机：`mobile/docs/手机端使用说明.md`、`mobile/docs/工作日志.md`、`mobile/docs/手机端踩坑与决策手册.md`、`mobile/docs/剧情模式实现与避坑指导（来自桌面端）.md` 等
- 共享第三方说明：`THIRD_PARTY_NOTICES.md`；项目自身许可：`LICENSE`

## 许可与致谢

- **本项目自身代码**采用 **PolyForm Noncommercial License 1.0.0**（源码公开、非商业使用，不是 OSI 定义的开源），版权：`Copyright (c) 2026 StarryWhale-cmd`；完整文本见 [LICENSE](LICENSE)。
- 本项目参考了 [Rockau/DeepFish-desktop-pet](https://github.com/Rockau/DeepFish-desktop-pet)（PolyForm Noncommercial License 1.0.0；必须保留 `Required Notice: Copyright (c) 2026 Rockau`）；完整第三方署名、模型/Live2D/Electron/pixi/手机 SDK 等许可见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。**第三方条款不被本项目许可覆盖**。
