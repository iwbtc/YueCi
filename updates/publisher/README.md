# 越刺更新包生成器

面向发布者，使用 .NET 8 SDK。在仓库根目录（含 `updates` 的目录）运行。工具只读本地发行包，不会上传文件。

## 生成一组更新资源

先把已构建、已签名的发行文件放在同一个输入目录。以 2.4.17 为例，目录内应有这三项。

| 平台 | 文件名 |
| --- | --- |
| Windows 集成版 | `YueCi-2.4.17-Windows-x64.zip` |
| Windows 独立录制版 | `YueCi-Live-2.4.17-Windows-x64.zip` |
| Android | `YueCi-2.4.17-Android.apk` |

也可用去掉 `.zip` 的同名目录，程序文件应放在该目录的第一层。同时存在时优先读取 ZIP。历史版本按相同规则命名，尽量使用当时实际发布的文件，重新编译可能改变哈希。

### 日常使用

在 Windows 的本地签名环境下运行以下命令。默认从 `../outputs` 查找最近五个历史版本，读取本机用户目录下的发布私钥，并输出到 `../outputs/YueCi-2.4.17-Update`。可以用 `-Packages` 和 `-Key` 指定其他目录与密钥。请离线备份私钥，不要把它放入仓库或发布资源中。

```powershell
./updates/prepare.ps1 -Version 2.4.17 -Notes '更新下载支持备用线路。' -Previous 2.4.16,2.4.15,2.4.10
```

后续请保留公开发布的原包，把已带有更新功能的版本优先纳入补丁范围。

### 手动指定生成参数

下面的 PowerShell 示例假定 `$env:YUECI_UPDATE_KEY` 指向仓库外的发布私钥，`../outputs` 有新发行包和前两版的历史发行包。

```powershell
dotnet run --project updates/publisher -c Release -- `
  --version 2.4.17 --input ../outputs --output ../outputs/updates-2.4.17 `
  --from 2.4.16,2.4.15,2.4.10 --key "$env:YUECI_UPDATE_KEY" `
  --notes "更新下载支持备用线路。"
```

- 版本号用 `X.Y.Z`。每个 `--from` 版本至少要有一个平台的历史包。可多次传入，工具会直接生成各旧版到新版的补丁，无需逐版升级。省略它可只生成完整资源。
- 目标目录必须为空或尚未创建。成功后会显示各平台从指定旧版本升级预计下载的资源字节数，另需下载清单。程序退出码为 0 时才可发布。
- 使用 ECDSA P-256 的 PKCS#8 DER 私钥。工具会对照编译时嵌入的 `updates/public-key.der` 验证公钥。私钥和测试密钥都不要放入发行目录、仓库或日志。仅在隔离测试时用 `--public` 指定其他 SPKI DER 公钥。

## 2.4.17 首次升级工具

先生成包含 2.4.10、2.4.15 和 2.4.16 差量的更新目录，再用 Windows 上的 PowerShell 7.4 或更高版本执行 `./updates/first-upgrade/build.ps1`。脚本验证清单和资源，将补丁与目标文件校验值一起编进离线工具 `YueCi-2.4.17-FirstUpgrade.exe`。首次发布可以额外附上这个文件。它需要 Windows 自带的 .NET Framework 4.5 或更高版本，供旧版离线升级使用。后续无需重新构建。

## 发布到 GitHub

在 `iwbtc/YueCi` 创建标签与版本对应的 Release 草稿，例如 `v2.4.17`。上传两份供首次安装使用的 Windows ZIP，以及输出目录里的全部文件，包括唯一一份原始 APK、`.gz`、`.ycd` 和 `YueCi-Update-v1.json`。不要改名、二次打包或在签名后替换文件。核对文件齐全后再将该发行版设为最新正式版。

客户端从最新发行版读取清单，并按清单版本从对应标签取资源。旧客户端若没有内置更新功能，仍需先安装带更新功能的版本。Android 仍由系统确认安装，新 APK 必须沿用已有的 Android 应用签名并递增版本代码。

从 2.4.17 开始，启用备用线路的客户端会在直连失败时通过 [GH-Proxy](https://gh-proxy.com/docs/github-accelerator) 获取相同的 GitHub 公开发布资源。发布者只需上传一次。请不要向代理传递上传凭证或带签名的临时链接。

## 校验和回归

在下面的正式包测试中，也可以将 `--release` 改为 `--release-fallback`。测试会模拟 GitHub 直连失败，要求所有更新文件均从备用线路获取，并在独立临时目录里完成安装校验。测试中两条线路均由本地文件提供，无需联网。

```powershell
dotnet run --project updates/publisher -c Release -- --self-test
dotnet run --project updates/tests -c Release
dotnet run --project updates/tests -c Release -- --release updates/public-key.der ../outputs/YueCi-2.4.17-Update 2.4.15 ../outputs/YueCi-2.4.15-Windows-x64.zip ../outputs/YueCi-Live-2.4.15-Windows-x64.zip
```

自测覆盖偏移、插入、删除、重排、重复数据和错误目标。正式生成时，工具对旧文件取样，在新版中逐字节查找相同部分，将可复用的连续字节编码为复制操作，其他内容编码为插入操作。每份可用补丁都会解压并逐字节对照目标文件。相同文件直接跳过，补丁不合算时客户端可下载该文件的完整资源。Windows 两个版本共用内容相同的资源。Android 的完整资源就是发行 APK。

清单仅在所有资源校验成功后生成。签名覆盖内层 JSON 的原始 UTF-8 字节，使用 SHA-256 和 DER 编码的 ECDSA 签名。单个文件和单个下载资源上限为 512 MiB，每份补丁最多 100,000 条指令，清单上限 512 KiB。
