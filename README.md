# EchoTrail

EchoTrail 是一款面向 Windows x64 的本地优先 AI 会议助手，适合在会议中同步查看逐字稿和滚动纪要。点击纪要中的时间戳可以回到对应发言，开启原声保存后还能回听录音。

## 开始使用

1. 在 [v2.5.10 发布页](https://github.com/WHY55-code/EchoTrail/releases/tag/v2.5.10) 选择 Windows x64 完整包（含 SenseVoice Small 和实时预览用的 Paraformer）。完整解压，保持 `EchoTrail.exe` 和 `local-speech` 在同一目录。建议使用 Windows 11 x64。
2. 双击主程序，分别确认纪要目录和录音目录。默认保存在“文档”下的“会议纪要”和“会议录音”。
3. 打开「配置 API」，填写自己的 OpenAI 兼容地址、密钥与模型，测试连接并保存。纪要生成依赖该服务。
4. 在腾讯会议、飞书、钉钉或 Zoom 桌面客户端入会，选择对应音源。点击「声音测试」确认有波形。需要录入自己的声音时勾选「我的麦克风」。
5. 点击「开始记录」。结束会议后等待转写与纪要补齐，再导出 Markdown。提前导出的文件会标记为草稿。

## 软件更新

点击顶栏「检查更新」可手动检查版本，在「会议设置」中可开关每日自动检查。更新会访问 GitHub Releases。2.3.25 及更早版本请使用完整包。2.3.26 用户请先退出并手动解压增量包覆盖主程序。详见 [升级说明](RELEASE_NOTES.md)。

## 记录与回看

- 在顶栏「术语库」中勾选人工智能、计算机和金融词包，可多选。点击「展开」可按类别浏览、编辑或批量粘贴词条，保存时自动去重并保留分组换行。
- 逐字稿默认开启实时预览，正文中的浅色文字约每 12 秒原位修正，定稿后用于纪要和保存。会议开始前可关闭预览。点击发言人标签可以修正姓名。重叠发言和短句可能无法准确区分。
- 标准纪要按议题合并问答，行动项优先按人梳理任务，极简摘要用 3～5 条短句概括重点。服务暂时不可用时，保留程序运行，恢复连接后可继续补齐。退出后待处理队列会丢失。
- 「保存原声」默认开启。用「原声回放」打开历史 WAV，可以按时间定位发言。移动文件时保留 WAV 和 Markdown 的相同文件名主干。
- 截屏分析需要支持图像输入的模型。框选、预览并确认后，所选图片会发给识屏服务。

## 数据去向

音频在本机转写，发言人区分和标点恢复也在本机运行。生成纪要时，所选服务会收到带时间的逐字稿与上一版纪要。启用词包后，服务还会收到相关候选词。会后复核返回空内容且有疑似术语时，程序会追加校对请求，发生修改后再同步纪要。API 密钥通过 Windows DPAPI 加密，设置保存在 `%APPDATA%\EchoTrail\settings.json`。

## 从源码构建

使用 Windows x64 和 PowerShell。构建脚本调用 .NET Framework 自带的 `Framework64\v4.0.30319\csc.exe`。在源码根目录执行以下命令。

```powershell
.\build.ps1
```

生成的主程序为 `dist\EchoTrail.exe`。只编译主程序即可执行以下基础自检，接口测试使用本机模拟服务。

```powershell
Start-Process .\dist\EchoTrail.exe -WorkingDirectory "$PWD" -ArgumentList '--selftest selftest.txt' -Wait
Get-Content .\selftest.txt -Encoding UTF8
```

### 启用本地转写

源码包单独分发。将同版便携包中的整个 `local-speech` 复制到 `dist\local-speech`，再运行一次 `.\build.ps1`，脚本会同步转写脚本、语音检测模型与许可文件。确认目录内有以下组件。

| 组件 | 用途 |
| --- | --- |
| `python.exe`、`python312._pth`、`packages` | 内嵌 Python 3.12、NumPy 和 pywhispercpp |
| `ggml-small-q5_1.bin` | SenseVoice 不可用时的 Whisper 回退模型，缺少时尝试 `ggml-large-v3-turbo-q5_0.bin` |
| `speaker-runtime`、`speaker-models` | sherpa-onnx、说话人分割和声纹嵌入模型 |
| `punctuation-models/model.int8.onnx` | 中文标点恢复 |

要验证转写，在 `dist` 放入名为 `selftest.wav` 的 16 位 PCM 录音，内容包含“小李”或“实验”。在源码根目录运行以下命令，确认报告中的“本机转写”为 PASS。

```powershell
Start-Process .\dist\EchoTrail.exe -WorkingDirectory "$PWD" -ArgumentList @('--selftest', 'selftest.txt', '--speech-dir', ('"{0}\dist\local-speech"' -f $PWD)) -Wait
Get-Content .\selftest.txt -Encoding UTF8
```

## 代码与反馈

`src/MainForm.cs` 管理主界面，`Audio.cs` 与 `Recording.cs` 负责音频采集和录制，`Speech.cs` 对接 Python 转写进程，`Api.cs` 调用模型服务。版本号在 `src/AssemblyInfo.cs` 中维护。

提交问题时请附程序版本、Windows 版本、会议客户端和复现步骤。请先移除密钥、参会人信息、会议正文与录音。详见 [v2.5.10 发布说明](RELEASE_NOTES.md)。
