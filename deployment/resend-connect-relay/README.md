# Resend 专用 CONNECT 转发

此部署辅助程序用于 Windows 宿主机能够直接访问 Resend HTTPS、而 Docker 中的服务需要独立出站路径的环境。程序仅监听 127.0.0.1:18088，仅接受到 api.resend.com:443 的 CONNECT 请求，并拒绝其他目的地。TLS 连接由 Server 的 HttpClient 与 Resend 建立，Server 继续执行系统证书和主机名校验。转发程序不加载 Resend 凭据，也不记录请求或传输内容。

在 Windows 上用 .NET Framework C# 编译器构建 ResendConnectRelay.cs。在受信的签名主机上完成代码签名与 Authenticode 验证。管理员运行 Register-ResendConnectRelay.ps1 时，用 -DeploymentRoot 指定本机存放 Compose 文件的目录，并用 -Executable、-ExpectedSha256 和 -ExpectedSignerThumbprint 提供已签名工件的绝对路径、SHA-256 和签名证书指纹。脚本在部署目录下新建 resend-connect-relay 子目录，通过已有的 cloud 容器确认 TLS 和目标限制，再以 LOCAL SERVICE 受限账户注册开机任务。

示例配置为 App__Resend__ProxyAddress=http://host.docker.internal:18088。如需更换示例端口，请将源文件、注册脚本与代理地址中的 18088 一并替换，再重新构建和签名。只有 Resend HTTP 客户端使用这个地址。请在本地环境中单独提供自己的 API 密钥。保持 Windows 环回监听，不要将代理端口开放到局域网。
