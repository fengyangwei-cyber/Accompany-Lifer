# 有灵（Youling）

Windows 桌面上的布偶伙伴。当前版本提供本机 AI 对话、中文听写与朗读、主动陪伴、专注计时、动态布偶和本地日记。

## 体验新版

Windows x64 下使用 .NET 10 SDK 和 PowerShell。在仓库根目录首次运行以下命令。

```powershell
.\Install-YoulingModel.ps1
.\Start-Youling.ps1 -Build
```

已安装后直接运行 `.\Start-Youling.ps1`。更新代码后加 `-Build`。关闭主窗口会清理本次启动的子进程。启动脚本默认从仓库同级的 YoulingModels 目录加载 [Qwen2.5 0.5B Instruct Q4_K_M](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF) 和 [llama.cpp b13712](https://github.com/ggml-org/llama.cpp/releases/tag/b13712)。两份下载合计约 519 MB，安装脚本会核对 SHA-256。两个脚本均支持 `-Models` 或 `YOULING_MODELS` 指定其他目录。模型、运行库和本机记录不进仓库。

- 对话使用本机推理，参考最近三轮成功问答。关闭窗口或清空后不再使用聊天上下文。明确写入记忆与日记的内容独立保存。小模型可能误解问题或编造细节。
- 点击「请到桌面」后可拖动伙伴，右键切换动作。点主页布偶可以摸耳朵。伙伴设置可以修改名字、三种配色、陪伴频率和语音偏好。
- 安装 Windows 中文语音识别和中文声音。点击「说话」、双击桌宠或按住 Ctrl+Alt+V 启动单句听写。松开快捷键、点击「说完了」、检测到句末停顿或达到 10 秒会结束采集。普通文字核对后再发送。安静、关闭麦克风等停用命令及离线支持提示可直接生效。点击「朗读」播放当前回复，Esc 打断。自动朗读默认关闭。
- Ctrl+Alt+Q 切换安静。安静期间不主动邀请、不自动朗读。专注计时为 25 分钟。暂停和安静独立，结束暂停后保留原来的安静设置。
- `-NoModel` 跳过推理服务，用简短规则回应。`-LocalOnly` 跳过 Sense 与 Guard 启动，不能听写。直接从 IDE 启动 Desktop 不会建立模型与语音会话。

## 验证

先关闭正在运行的有灵，再在仓库根目录执行。

```powershell
dotnet build Youling.slnx -c Release
dotnet test Youling.slnx -c Release --no-build
.\src\Youling.Sense\bin\Release\net10.0-windows10.0.19041.0\Youling.Sense.exe --dictation-self-test
.\Start-Youling.ps1 -Verify
```

听写自检在内存中合成中文再识别，不开麦、不外放。桌面验证需要已安装本机模型、允许点击说话、启用 AI 且未暂停。它使用固定测试对话，检查采集关闭状态、桌宠显示、问答、打断、清空、离线安全、专注和设置窗口，在系统临时目录生成 Youling-Smoke.png。自动化测试不代替真实麦克风和音箱的试听。

设计、验证与局限见[桌面陪伴联调记录](docs/开发/桌面陪伴联调记录.md)。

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

