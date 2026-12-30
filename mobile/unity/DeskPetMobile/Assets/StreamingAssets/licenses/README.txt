剧情字体授权说明
================

本目录包含应用内置剧情字体及其授权文本。字体均为 SIL Open Font License 1.1（OFL）开源字体；
未打包任何 Windows 系统字体（微软雅黑/宋体/楷体/等线/黑体均只作为选项显示名，实际使用下列开源等效字体）。

- StoryFonts/NotoSansSC-Regular.ttf ← 微软雅黑 / 默认无衬线等效
  来源：Google Fonts Noto Sans SC（variable font 实例化为 wght=400 后做 GB2312 常用字子集）
  授权：LICENSE-NotoSansSC-OFL.txt

- StoryFonts/NotoSerifSC-Regular.ttf ← 宋体 / 衬线（阅读感）等效
  来源：Google Fonts Noto Serif SC（variable font 实例化为 wght=400 后做 GB2312 常用字子集）
  授权：LICENSE-NotoSerifSC-OFL.txt

- StoryFonts/NotoSansSC-Light.ttf ← 等线等效
  来源：Google Fonts Noto Sans SC（wght=300 子集）
  授权：LICENSE-NotoSansSC-OFL.txt

- StoryFonts/NotoSansSC-Bold.ttf ← 黑体等效
  来源：Google Fonts Noto Sans SC（wght=700 子集）
  授权：LICENSE-NotoSansSC-OFL.txt

- StoryFonts/StoryKai-Regular.ttf ← 楷体等效
  来源：LXGW WenKai v1.530 Regular（https://github.com/lxgw/LxgwWenKai）
  修改：仅做 GB2312 常用字子集；按 OFL 保留字体名条款将子集内部名称改为 "Story Kai"（不再使用 LXGW/霞鹜保留名）
  授权：LICENSE-LXGWWenKai-OFL.txt

子集覆盖 ASCII、拉丁标点、通用标点、CJK 符号、全角字符、GB2312 全部汉字（6763 字）与内置剧情文本；
缺字时应用回退到系统默认字体，不影响阅读。


第三方导入解压库授权说明
================

- SharpCompress 0.50.12（MIT）、System.Runtime.CompilerServices.Unsafe 6.0.0（MIT）与 System.Text.Encoding.CodePages 8.0.0（MIT）用于读取 RAR4/RAR5/7z 压缩包与 GBK 文件名；
  SharpCompress 的 RAR 解码包含 `reference/unrar` 派生内容，按 UnRAR license 第 2 段要求随附完整声明；
  仅用于解压导入，不提供 RAR 压缩功能。完整文本见 LICENSE-SharpCompress-NOTICE.md。
- zip 与已解压文件夹导入不依赖上述库；所有导入不执行 exe。
