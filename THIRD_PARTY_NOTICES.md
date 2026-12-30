# 第三方组件与授权

本程序（Dplive 桌面版）使用了以下第三方组件。发布/分发本程序时请**保留本文件**。

| 组件 | 版本 | 许可 | 位置 / 说明 |
|---|---|---|---|
| Electron | 33.4.11 | MIT（内含 Chromium，附 `LICENSES.chromium.html`） | 便携版运行时（约 250MB），**只出现在分发包里，不进源码仓库** |
| pixi.js | 6.5.10 | MIT | `renderer/vendor/pixi.min.js` |
| pixi-live2d-display | 0.4.0 | MIT | `renderer/vendor/cubism4.min.js`（构建产物，另改了裁剪蒙版缓冲大小） |
| Live2D Cubism Core | 5.x | Live2D 专有许可（Redistributable Code） | `renderer/vendor/live2dcubismcore.min.js`，见下方说明 |
| fzstd | 0.1.1 | MIT | 主进程里解 zstd 会话日志 |

### Live2D Cubism Core 说明

`renderer/vendor/live2dcubismcore.min.js` 是 Live2D Inc. 的专有文件，文件头明确写着
「This file corresponds to the "Redistributable Code" in the agreement」。

- ✅ 可以**作为本应用的一部分**一起发布（这就是 Redistributable Code 的含义）
- ❌ 不要单独再分发 Cubism SDK、不要修改该文件、不要用于 Live2D 以外的用途
- 本程序没有修改它（只修改了 `cubism4.min.js` 里的 `_clippingMaskBufferSize`）
- 完整条款见 Live2D 官网的 Cubism SDK 许可协议

---

## 参考与致谢（互动玩法 / 设计的参考对象）

本程序在**互动玩法、部分参数与部分气泡台词**上参考了以下项目（**不包含、也不分发它们的源代码、可执行文件、模型/贴图/动作等资源文件**；相关功能由本项目用 JavaScript / Electron 独立实现）。

### DeepFish-desktop-pet（作者 Rockau）

- 仓库：<https://github.com/Rockau/DeepFish-desktop-pet>
- 许可：**PolyForm Noncommercial License 1.0.0**（源码公开、**非商业**使用；不是 OSI 定义的开源）
  - 许可全文：<https://polyformproject.org/licenses/noncommercial/1.0.0/>
  - 仓库里的 LICENSE：<https://github.com/Rockau/DeepFish-desktop-pet/blob/main/LICENSE>
  - 其 LICENSE 要求保留的版权声明：
    > Required Notice: Copyright (c) 2026 Rockau
- 本项目参考了它的哪些内容：
  - **rua 鱼交互**：按住揉头的做法——头朝手的反方向转（水平 22° / 垂直 14° / 歪头 7°）、眼睛开度 0.45 + 笑眼、
    靠两侧单闭那只眼（0.65 进 / 0.5 出迟滞）、抚摸时头弹簧 `k=150 / c=14`、松手先回正再演"摸后"分档反应、
    只累计真的在动的时间（对照其 `src/FishPet/PetWindow.Touch.cs`）
  - 互动玩法思路：戳不同部位有反应、拖太快会晕、羁绊五级随陪伴成长、到点提醒（午饭/睡觉）、悬停时的台词、
    Agent 在话里用〔动作〕控制她的身体
  - **部分气泡台词**：戳一戳、摸头/rua、悬停、到点提醒、待机闲聊等短句在参考互动玩法时也参考了其台词表达，
    已按本项目语境改写/调整；**剧情文本为本项目原创**
  - 慢眨眼 / wink 的节奏与呼吸感（按它的思路重做）
- 资源与许可状态：本项目没有复制或分发 DeepFish 的源代码、可执行文件、模型/贴图/动作资源；上述参数、玩法与部分气泡台词
  为参考后自行实现/改写，剧情文本为本项目原创。
- 用途说明：按该许可，上述参考只适用于**非商业**用途（个人学习、研究、爱好项目、公益/教育机构等）。本项目为
  **免费、公开源码的非商业项目**，不作任何商业用途：不售卖、不付费分发、不捆绑商业产品；本项目也不会将上述参考内容用于商业用途。
  复用/再分发本项目时，请同样遵守非商业限制及 DeepFish 的许可要求（含上方 `Required Notice`）。
- 另外按其 README 的表述，宣传/介绍 DeepFish 时建议写「源码公开、非商业使用」，不要称 DeepFish 为「开源」；
  这只是对 DeepFish 项目的说明，本项目自身为免费、公开源码的非商业项目。

### DeepFish 自身的署名（转引自其 README，一并致谢）

