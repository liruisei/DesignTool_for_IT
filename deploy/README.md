# 部署与分发指南

面向「一台服务器 + 局域网内多台客户端」的交付方式。服务端为 ASP.NET Core API，数据库推荐 PostgreSQL 16，两个客户端为自包含的 WPF exe。

```
[服务器] WinDesign.Api :5080  ──局域网──  [客户端] WinDesign.AdminClient / WinDesign.DesignClient
              │
         PostgreSQL 16
```

> 适合内网多人使用。需要外网访问时先看第 10 节，不要把 5080 明文端口直接暴露到公网。

## 1. 前提

- 服务器：Windows 10/11 或 Windows Server，已安装 PostgreSQL 16（或仓库根目录的 `docker compose up -d`）。
- 发布机：Windows + .NET 10 SDK（开发机即可）。
- 服务器使用固定 IP 或内网 DNS 名称，客户端地址才不会因 DHCP 变化失效。

## 2. 初始化数据库

```bash
psql -U postgres -c "CREATE USER windesign WITH PASSWORD '换成强密码';"
psql -U postgres -c "CREATE DATABASE windesign OWNER windesign;"
```

首次启动 API 时会自动建表并写入种子数据（2 个工厂、2 个项目、默认账号）。

## 3. 发布

在仓库根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File deploy/publish.ps1
```

产物：

| 目录 | 内容 |
|------|------|
| `dist/api/` | 服务端 + `appsettings.Production.json`（占位模板） |
| `dist/WinDesign.AdminClient/` | 管理客户端 |
| `dist/WinDesign.DesignClient/` | 设计客户端 |
| `dist/*.zip` | 上述目录的压缩包 |

常用参数：

```powershell
# 目标机是 ARM（如部分 Windows 平板）
powershell -ExecutionPolicy Bypass -File deploy/publish.ps1 -Runtime win-arm64

# 框架依赖发布：体积更小，但每台机器需安装 .NET 10 Desktop Runtime（客户端）
# 与 ASP.NET Core Runtime（服务端）
powershell -ExecutionPolicy Bypass -File deploy/publish.ps1 -FrameworkDependent
```

> 脚本强制**顺序**发布三个项目。两个客户端共用 `WinDesign.Client.Shared`，并发 `dotnet publish` 会争用 WPF 的 obj/BAML 中间产物并报 `BG1002`。

> `deploy/*.ps1` 保存为 **UTF-8 with BOM**。Windows PowerShell 5.1 在没有 BOM 时按系统 ANSI 编码解析脚本，中文注释会导致语法错误；用编辑器修改后请保持 BOM。

## 4. 服务端配置

编辑发布目录下的 `dist/api/appsettings.Production.json`（脚本每次发布都会用模板覆盖，不会把开发机配置带出去）：

```json
{
  "Urls": "http://0.0.0.0:5080",
  "Database": { "Provider": "Postgres" },
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=windesign;Username=windesign;Password=真实密码"
  },
  "Jwt": {
    "Issuer": "WinDesign",
    "Audience": "WinDesign.Client",
    "Key": "至少 32 字节的随机串",
    "ExpiresHours": 8
  }
}
```

说明：

- `Urls` 决定监听地址。只给本机反向代理使用时改为 `http://127.0.0.1:5080`。
- 以服务方式运行时，`ASPNETCORE_ENVIRONMENT` 未设置时默认为 `Production`，因此该文件一定生效；SQLite 只存在于 `appsettings.Development.json`，不会被加载。
- `Jwt:Key` 必须 ≥ 32 字节，否则启动直接报错。可用 `openssl rand -base64 48` 生成。
- 也可以用环境变量覆盖：`ConnectionStrings__Postgres`、`Jwt__Key`、`Urls`（双下划线分隔层级）。注意监听地址用 `Urls`，不要用 `ASPNETCORE_URLS`——后者会被 appsettings 中的 `Urls` 覆盖（已实测）。

## 5. 注册为 Windows 服务

以**管理员**身份运行：

```powershell
powershell -ExecutionPolicy Bypass -File deploy/install-service.ps1
```

> 部署到服务器时，把 `deploy/` 与 `dist/` 放在同一父目录下即可使用默认路径（`deploy/../dist/api`）；也可以显式传 `-ApiDir "D:\WinDesign\api"`。

脚本会：

1. 校验 `WinDesign.Api.exe` 与 `appsettings.Production.json` 存在；
2. 注册自动启动的 `WinDesignApi` 服务，指向发布目录；
3. 设置失败自动重启（5s / 10s / 30s，24h 重置）；
4. 启动并打印状态。

服务日志写入 Windows 事件日志（来源 `WinDesignApi`）。卸载：

```powershell
powershell -ExecutionPolicy Bypass -File deploy/uninstall-service.ps1
```

> API 已调用 `UseWindowsService()`，以控制台方式直接运行 exe 也正常（该调用为空操作），方便排障。

## 6. 防火墙与连通性

```bat
netsh advfirewall firewall add rule name="WinDesign API" dir=in action=allow protocol=TCP localport=5080
```

验证：

```bash
curl http://localhost:5080/health
# {"status":"ok","time":"...","provider":"Postgres"}
```

`provider` 必须是 `Postgres`；若显示 `Sqlite`，说明环境或配置没有切到 Production。

## 7. 客户端分发

- 把 `dist/WinDesign.AdminClient.zip`、`dist/WinDesign.DesignClient.zip` 发给使用者，解压即可运行，无需安装、无需管理员权限。
- 首次登录填写服务器地址 `http://服务器IP:5080`，之后自动记住（用户名按客户端分别记住）。
- 配置保存在 `%APPDATA%\WinDesign\settings.admin.json` / `settings.design.json`，覆盖升级不会丢失。

如需免填服务器地址，可在每台机器预置该文件：

```json
{ "ServerUrl": "http://192.168.1.10:5080", "UserName": "" }
```

- 管理客户端只接受 Admin 角色；设计客户端登录后选择「工厂 → 项目」。
- **两个客户端必须与共享库同版本一起更新**；服务端令牌的 `client` 声明保证旧客户端不会越权。
- JWT 有效期 8 小时且没有刷新令牌，过期需重新登录。

## 8. 上线前安全清单

- [ ] 修改 `admin` 密码（默认 `admin123`），处理或删除 `designer` / `viewer` 演示账号。
- [ ] 替换 `Jwt:Key`，使用随机值，且不要提交进版本库。
- [ ] 数据库使用独立账号与强密码；不要沿用 `postgres/postgres`。
- [ ] 5080 端口只对办公网段开放。
- [ ] 服务器关闭休眠/睡眠，确认服务开机自启。
- [ ] 配置数据库备份（见第 9 节）。

## 9. 备份与升级

备份（建议做成每日计划任务）：

```bat
pg_dump -U windesign -Fc windesign > D:\backup\windesign_%DATE%.dump
```

升级服务端：

```powershell
# 1. 开发机重新发布，得到新的 dist/api
powershell -ExecutionPolicy Bypass -File deploy/publish.ps1
# 2. 在服务器上覆盖文件并重启（自动保留 appsettings.Production.json）
powershell -ExecutionPolicy Bypass -File deploy/upgrade-api.ps1 -SourceDir .\dist\api -ApiDir "C:\WinDesign\api"
```

升级前务必先备份数据库。当前版本使用 `EnsureCreated` + `DatabaseSchemaUpgrader` 补表补列，**不是完整的版本化迁移**；正式迭代前建议切换到 EF Core Migrations。

客户端升级：直接替换解压目录即可，`%APPDATA%` 中的登录设置会保留。

## 10. 外网/远程访问

不要直接暴露 `http://公网IP:5080`：登录密码与 JWT 都是明文传输。

推荐顺序：

1. **VPN**（最简单）：远程用户先连公司 VPN，再按内网方式访问。
2. **反向代理 + TLS**：Caddy / nginx / IIS 做 HTTPS 终止，API 仅监听 `127.0.0.1:5080`。
   Caddy 示例：

   ```
   api.example.com {
       reverse_proxy 127.0.0.1:5080
   }
   ```

   然后客户端的服务器地址填写 `https://api.example.com`。

## 11. 常见问题

| 现象 | 排查 |
|------|------|
| 服务启动后立即停止 | 事件查看器看 `WinDesignApi`；多为 PostgreSQL 连不上或 JWT Key 太短 |
| `/health` 返回 `provider: Sqlite` | 没有以 Production 环境运行，或 `appsettings.Production.json` 不在 exe 同目录 |
| 客户端提示无法连接 | 服务器防火墙 5080；服务器 IP/端口；代理后面需 HTTPS |
| 客户端登录 403 | 管理接口需要管理令牌；确认使用对应客户端与角色 |
| 发布报 `BG1002` / 文件被占用 | 不要并发发布；关闭正在运行的客户端/服务后再发布 |
| 升级后新表缺失 | `EnsureCreated` 不会改已有库；检查是否提供了对应的 `DatabaseSchemaUpgrader` 语句，或改用 EF Migrations |
