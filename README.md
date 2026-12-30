# 声聚 SpeakerSync · 多扬声器同步播放器

[![CI](https://github.com/liuzilong1095/SpeakerSync/actions/workflows/ci.yml/badge.svg)](https://github.com/liuzilong1095/SpeakerSync/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/liuzilong1095/SpeakerSync)](https://github.com/liuzilong1095/SpeakerSync/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-58e3c1.svg)](LICENSE)

**语言 / Language：** 简体中文 | [English](README.en.md)

自动识别当前设备已连接的所有扬声器，把同一份音频同步输出到全部已选扬声器上同时发声。支持播放过程中扬声器热插拔、逐设备延迟补偿、时钟漂移校正、**声道输出分配（立体声 / 左声道 / 右声道 / 单声道）** 与 **中文 / English 界面实时切换**，不用 Windows 的「立体声混音」，也不依赖任何外部混音器驱动。

![声聚 SpeakerSync 界面](docs/screenshot.png)

> **English summary** — SpeakerSync is a Windows desktop tool that detects every connected speaker (WASAPI render endpoint) and plays the same audio to all selected speakers in sync, with per-device clock-drift correction, latency compensation, live hot-plug support, and per-speaker channel routing (stereo / left / right / mono). Sources: local audio files, system loopback, or a test tone. Built with .NET 8 + WinForms + NAudio.

---

## 一、快速开始

| 项目 | 内容 |
| --- | --- |
| 下载运行 | 从 GitHub **Releases** 下载 `SpeakerSync.exe`（单文件发布，约 0.9 MB）；或按下方命令自行发布到 `publish/` |
| 运行条件 | Windows 10 / 11（x64），已安装 [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0) |
| 源码构建 | `dotnet build SpeakerSync.sln -c Release`；`dotnet publish src/SpeakerSync.App/SpeakerSync.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish` |
| 单元测试 | `dotnet test tests/SpeakerSync.Tests/SpeakerSync.Tests.csproj` |
| 配置保存 | `%APPDATA%\SpeakerSync\settings.json`（界面语言、音量、循环、自动纳入新设备、每个设备的选中/声道/延迟/增益/展开状态） |

使用流程：打开程序 → 在「输出扬声器」里确认要发声的设备（默认全部勾选）→ 选「音频文件 / 系统声音 / 测试音」→ 点播放。
点设备卡片右上角「调节」展开后，可分别设置该扬声器的**声道输出**（立体声 / 左声道 / 右声道 / 单声道）、延迟补偿与音量微调；例如左音箱选「左声道」、右音箱选「右声道」，即可把立体声左右声道拆到两只音箱上播放，播放中切换立即生效。
拖放音频文件到窗口任意位置也可直接载入并播放；空格播放/暂停，方向键快进/快退（±5 秒），`Esc` 停止。

**界面语言（中文 / English）**：点击右上角「中文 | EN」分段按钮即可切换，全部界面文案（卡片状态、提示条、音源面板、文件对话框、设备分类与错误信息）立即刷新，无需重启、不会打断正在播放的音频；选择自动保存，首次启动默认跟随系统界面语言（中文系统 → 中文，其它 → English）。

---

## 二、输入（音频来源）

所有来源在进入引擎前统一重采样/转换为 **48 kHz / 16-bit / 立体声 PCM**，因此不同采样率的音源和不同能力的设备都能同轨同步。

| 来源 | 说明 | 可定位 / 循环 |
| --- | --- | --- |
| **音频文件** | 本地文件，支持 WAV、MP3、FLAC、M4A、AAC、WMA、AIFF、MP4；WAV/MP3/AIFF 由 NAudio 内置解码，其余通过 Windows Media Foundation 解码。支持点击选择、拖放、进度条定位、循环播放 | 是 |
| **系统声音** | WASAPI Loopback 捕获默认播放设备上正在播放的混音（浏览器、播放器、游戏等），再分发给所有已选扬声器。捕获端默认从输出列表中排除，避免回授；如果希望它同时发声可手动勾选（可能出现回声） | 否（实时流） |
| **测试音** | 440 Hz 立体声正弦波，带淡入淡出，专门用来验证多设备是否同步、调整延迟补偿和增益 | 否（持续） |

> 系统声音模式依赖 Windows 的 WASAPI Loopback（Vista 及以上内置能力），不需要开启「立体声混音」录制设备。默认设备切换时，程序会自动重建回环捕获。

---

## 三、输出方式

- **逐设备独立 WASAPI 共享模式输出**：每个已选扬声器对应一个 `WasapiOut`（`AudioClientShareMode.Shared`），格式为 48 kHz / 16-bit / 立体声，请求缓冲 50 ms。共享模式兼容绝大多数声卡、USB 音频、蓝牙音箱、HDMI 显示器音频与虚拟声卡，且不会独占设备导致其它程序无声。
- **单一主时钟 + 每设备环形缓冲**：一个高优先级馈送线程按 `Stopwatch` 以 48 kHz 把同一帧 PCM 写入所有设备的环形缓冲（目标 100 ms + 延迟补偿 + 启动预取余量），保证「同一时刻的数据」被分发到所有设备。
- **自适应重采样伺服（抑制漂移）**：每个 `SinkWaveProvider` 独立测量自身缓冲深度相对目标值的变化，动态微调重采样比（±4000 ppm，带死区与平滑），抵消 USB/蓝牙/主板声卡晶振差异造成的数分钟后的逐渐错位，同时把缓冲拉回目标水位。
- **每设备独立调节**：
  - **声道输出**：`立体声`（原样输出左右声道，默认）/ `左声道`（两路输出口都播放左声道）/ `右声道`（两路输出口都播放右声道）/ `单声道`（左右按 0.5 混合后由两路输出口播放，适合单只音箱或中置）。映射发生在重采样插值之后，播放中切换即时生效、无需重建输出流；卡片副标题会显示「仅左声道 / 仅右声道 / 混合单声道」标签，收起状态也一眼可见；
  - **延迟补偿 0–500 ms**：给吃得慢的设备（典型是蓝牙音箱）增加静音前缀，让其它扬声器等它，从而对齐听感；
  - **音量微调 −12 ～ +6 dB**：补偿不同扬声器之间的灵敏度差异；
  - 全局主音量 0–100%。
- **实时状态**：卡片显示正在播放/等待/错误、缓冲毫秒数、伺服校正 ppm、峰值电平与欠载帧数；「同步引擎」面板显示主时钟格式、输出缓冲、校正范围与输出延迟。

---

## 四、支持平台范围

| 平台 | 状态 | 说明 |
| --- | --- | --- |
| **Windows 10 / 11（x64）** | ✅ 完整支持 | 当前实现基于 Windows Core Audio（WASAPI + `IMMNotificationClient`），是主力平台 |
| Windows 8.1 / 7 | ⚠️ 理论可运行 | 依赖 .NET 8 与 WASAPI Loopback，未在实机验证 |
| macOS | ❌ 未实现 | 需要 CoreAudio + `AudioObjectAddPropertyListener` 重写设备层，并用 CAHALAudioDevice 输出 |
| Linux | ❌ 未实现 | 需要 PipeWire/PulseAudio（`pa_context_get_sink_info_list` + `pa_stream_new`）重写设备层 |
| Android / iOS | ❌ 未实现 | 移动系统不允许应用同时向多路独立物理音频输出写流，通常由系统媒体路由接管 |

跨平台的架构边界已经划在 `Core/Devices`（设备发现与通知）、`Core/Sources`（音源）、`Core/Sync`（引擎）与 `App`（WinForms 界面）之间：换平台只需替换设备服务与 WASAPI 输出实现，主时钟、环形缓冲、伺服和音源解码层可复用。

---

## 五、扬声器连接与断开的检测和处理

### 1. 检测机制（`Core/Devices/DeviceService.cs`）

1. **实时通知**：启动时向 `MMDeviceEnumerator` 注册 `IMMNotificationClient`，监听 `OnDeviceAdded`、`OnDeviceRemoved`、`OnDeviceStateChanged`、`OnDefaultDeviceChanged`（仅 `DataFlow.Render` + `Role.Multimedia`）。
2. **去抖合并**：连续通知用 160 ms 定时器合并，避免一次插入触发多轮枚举与重建。
3. **轮询兜底**：每 2 秒重新枚举 `DataFlow.Render` + `DeviceState.Active` 端点，并用设备 ID + 名称 + 默认标记的指纹去重；可补上极少数驱动漏发通知的情况，也可手动点「刷新」。
4. **分类与过滤**：只枚举 Active 渲染端点，按名称/适配器分为扬声器、耳机、HDMI/数字输出、USB 音频、蓝牙音频、虚拟声卡；体外设备（未插好、禁用、未就绪）不会出现。

### 2. 断开时的处理（`Core/Sync/SyncEngine.cs`）

- 引擎从设备服务拿到新列表后，仅对**已选设备集合**与**实际活跃输出流**做差集：
  - **仅移除断开的设备**：调用 `Stop`/`Dispose` 释放该设备的 `WasapiOut`，从活跃流表中移除；其它设备的环形缓冲、主时钟和播放位置**完全不动**，不会中断、不会卡顿。
  - **所有输出都断开**：主时钟冻结在当前播放位置，引擎进入「等待扬声器」（`IsWaitingForDevices = true`），界面显示等待提示；此时音源不再空转消耗。
  - **短暂失联/驱动重建**：对打开失败的设备设 2.5 秒重试冷却，期间不反复打扰驱动，之后自动重连。
- 设备配置按端点 ID 保存在 `settings.json`，同一设备重新插入后会自动恢复它的勾选状态、声道输出、延迟补偿与增益。

### 3. 接入时的处理

- **播放中插入新设备**：
  - 若「自动纳入新设备」开启（默认开启），新设备自动加入已选集合；否则只出现在列表中，等用户勾选。
  - 引擎从 3 秒历史环形缓冲 `_history` 复制最近 **150 ms**（100 ms 目标缓冲 + 50 ms WASAPI 预取）的音频作为预填充，再写入延迟补偿所需的静音，然后以相同主时钟相位启动 `WasapiOut`。新设备从「当前可听位置」无缝汇入，不需要重新播放，也不会从头开始。
- **全部断开后设备回来**：从冻结位置重新预填充并启动主时钟，继续播放。
- **取消勾选 / 重新勾选**：与物理拔出/插入走同一条路径，因此播放中随时可以增删扬声器。

### 4. 默认设备变化

「系统声音」模式监听默认渲染设备切换：捕获端切换后自动释放旧 `WasapiLoopbackCapture`、重建新捕获，避免默认设备变成某个输出扬声器后产生回授；同时排除新的捕获端 ID。

---

## 六、同步原理速览

```
音源 (文件 / 系统回环 / 测试音)
        │  统一重采样为 48 kHz · 16-bit · 立体声
        ▼
主时钟馈送线程 (Stopwatch, 10 ms 分片)
        ├──▶ 历史缓冲 (3 s, 供热接入)
        ├──▶ 扬声器 A 环形缓冲 ──▶ SinkWaveProvider(伺服 ±4000ppm) ──▶ WasapiOut A
        ├──▶ 扬声器 B 环形缓冲 ──▶ SinkWaveProvider(伺服 ±4000ppm) ──▶ WasapiOut B
        └──▶ 扬声器 C 环形缓冲 ──▶ SinkWaveProvider(伺服 +trim 静音) ──▶ WasapiOut C
```

- **共同起点**：同一批采样按同一时间戳写入所有缓冲；各输出预填充相同长度，因此起始相位一致。
- **持续对齐**：缓冲深度误差反馈到重采样比，既消除设备时钟快慢差异，又维持约 100 ms 的抗抖动水位。
- **声道分配**：每个 `SinkWaveProvider` 在插值之后按设备做声道映射（立体声 / 仅左 / 仅右 / 混合单声道），各设备互不影响，可实时切换。
- **人为对齐**：蓝牙等慢设备通过 `trim` 静音前缀整体延后，听感上与其余设备对齐。
- **暂停 / 恢复 / 定位**：暂停时释放所有输出流并记录位置，恢复或 Seek 时统一重建并重新预填充，绕开各驱动 Pause/Play 内部预取行为不一致的问题。

---

## 七、项目结构与验证

```
SpeakerSync.sln
├── src/SpeakerSync.Core/            # 与界面无关的音频核心库（NAudio 2.2.1）
│   ├── Audio/                       # PcmFormat、OutputChannelMode、PcmRingBuffer、SinkWaveProvider、StereoConvertSampleProvider
│   ├── Devices/                     # DeviceService：WASAPI 端点枚举 + IMMNotificationClient
│   ├── Localization/                # Loc：中英双语资源与运行时语言切换
│   ├── Sources/                     # AudioFileSource、LoopbackSource、TestToneSource、IAudioSource
│   └── Sync/                        # SyncEngine、EngineModels、NativeTiming
├── src/SpeakerSync.App/             # WinForms 深色主题界面
│   ├── MainForm.cs / Theme.cs / AppSettings.cs
│   └── Controls/                    # SourcePanel、DeviceListPanel、DeviceCard、TransportBar、SyncInfoPanel 等
├── tests/SpeakerSync.Tests/         # xUnit 单元测试（27 项）
├── docs/                            # 界面截图（中文 screenshot.png / English screenshot-en.png）
├── README.en.md                     # English documentation
└── tools/SpeakerSync.Smoke/         # 真实音频设备命令行冒烟工具
```

已完成的验证（本机 2 个真实渲染端点）：
- `dotnet test`：27/27 通过（环形缓冲、重采样伺服、四种声道映射与实时切换、中英语言切换与本地化文案、音源生成/解码、引擎配置与快照）。
- 界面实测：中文 / English 两套界面在文件、系统声音、测试音三种模式下的排版与截断检查，播放中实时切换语言不中断音频，语言偏好重启后保持。
- 真实设备冒烟：测试音 + 播放中热移除、左/右声道分别输出到两台设备、音频文件暂停/恢复/定位/循环、44.1 kHz 文件自然结束、等待首台设备后热接入；两路输出缓冲稳定在 90–102 ms，欠载 0 帧，伺服校正收敛到 ±100 ppm 量级。
- WASAPI Loopback 自测：捕获默认设备播放的 440 Hz 正弦波，峰值/RMS 稳定（peak=145, rms=102.4）。
- 界面实测与 `Release` 单文件发布启动验证。

---

## 八、已知限制

1. **同步精度是「毫秒级听感对齐」，不是采样级硬件同步**：Windows 共享模式 WASAPI 下各设备有独立驱动缓冲，无法共享同一个硬件时钟；通过主时钟 + 伺服 + trim 可把长期漂移压到毫秒级，但蓝牙耳机的编解码抖动（常为 30–150 ms）仍可能需要手动加延迟补偿。
2. **多设备同时播放时，Windows 音量混合器仍显示各应用输出到默认设备**：本工具是自己向每个 WASAPI 端点写流，不修改系统默认设备，也不接管其它程序的音量推子。
3. **独占模式 / 高解析音频**：当前固定 48 kHz / 16-bit 共享模式，不使用 WASAPI 独占或确定延迟模式，以兼容多设备并发；若某设备需要独占才能发声，本工具不会强制接管。
4. **蓝牙唤醒延迟**：部分蓝牙音箱从待机唤醒需要 0.5–2 秒，刚插入时可能短暂无声或滞后，稳定后引擎的伺服会把它拉回目标缓冲。
5. **仅 Windows 桌面**；macOS / Linux 需移植设备层与输出层（见第四节）。

---

## 九、参与贡献与许可

- 欢迎提交 Issue 与 Pull Request；提交前请先跑通 `dotnet test`（CI 也会在 Windows 上自动执行）。
- 冒烟工具 `tools/SpeakerSync.Smoke` 的测试 WAV 不随仓库提交（`assets/` 已在 `.gitignore` 中忽略）：
  - 播放任意文件：`dotnet run --project tools/SpeakerSync.Smoke -- file 5 pause seek loop "D:\music\demo.wav"`
  - 测试音 + 声道分配：`dotnet run --project tools/SpeakerSync.Smoke -- tone 5 channel`（多台设备依次分配左 / 右 / 单声道 / 立体声）
  - 其它参数：`trim`、`hotremove`、`hotadd`、`wait`、`loopback`、`loopselftest`
- 本项目基于 [MIT License](LICENSE) 开源。
