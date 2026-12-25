# 有灵（Youling）

Windows 桌面上的布偶伙伴。当前版本提供 DeepSeek 云端对话、中文听写与自然语音朗读、主动陪伴、专注计时、动态布偶和本地日记。

## 体验新版

Windows x64 下使用 .NET 10 SDK 和 PowerShell。在仓库根目录首次运行以下命令。

```powershell
.\Install-YoulingModel.ps1
.\Start-Youling.ps1 -Build
```

已安装后直接运行 `.\Start-Youling.ps1`。更新代码后加 `-Build`。关闭主窗口会清理本次启动的子进程。点击「DeepSeek」填写 API Key、启用云端对话与云端语音并设置调用上限。密钥由 Windows 当前用户 DPAPI 保护，不写入仓库。安装脚本只下载用于照片抠图的 U²-NetP，默认放在仓库同级 YoulingModels 目录。两个脚本均可用 YOULING_MODELS 指定其他目录。

- 对话、复杂推理和已确认图片的理解统一使用 DeepSeek。断网时保留基础动作、控制和安全提示。关闭云端不会切换到本地大模型。
- 退出安静模式，开启单句听写并允许发送连续语音转写。选择「等我唤醒」后说“你好”加伙伴名，或直接点击「连续对话」。单次会话最长五分钟，说“结束对话”结束会话，朗读时可点击停止或按 Esc 打断。
- 听写调用 DeepSeek `/v1/tools/asr`，把当前短句的 48 kHz WAV 上传后取回转写文字；朗读调用 `/v1/tools/tts`，提供 `stella` 女声和 `tide` 男声。两者与对话共用 API Key 和每日、每月调用上限，按 DeepSeek 官方规则计费。本机不运行语音识别或语音合成模型。
- 朗读提供六个声音配置，星语、星晓、星糖基于女声，潮汐、海岚、晴川基于男声，并用本机音高处理形成温柔、元气、沉稳、清朗等区别。模型生成的文字增量会送入 DeepSeek WebSocket 语音接口，24 kHz PCM 经约 180 毫秒预缓冲后用 WASAPI 连续播放；缓存接话声先在约 40 毫秒内开口，再与真实 PCM 衔接。普通聊天、深度思考和情绪低落时会使用不同的自然接话声。连接或首包失败且尚未出声时，会自动退回按逗号与句子合成的 WAV 播放。
- 等候唤醒时，每段通过本地语音活动判断的短语音也会上传 DeepSeek 转写，再在本机核对唤醒词。朗读期间暂停麦克风识别，避免上传回声或重复计费。
- 对话采用固定预算的三层记忆：最近最多 6 轮原话、较早用户自述的滚动要点、最多 2 条相关长期记忆。每次请求只携带最近的 4 条自述和额外 2 条相关旧自述，近期原话与参考资料分别封顶，所以对话再多也不会无限增加提示、延迟和费用。长期记忆会在本机全部候选中按内容相关度选择，不会因为旧记录排在新记录之后而永远无法召回。要点直接保留用户原话片段，不额外调用一次模型做总结。聊天里关于自己、今天发生的事、正在做的事会自动进入记忆页和共同日记，不需要用户起标题。
- 在 DeepSeek 设置中允许记忆后，工作记忆由 Windows 当前用户 DPAPI 加密保存，重启后仍可使用；密码、验证码、银行卡等敏感内容不写入工作记忆。关闭权限后不再读取或写入，点击「清空」会同时删除加密保存的对话要点，长期记忆册需要另行管理。
- 「孵化物灵」可从 1–5 张候选照片选取一张制作动态形象。可手动调整脸部位置、外观和性格。点击「DeepSeek 识别」前请检查图片中是否含有私人信息。
- 也可以从「灵感孵化」直接选择原创原型，或者用一句话描述，例如「慢吞吞又粘人的大肥鱼」「谨慎沉稳的修仙少年」。匹配会给出造型、背景故事、说话气质和推荐声音，保存时写入角色包并应用到后续对话与专属动态：鱼宝有上升气泡、龙姬有星芒、触手娘有环绕星点、修者有云纹符印、热血少年有火星、小狐有飘叶、机械体有扫描光。保存的是原创造型与故事，不复制现成作品的美术资源。
- 「跨应用陪伴」经同意后约每六秒在本机检查前台应用和操作节奏，不截图、不调用云端、不消耗 token。「看这个窗口」独立触发，倒计时三秒后读取一帧，预览确认后才发送图片。
- 点击「请到桌面」后可拖动伙伴，右键切换动作。点主页布偶可以摸耳朵。伙伴设置可以修改名字、三种配色、陪伴频率和语音偏好。
- 点击「说话」、双击桌宠或按住 Ctrl+Alt+V 启动单句听写。松开快捷键、点击「说完了」、检测到句末停顿或达到 10 秒会结束采集。普通文字核对后再发送。安静、关闭麦克风等停用命令及离线安全提示可直接生效。点击「朗读」播放当前回复，Esc 打断。自动朗读默认关闭。
- Ctrl+Alt+Q 切换安静。安静期间不主动邀请、不自动朗读。专注计时为 25 分钟。暂停和安静独立，结束暂停后保留原来的安静设置。
- `-NoModel` 不连接云端。`-LocalOnly` 跳过网关、Sense 与 Guard 启动，不能听写。直接从 IDE 启动 Desktop 不会建立模型与语音会话。

## 验证

先关闭正在运行的有灵，再在仓库根目录执行。

```powershell
dotnet build Youling.slnx -c Release
dotnet test Youling.slnx -c Release --no-build
.\src\Youling.Sense\bin\Release\net10.0-windows10.0.19041.0\Youling.Sense.exe --dictation-self-test
.\Start-Youling.ps1 -Verify
```

听写自检先让 DeepSeek 合成两段固定测试语音，再交给 DeepSeek 听写并核对唤醒词；不开麦克风、不外放，会计入少量语音用量。桌面验证也会使用真实 API 并可能计费，需要已配置 DeepSeek、允许云端语音和点击说话、启用 AI 且未暂停。它使用固定测试对话，检查采集关闭状态、桌宠显示、问答、打断、清空、离线安全、专注和设置窗口，在系统临时目录生成 Youling-Smoke.png。

可选语音合成验证会分别请求 `stella` 与 `tide` 两个音色，并检查返回 WAV 的时长和声道：`dotnet run --project tests/Youling.Desktop.Smoke -c Release --no-build -- --voice "$env:TEMP\Youling-voice-check"`。未启用云端语音时跳过在线请求。

可选本机图像测试使用一张背景清晰的物品照片。在设置 YOULING_MODELS 后运行 `dotnet run --project tests/Youling.Desktop.Smoke -c Release --no-build -- --features "照片路径"`。它只抓取自建色块窗口并将渲染样例写入临时目录 Youling-Photo.png，不调用云端。

旧版设计与验证记录见[桌面陪伴联调记录](docs/开发/桌面陪伴联调记录.md)。

## 技术基线

- Windows 11 为首要平台，Windows 10 22H2 按能力降级兼容。
- C# 14、.NET 10 LTS、WPF 桌面宿主。
- 2.5D 分层骨骼或网格；渲染后端通过接口隔离。
- 生命、控制与安全底座在本地；对话、理解、语音识别和语音合成统一走 DeepSeek 云端。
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

