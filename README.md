# Battle Realms 简体中文补丁

**v0.96 测试版适用于 Battle Realms: Zen Edition 的 Windows Steam 版，游戏版本 1.62，Build 27655118。** 使用英文文本资源（English / ENG），保留 v0.95 原有中文，补齐魔潮、模组管理器、创意工坊等新版界面。

**[下载 v0.96 汉化安装包](https://github.com/Katafractoi/Battle-Realms-ZH/releases/download/v0.96/BRZH-v0.96-Steam-build27655118.zip)** · [版本说明](https://github.com/Katafractoi/Battle-Realms-ZH/releases/tag/v0.96) · [文件校验](https://github.com/Katafractoi/Battle-Realms-ZH/releases/download/v0.96/SHA256SUMS-v0.96.txt)

请下载 `BRZH-v0.96-Steam-build27655118.zip`，不要选 `Source code` 或 `-source.zip`。**不要在新版上运行旧的 v0.95 安装器。**

## 安装与还原

1. 等待 Steam 更新完成。退出游戏，先备份存档。在 Steam 库右键游戏 → 管理 → 浏览本地文件，找到游戏根目录。
2. 将下载的 ZIP 完整解压到游戏目录外的普通文件夹，运行 `BR汉化安装器.exe`，填写游戏根目录。
3. 输入 `1` 安装，或输入 `2` 还原。完成或报错后，按键盘 **Esc** 退出。

从 v0.95 升级时，请保留 `BRZH-backups`。若 Steam 只替换了界面包，安装器可以从通过校验的 r1/r2 备份中复用未变的英文原件。缺文件、无有效备份或有未知修改时，先另存个人 MOD 和存档，再用 Steam 验证游戏文件。还原只会写回 **27655118** 的英文资源。详见[安装说明](source/v0.96/installer/player-README.txt)。

## 范围与已知限制

已汉化**兵种、建筑、操作界面和剧情字幕**。本项目借助 GPT-6 制作，并进行人工文本校对。**剧情尚未完整通关测试，未在“学习版”测试**，仍可能有漏译、措辞或显示问题。

游戏内的模组管理器读取玩法数据表，不能直接挂载本补丁的界面、字体和剧情资源。请使用安装器切换。魔潮的 `NEXT WAVE IN` 倒计时文字内置在游戏主程序中，快捷键示意图也保留英文。

## 反馈

请在 [Issues](https://github.com/Katafractoi/Battle-Realms-ZH/issues) 提供**截图和出现位置**（菜单、关卡或台词），能复现时附上操作步骤。

[v0.96 构建、验证与适配说明](source/v0.96/README.md) · [历史版 v0.95 r2（仅限 Build 25733254）](https://github.com/Katafractoi/Battle-Realms-ZH/releases/tag/v0.95) · [v0.95 技术资料与授权说明](docs/technical-reference.md)