- 上游代码：**WHALEL2D** by **Ssssshaiiko** — <https://github.com/Ssssshaiiko/WHALEL2D>（B 站 BV1zf4A6CEKL）
- 角色原型：上善无形「溟月」；人设：ZipZipPipe（DeepSeek 女仆版）；原画及拆分：神宫凉子；
  Live2D 建模：霓虹猫_NeonNeko；模型来源：神宫凉子免费配布模型（B 站 BV1KmxY66EZ3）；角色设定许可：CC BY-NC-SA 4.0

### 其它参考对象（仅思路，无代码）

- [chieri-live2d](https://github.com/lizitc/chieri-live2d)：部位反应清单、困了会打盹/睡着、叫醒有完整序列
- [WhaleIsle 桌宠 GDD](https://github.com/ChisaAlter/WhaleIsle/blob/main/docs/superpowers/specs/2026-09-15-desktop-pet-game-design.md)：轻度照顾感、不做死亡惩罚
- [Desktop Mate](https://store.steampowered.com/app/3301060/Desktop_Mate/)：陪伴感优先

---

## 皮套（Live2D 模型）及其授权 —— 重点

**本仓库 / 本分发包都不包含任何模型文件**：没有 `.moc3`、没有 `.model3.json`、
没有贴图、没有表情（`Exp3/*.exp3.json`）和动作（`Animation/*.motion3.json`），
也**没有**由模型贴图降采样出来的 `assets/tex`（那些贴图只会在**使用者本机**生成）。

模型「DeepSeek-chan（大肥鱼）」由第三方**免费公开配布**，其授权里明确写着：

> ❌ 禁止擅自重新分发模型文件 —— 不得将完整模型文件重新上传至网盘、素材网站或其他平台，供他人直接下载。
> 如需向他人推荐，请分享作者发布的**原始获取页面**。

因此：

- 使用者需要**自己**去作者发布页下载模型，解压后在程序里点「选择皮套文件夹」
- **不要**把模型文件夹打进发布包、不要上传到 GitHub / 网盘 / Release
- 程序本身只是加载器，不附带、不转发、不再分发模型

公开使用该模型制作内容时请注明：

> 模型名称：DeepSeek-chan（大肥鱼）
> 角色原型：上善无形「溟月」
> 人设：ZipZipPipe（DeepSeek 女仆版）
> 原画及拆分：神宫凉子
> Live2D 建模：霓虹猫_NeonNeko
> 模型来源：神宫凉子免费配布模型
> 角色设定许可：CC BY-NC-SA 4.0

---

## 本项目自身许可

本项目自身的源代码采用 **PolyForm Noncommercial License 1.0.0** 许可（源码公开、**非商业**使用，不是 OSI 定义的开源）。

- 版权：`Copyright (c) 2026 StarryWhale-cmd`
- 完整许可文本见仓库根目录 [LICENSE](LICENSE)
- 许可说明：<https://polyformproject.org/licenses/noncommercial/1.0.0>
- 上述第三方组件、模型、Live2D Cubism Core 等**各自的许可和署名要求不会被本项目许可覆盖**；分发/再使用本项目时仍需同时遵守本文件列出的第三方条款。

## 其它测试/文档提及的模型（均不随仓库分发）

- **薇薇安**：B 站 up 主「涉谷芒」相关模型；仅作为开发者本机测试模型在文档中提及，仓库不包含任何模型/贴图文件。
- **艾莲**：B 站 up 主「神宫凉子」相关模型；仅作为开发者本机测试模型/兼容性参考在文档中提及，仓库不包含任何模型/贴图文件。

以上模型的版权/许可归各自作者所有；使用者需自行从作者发布页获取并遵守其授权。

---

## 手机端（mobile/）额外组件与许可补充

本仓库同时包含 **Dplive 手机版**（`mobile/`）。

- 手机版基于 **Unity** 与 **Live2D Cubism SDK for Unity**；SDK/插件组件及其许可文本以 `mobile/unity/DeskPetMobile/Assets/Live2D/Cubism/LICENSE.md` 及 `mobile/` 内各组件随附的 LICENSE/NOTICE 为准（Live2D Open Software License / Proprietary Software License / Free Material License 等按原文件执行）。这些第三方许可**不被本项目自身许可覆盖**。
- 手机版使用的 Unity 包/其他第三方组件，其版权与许可以 `mobile/` 内各自随附文本为准。
- 手机版公开仓库**不包含** Live2D Cubism SDK 的 `Samples/Models` 示例模型、任何用户/作者皮套模型或贴图；模型需用户自行获得作者授权。
- 手机版已知问题（多人输入框 P1 + 临时办法）见 `mobile/docs/手机端使用说明.md`；手机端开发记录、踩坑手册与物理实现见 `mobile/docs/`。
- 手机端涉及的模型作者署名：大肥鱼（神宫凉子 / 霓虹猫_NeonNeko）、薇薇安（B 站 up 主 涉谷芒）、艾莲（B 站 up 主 神宫凉子）；均**不随仓库分发**，以作者发布页授权为准。
