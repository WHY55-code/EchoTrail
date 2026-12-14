# 发布新版

在 Windows x64 上修改 src/AssemblyInfo.cs 中的两个版本号，保持第四段为 0。在签名机器的 PowerShell 7 中从项目根目录运行以下命令。

~~~powershell
./build.ps1
./sign-update.ps1
python package-local.py
./tests/run.ps1
~~~

签名脚本默认读取 .signing/release.key。使用其他源码目录时可通过 -KeyFile 指向原始密钥文件。密钥由 Windows DPAPI 绑定到签名用户，须妥善备份密钥和对应的 Windows 用户凭据。请勿上传密钥。已安装的客户端只接受 src/ReleaseKey.cs 所对应的签名。

打包前请在 dist 下准备完整的 local-speech 目录，并安装 Python 3.11 或更高版本。检查运行环境和模型均未变化后，在 WHY55-code/EchoTrail 创建 vX.Y.Z 草稿，填写更新说明，上传完整包、源码包、latest.json、SHA256SUMS.txt、EchoTrail-X.Y.Z-update.zip 和同名 .zip.sig，最后发布为最新正式版。请勿在签名后重新压缩增量包。

2.4.0 更新器只替换主程序。若某个版本必须更换模型、脚本或运行环境，请提供完整包，在更新说明中写明手动升级方法，勿发布不兼容的主程序增量包。自动回滚覆盖替换后新版启动失败、超时，不覆盖应用正常打开后的运行时故障或断电。
