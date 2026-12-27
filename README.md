# 越刺 YueCi

从跳刺录屏里留下成功的几次尝试。越刺读取左上角的死亡计数和 X、Y 坐标，再用存档音和复活位置寻找切点。录屏在本机处理，导出时另存为 MP4。

[**下载 Windows 2.1.1**](https://github.com/iwbtc/YueCi/releases/download/v2.1.1/YueCi-2.1.1-Windows-x64.zip)　·　[**下载 Android 1.1.1**](https://github.com/iwbtc/YueCi/releases/download/v2.1.1/YueCi-1.1.1-Android.apk)　·　[所有版本和校验值](https://github.com/iwbtc/YueCi/releases)

两个安装包都已内置游戏原版音效。在「声音与配乐」中选择「重配音」，即可按识别结果播放普通跳、IW 跳跃、二段跳、蹬墙跳和存档音。背景音乐可自行添加。

<p align="center"><img src="docs/windows.png" width="74%" alt="越刺 Windows 国风主题"> <img src="docs/android.png" width="23%" alt="越刺 Android 导入页"></p>

## 开始剪辑

1. 选择一段或多段横屏录屏。保留左上角的游戏信息，避免遮挡或裁掉死亡次数和坐标。推荐使用 H.264 视频和 AAC 音频的 MP4。
2. 按游玩顺序排列。Windows 可在「多段合剪」里调整顺序。Android 依照系统文件选择器返回的顺序处理，也可以依次追加。手动调整后再追加，可选择保留现有切点和勾选，或全部重算。
3. 等待分析，预览保留片段。检查重复存档、结尾和切换窗口的位置。Windows 默认自动导出，要先调整请在导入前关闭「导入后自动导出」。
4. 确认勾选后导出。Windows 默认存到第一份录屏旁，可在设置中修改。Android 保存到相册的 `Movies/越刺`。

| | Windows 2.1.1 | Android 1.1.1 |
|---|---|---|
| 安装 | Windows 10/11 x64，完整解压后打开 `YueCi.exe` | Android 10 及以上，安装签名 APK |
| 剪辑 | 多段合剪、手动微调切点、缓存、可调识别参数 | 多选和追加、切点微调、单段预览和连播、带声音的成片预览 |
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
```

输出在 `windows/build/YueCi-Windows-x64`。不传参数也能单独构建主程序，运行时需要从程序目录或 PATH 找到 FFmpeg。

**Android** 需要 JDK 17，Android SDK Platform 35 和 Build Tools 34 或更高版本。将 JDK 的 bin 加进 PATH，并设置 ANDROID_HOME。构建不依赖 Gradle 和第三方库。

```powershell
./android/build.ps1
./android/check.ps1
```

本地测试生成 `android/YueCi.apk`，首次构建会创建本地测试密钥。发布时用 `-KeyStore` 和 `-Alias` 指定自己的密钥库和别名，通过环境变量 `YUECI_PASS` 提供口令。不同签名的 APK 无法互相覆盖安装。请勿提交密钥。

[组件和许可说明](NOTICES.md) · [反馈问题](https://github.com/iwbtc/YueCi/issues)。反馈时请注明系统、录屏分辨率、帧率及出现问题的步骤，请先遮挡个人信息。
