# 有灵（Youling）

《有灵》是一个运行在 Windows 上的桌面物灵朋友。它能理解用户正在做什么、听见用户说话、主动陪伴和提醒，并在关系冲突或伤害风险出现时认真保护用户。它由用户珍视的物品孵化，有自己的生命状态、记忆和表达方式。

本仓库是产品、架构和实现的一体化工作区。当前可体验本地陪伴、记忆与日记，以及独立感知服务的状态查询。

## 运行联调版

在 Windows PowerShell 中进入仓库根目录，使用 .NET 10 SDK。

```powershell
.\Start-Youling.ps1 -Build
```

再次启动可省略 -Build。脚本同时启动桌面、Sense 和 Guard，关闭主窗口后清理本次启动的子进程。使用 -LocalOnly 跳过启动后两项。主界面每五秒向当前用户的 Sense 查询状态，未连接时显示未知。查询不发放采集租约。

点击兔子或输入「今天很开心」查看回应。点击「请到桌面」显示可拖动的伙伴，右键选择动作。安静模式停止自主动画，暂停期间仍显示离线安全提示。日记只从明确保存的记忆生成，聊天输入不自动入库。

当前使用测试兔子和本机规则。尚未从桌面开放屏幕与声音授权、语音会话、云模型对话或照片孵化。透明窗口仍使用 WPF，性能限制见 docs/性能。

## 验证

```powershell
dotnet test Youling.slnx -c Release
.\Start-Youling.ps1 -AutoCloseSeconds 5
```

测试覆盖本地逻辑、离线安全优先级、命名管道查询、感知服务、网关和隐私回归。真实音视频采集需要单独授权验证。

## 技术基线

- Windows 11 为首要平台，Windows 10 22H2 按能力降级兼容。
- C# 14、.NET 10 LTS、WPF 桌面宿主。
- 2.5D 分层骨骼或网格；渲染后端通过接口隔离。
- 本地生命、策略和记忆优先；复杂理解与生成通过模型网关。
- 屏幕、麦克风和系统声音由独立感知进程持有，权限关闭必须真正停采。

## 目录

```text
src/                         按部署边界组织的源码
docs/产品/                   当前产品需求与对话基线
docs/架构总览.md             架构、依赖方向与进程边界
docs/协作分工与交付边界.md   两名成员的具体任务与交接方式
docs/adr/                    架构决策记录
```

## 首次开发

安装 .NET 10 SDK 后：

```powershell
dotnet restore .\Youling.slnx
dotnet build .\Youling.slnx
dotnet run --project .\src\Youling.Desktop
```

启动透明桌宠表面技术尖刺：

```powershell
dotnet run --project .\src\Youling.Desktop -- --pet-probe
```

当前实现与验证进度见 [成员 A 开发记录](docs/开发/成员A开发记录.md)。

模型和供应商尚未冻结。不要为了跑通界面而把密钥、个人屏幕、语音或真实聊天数据提交进仓库。

## 远端

两个远端指向同一产品仓库：

- `github`：`https://github.com/fengyangwei-cyber/Accompany-Lifer.git`
- `gitee`：`https://gitee.com/feng-yangwei/accompany-lifer.git`

首次推送前需要确定哪个远端是主协作端、哪个是镜像端。不要在两端独立提交后再做无关联合并。

