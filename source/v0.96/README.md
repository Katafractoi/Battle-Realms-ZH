# v0.96 · Steam Build 27655118

## 生成玩家包

在 Windows 仓库根目录执行：

```powershell
python source/v0.96/package.py
```

需要 Python 3.10+ 和 Windows 自带的 .NET Framework 4.x 编译器。输出 `BRZH-v0.96-Steam-build27655118.zip`，同名文件已存在时不会覆盖。打包使用已锁定的差分，不需要旧版游戏、原始字体、Pillow 或联网。请将整个 ZIP 解压到游戏目录外，按[玩家说明](installer/player-README.txt)操作。GitHub 自动下载的源码 ZIP 不是玩家包。

## 适配范围

- AppID 1025600，Windows 英文资源。Steam 实装的 37 项中，35 项英文原件与 Build 25733254 一致，直接使用 [v0.95 r2](../v0.95/README.md) 的 23 个 AI、11 个剧情包及 1 个地图包差分；本目录只保存两个新版界面差分。
- `Interface_Text.H2O` 从 409 个条目扩展到 904 个；按两份目录表、文件名表和文本 ID 定位，不再套用旧的条目序号。迁移 29 份 ENG 文本；其他语言的文本段保持原样。游戏内选择 English，不要选尚不完整的官方 ZH。
- [additions.csv](additions.csv) 独立保存 112 条新增记录及原来仅为 `y` 的乌克兰语选项（Front_End 427）。两条英文改动（WOTW_Front_End 1031、1067）保留原译，不以新版英文覆盖。总计 6,695 条：4,458 条界面、2,117 条剧情、97 个地图标题、23 个 AI 名称。
- 沿用吉祥宋的 10 个字号与 45 张图集。只在原有空白区域补绘“卸均渲详赞踩”，旧字符的图集位置、字宽和像素不变。新版 UI 按文件名重放龙、莲、蛇三个科技树的 6 处字段改动，不覆盖新版其他控件。
- 安装器同时检查 Steam 状态、Build ID、两份清单摘要、差分与资源哈希。升级只接受认证过的 v0.95 r1/r2 原版备份或当前版本的备份。即使整套旧备份完好，两个已变更文件的英文底本也必须来自本版。缺少可信底本时请先用 Steam 验证，不要改版本号放行。
- 本机 1.62 英文原版在缺少 `Mods` 目录时，打开模组管理器会退出；只新增空目录即可正常打开。安装器仅在缺失时创建此目录，不写入或清理任何模组。还原同样保留该目录。

## 实机验证与边界

在 Steam 1.62（Build 27655118）实测了渲染器设置、模组管理器、魔潮开局和结算、教程字幕与神龙族科技树。回读安装结果后，旧版 5,829 条含汉字的文本逐字一致。未完整通关战役。

该版本的模组管理器在 `Mods` 中查找 `.xlsx` 玩法数据表，不能直接挂载这里的 H2O 和 INI。游戏主程序内置的魔潮倒计时 `NEXT WAVE IN` 及原版快捷键示意图仍为英文；补丁不改游戏 EXE。

## 验证和重新生成差分

以下操作供维护者使用。调用 v0.95 中的 H2O 解码工具；在 Visual Studio x64 开发者命令行中运行 `source/v0.95/native/build.ps1` 生成 `blast_buffer_wrapper.dll`。按 [requirements-font.txt](../v0.95/requirements-font.txt) 安装 Pillow 12.2.0。不要用 `python -O` 运行旧版编解码器。

```powershell
$dll = (Resolve-Path 'source/v0.95/native/blast_buffer_wrapper.dll').Path
# 从已安装的汉化副本回读，检查锁定的目标、每条译文、全部字号及三个科技树。
python source/v0.96/verify.py --root '<本版已汉化副本>' --blast-dll $dll

# 只有重新制作界面差分时，才需要旧版英文原件和作者授权的原始 TTF。
python source/v0.95/tools/build_resources.py --base-root '<25733254 英文副本>' --output '<旧汉化副本>'
python source/v0.96/port.py --base-root '<27655118 英文副本>' --legacy-zh '<旧汉化副本>' --ttf '<吉祥宋 TTF>' --blast-dll $dll --output '<全新差分目录>'
```

`port.py` 只读两个输入目录，先核验来源，再输出 `patch-manifest.json`、`patches/23.brzh.gz` 和 `patches/36.brzh.gz`。它不改安装器的信任常量。维护者更新差分时须核对生成结果、同步安装器清单摘要并重新编译和回归测试；新旧版本清单不可混用。使用已有差分重打包无需重新生成字体。

[原始许可及字体声明](../v0.95/licenses/README.md) 继续适用。玩家包和源码均不含完整游戏归档、原始 TTF 或玩家数据。
