# 越刺 YueCi

从跳刺录屏里留下成功的几次尝试。越刺读取左上角的死亡计数和 X、Y 坐标，再用存档音和复活位置寻找切点。录屏在本机处理，导出时另存为 MP4。

[**下载 Windows 2.3.1 集成版**](https://github.com/iwbtc/YueCi/releases/download/v2.3.1/YueCi-2.3.1-Windows-x64.zip)　·　[**下载 Android 1.1.1**](https://github.com/iwbtc/YueCi/releases/download/v2.1.1/YueCi-1.1.1-Android.apk)　·　[所有版本和校验值](https://github.com/iwbtc/YueCi/releases)

Windows 集成版支持导入视频和实时剪辑。只需录制游戏时，也可以下载 [Windows 独立录制版](https://github.com/iwbtc/YueCi/releases/download/v2.3.1/YueCi-Live-2.3.1-Windows-x64.zip)，完整解压后运行 `YueCiLive.exe`。

各平台发布包均内置游戏原版音效。在「声音与配乐」中选择「重配音」，即可按识别结果播放普通跳、IW 跳跃、二段跳、蹬墙跳和存档音。背景音乐可自行添加。

<p align="center"><img src="docs/windows.png" width="74%" alt="越刺 Windows 国风主题"> <img src="docs/android.png" width="23%" alt="越刺 Android 导入页"></p>

## Windows 2.3.1 实时剪辑与录制提醒

> [!WARNING]
> **实时剪辑不会备份完整录像。** 超出回看范围的未选片段会被自动删除，包括漏识别的通关片段。成片保存成功后，越刺会清理剩余缓存。已删除的画面和声音无法恢复。
>
> 重要挑战请先用其他工具完整录屏，再导入越刺剪辑。Ctrl + F9 只能标记最近 30 秒。

打开集成版 `YueCi.exe`，在首页或顶部选择「实时剪辑」，也可按 Ctrl + L 切换。实时页可读取游戏窗口、选择采集帧率和回看时长、配置按键猫、重配音和成片目录。推荐 Windows 11，默认 NVIDIA 50 FPS，也提供 CPU 兼容模式。

<p align="center"><img src="docs/recording.png" width="65%" alt="实时剪辑页和底部常驻提醒"> <img src="docs/recording-warning.png" width="33%" alt="录制前的风险确认窗口"></p>

剪辑台和实时页共用「剪辑参数」，包括自定义存档音效的识别特征、阈值、坐标判定、裁剪时长、保留末轮和游戏布局。改动自动保存到 `%LOCALAPPDATA%\YueCi\cuts.json`，下次导入或录制时生效。已导入的项目需要在剪辑台点「应用参数」才会重算。录制时要识别存档音，请开启「只录游戏声」。快速模式和识别缓存只影响导入文件。帧率、编码器、回看缓存和按键猫等录制设置单独保存在 `live.json`。

保持游戏窗口展开。点击「开始实时剪辑」或按 Ctrl + F8，默认需要在弹窗中确认才会录制。点击「取消」、按 Esc 或关闭弹窗都不会开始录制。可勾选「本次打开越刺期间不再提醒」。重启越刺或更改回看时长后会再次提醒。录制中按 Ctrl + F8 停止。选择「返回剪辑台」可回到原先的编辑进度，录制快捷键随之释放。

停录后选择「带切点继续编辑」，可直接在原剪辑台微调最近一条 MP4 里的各段。此操作不会再次识别或自动导出。按键猫和声音已经合成，已清理的画面无法找回。详见[实时剪辑说明](live/使用说明.txt)。

## 开始剪辑

1. 选择一段或多段横屏录屏。保留左上角的游戏信息，避免遮挡或裁掉死亡次数和坐标。推荐使用 H.264 视频和 AAC 音频的 MP4。
2. 按游玩顺序排列。Windows 可在「多段合剪」里调整顺序。Android 依照系统文件选择器返回的顺序处理，也可以依次追加。手动调整后再追加，可选择保留现有切点和勾选，或全部重算。
3. 等待分析，预览保留片段。检查重复存档、结尾和切换窗口的位置。Windows 默认自动导出，要先调整请在导入前关闭「导入后自动导出」。
4. 确认勾选后导出。Windows 默认存到第一份录屏旁，可在设置中修改。Android 保存到相册的 `Movies/越刺`。

| | Windows 2.3.1 | Android 1.1.1 |
|---|---|---|
| 安装 | Windows 10/11 x64，完整解压后打开 `YueCi.exe` | Android 10 及以上，安装签名 APK |
| 剪辑 | 实时剪辑、按键猫、多段合剪、手动微调切点、缓存、可调识别参数 | 多选和追加、切点微调、单段预览和连播、带声音的成片预览 |
| 音频 | 原声、静音、跳跃和存档重配音、用户自选配乐 | 兼容的 AAC 原声、静音、跳跃和存档重配音、用户自选配乐 |
| 导出 | 原尺寸或 720p 至 2160p，CPU 或可用的 NVIDIA 编码器 | 系统 H.264 编码器，最高 1280 × 800、约 30 帧/秒，省电模式限宽 960 |

请完整解压 Windows 包，保留同目录的 `ffmpeg.exe`。包中包含 .NET 运行时。Windows 程序未做商业代码签名。Android 应用无需联网或申请访问全部文件的权限，处理时请保持在前台，预留临时文件和成片所需空间。

## Android 剪辑和预览

1. 点列表中的片段，再点「调切点」。拖动起点或终点，或者用加减按钮逐格调节，每格为 1/30 秒。切点不能超出本段录屏或与相邻片段重叠。点「播放」检查原声和画面。
2. 「撤销」放弃这次修改。「还原识别」将本段恢复到自动识别的位置，受相邻片段边界限制。点「完成」保留调整。
3. 点「声音」选「重配音」，可选本地配乐和循环播放。分别调节配乐、跳跃和存档音量，也可以单独试听音效。点「应用并预览」查看全部已勾选片段的合成效果。
4. 片段列表和「连播」供检查原片。「预览成片」使用完整的导出音画，会花一些时间生成。完成后可拖动进度回看，点「保存成片」直接保存预览文件。修改切点、勾选或声音后会重新合成。

## Windows 重配音预览

在 Windows 底栏进入「声音与配乐」，选择「重配音」。可添加自己的本地音乐，分别调整配乐、跳跃与存档音量。点「保存并预览画面」检查整条时间线，也可在主界面点「重配连播」。音效标记可用于回听切点附近的声音。

重配音会移除录屏的原音轨，包括人声。配乐跨片段连续播放。选择「原声」可保留录屏原有的声音。自定义存档识别样本仅影响识别。

## 适用范围

- 适配特定跳刺游戏的数字字体和布局。死亡计数或坐标不可见、非标准缩放、遮挡、替换音效及背景音乐过响都可能影响判断。对识别结果有疑问时，先复核再分享。
- Windows 可更换识别布局，或关闭快速模式后重扫。两端按每秒 30 个时间点识别画面，使用相同的死亡计数纠错、存档和复活判断规则。解码、缩放和采样不同，切点可能略有差别。
- Android 需要支持读取 YUV 画面和 H.264 编码的系统编解码器。请先把带旋转标记的素材转为横屏。原声合剪需要相同规格的 AAC，有兼容问题时可选静音。当前没有 iOS 安装包。
- 发布前用 Windows x64 和 Android 15 模拟器测试。真机兼容性仍需验证。

## 从源码构建时配置音效

直接下载发布页的安装包即可使用原版音效。源码仓库不单独收录游戏音频。未准备音效包时，从源码构建的版本使用合成音效。

两个平台的源码支持在本地构建时换入自己的 WAV 音效。准备好 `Jump.wav`、`IW_Jump.wav`、`IW_Jump2.wav`、`IW_WallJump.wav` 和双声道 `Save.wav`。用 PowerShell 7 运行 `./prepare-sounds.ps1 -WavFolder 'D:/sounds' -FFmpeg 'D:/tools/ffmpeg/bin/ffmpeg.exe'`，然后重新构建即可。音效会以 48 kHz 单声道保存，匹配规则不变。

`private/sounds.bin` 不参加 Git 版本控制，但会嵌入本地生成的 EXE 和 APK。分发前请确认拥有相应许可。需要恢复合成音效时，将这个文件移出项目后重新构建。

## 从源码构建

使用 Windows 和 PowerShell 7。仓库包含 OCR 权重、存档音频谱模板和效果识别特征。无须提供游戏目录。

**Windows** 需要 .NET 8 SDK。将 [BtbN 构建](NOTICES.md) 解压到本机，把包含 `bin/ffmpeg.exe` 和 `LICENSE.txt` 的文件夹传给脚本。

```powershell
./windows/build.ps1 -FFmpegFolder 'D:/tools/ffmpeg'
dotnet run --project tests -c Release
dotnet run --project editor-tests -c Release
# 将 ffmpeg 和 ffprobe 加入 PATH 后可运行录制与合成测试
dotnet run --project editor-tests -c Release -- --warnings
dotnet run --project editor-tests -c Release -- --sharing
dotnet run --project live-tests -c Release
```

集成版输出在 `windows/build/YueCi-Windows-x64`。用相同的 `-FFmpegFolder` 参数运行 `./live/build.ps1` 可单独构建录制版。不传参数也能单独构建主程序，运行时需要从程序目录或 PATH 找到 FFmpeg。

**Android** 需要 JDK 17，Android SDK Platform 35 和 Build Tools 34 或更高版本。将 JDK 的 bin 加进 PATH，并设置 ANDROID_HOME。构建不依赖 Gradle 和第三方库。

```powershell
./android/build.ps1
./android/check.ps1
```

本地测试生成 `android/YueCi.apk`，首次构建会创建本地测试密钥。发布时用 `-KeyStore` 和 `-Alias` 指定自己的密钥库和别名，通过环境变量 `YUECI_PASS` 提供口令。不同签名的 APK 无法互相覆盖安装。请勿提交密钥。

[组件和许可说明](NOTICES.md) · [反馈问题](https://github.com/iwbtc/YueCi/issues)。反馈时请注明系统、录屏分辨率、帧率及出现问题的步骤，请先遮挡个人信息。
