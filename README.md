# SmartTeachPen（Avalonia 重写线）

面向课堂大屏的 Windows 悬浮批注与课堂联动工具。这一版是**底层重写**：不再在 WPF 老代码上打补丁，
主程序和插件全部用 **Avalonia 12 + .NET 10** 重写，用 **Visual Studio 2026** 开发，功能和交互对齐 inkeys，代码自研。

旧的 WPF 工程整包移到了 `_legacy_wpf\`（约 9.3 GB，含发布产物、CI 各代源码与内核），只作参考和回滚，不再参与新构建。

- 仓库：<https://github.com/HelloBang-Dev/SmartTeachPen>
- 问题反馈：<https://github.com/HelloBang-Dev/SmartTeachPen/issues>
- 当前版本：1.1.0（Avalonia 重写线，阶段 1）
- 许可：GPL-3.0

## 目录约定

```
F:\SmartTeachPen\            ← 应用主体（就是本文件夹）
├─ SmartTeachPen.slnx        VS2026 解决方案（直接双击打开）
├─ SmartTeachPen.App\        主程序：悬浮主栏、批注层、托盘、设置、插件加载器
├─ SmartTeachPen.Sdk\        插件契约（插件只许引用它，不许碰主程序内部类型）
├─ preview\                  出图截图
└─ _legacy_wpf\              旧 WPF 工程（只读参考）

F:\SmartTeachIsland\         ← 插件各自一个独立文件夹 + 独立工程
F:\CiTong\
F:\SmartTeachTool\           阶段 5
F:\SmartTeachPPT\            阶段 5
F:\STIA\                     阶段 5
F:\STW\                      阶段 5
```

插件不塞进主程序目录：每个插件是独立工程，通过 `ProjectReference` 引用
`F:\SmartTeachPen\SmartTeachPen.Sdk\SmartTeachPen.Sdk.csproj`，编完自动部署到
`%LOCALAPPDATA%\SmartTeachPen\data\plugins\<插件Id>\`。

## 怎么编

```powershell
# 主程序
cd F:\SmartTeachPen
dotnet build SmartTeachPen.App\SmartTeachPen.App.csproj -c Release

# 插件（每个插件目录各自编）
cd F:\SmartTeachIsland
dotnet build -c Release
```

VS2026 打开 `F:\SmartTeachPen\SmartTeachPen.slnx`；插件工程单独打开各自文件夹。

运行数据统一在 `%LOCALAPPDATA%\SmartTeachPen\`：

| 路径 | 放什么 |
| --- | --- |
| `data\plugins\<插件Id>\` | 插件（manifest.json + 主 dll + 资源 + 插件自己的 data） |
| `data\themes\` | 主题包 `.stptm` |
| `data\ciplugins\` | CI 插件包 `.cipx` |
| `config\app.json` | 配置 |
| `logs\app-yyyyMMdd.log` | 日志 |

## 现在能用的（阶段 1）

- **悬浮主栏**：竖式胶囊、按住拖动、单击收展、位置自动夹回可视区、缩放 0.8–1.3、深浅色 + 6 套强调色
- **批注层**：全屏透明、笔迹自绘（不靠 Shape 堆节点）、橡皮整笔命中删除、撤销、清屏留快照可撤销、Esc 退出
- **托盘**：显示/隐藏主栏、主题（浅/深）、设置、重启、退出；功能入口一律不进托盘
- **设置窗**：自绘标题栏 + 分组导航（基本 / 外观 / 插件 / 主题 / 关于 / 迁移进度），插件可往导航里加页
- **插件系统**：独立 `AssemblyLoadContext` 加载、Avalonia 与契约由宿主共享、manifest 校验接口版本
- **基础设施**：配置持久化、单实例（重复启动会叫出已有实例的设置窗）、日志、SAPI 播报

已迁好的插件：

- **SmartTeachIsland 2.0.0**（`F:\SmartTeachIsland`）：顶栏时钟组件（课程表、天气按同一套组件接口继续加）
- **CiTong 2.0.0**（`F:\CiTong`）：`.cipx` 目录管理与清单识别；原生 CI 内核在阶段 4 接入

## 插件契约（`SmartTeachPen.Sdk`，接口版本 2.0）

```csharp
public interface IStpPlugin            // 必选：OnLoad(IStpHost) / OnUnload()
public interface IStpSettingsPlugin    // 往设置窗加页，返回 Avalonia Control
public interface IStpCapsulePlugin     // 往主栏加按钮
public interface IStpOverlayPlugin     // 往屏幕上加自己画的一块（看板 / 时钟 / 课表）
```

`IStpHost` 只给最小能力：版本、插件自己的 data 目录、STP data 目录、深浅色、Toast、TTS 播报、切主题、强调色。
插件拿不到主程序内部类型，主程序改内部实现不影响插件。

## 为什么换成 Avalonia

1. **CI 插件能真接上。** ClassIsland 2.x 本身就是 Avalonia 应用，插件交出来的 UI 就是 Avalonia 控件；
   宿主也是 Avalonia，就能把 CI 插件的设置页直接嵌进我们的设置窗，不用再开 WPF 桥窗口、不用把 CI 再跑一遍。
2. **一套 UI 两端可跑。** 以后要 Linux / 国产化终端，不用重写界面层。
3. **自绘场景可控。** 批注、看板这类自绘多的场景，Avalonia 的合成渲染比 WPF 的保留式渲染更好压帧率。

## 阶段计划

| 阶段 | 内容 | 状态 |
| --- | --- | --- |
| 1 | 主体壳、主栏、批注（笔/橡皮/撤销/清屏）、托盘、设置、配置、插件加载器、契约 2.0 | 已完成 |
| 2 | 批注补全：定格、穿透、压感、面积擦大小、尺规、截图；收纳栏完整交互 | 待做 |
| 3 | 点名（名单导入 + TTS 前后文）、天气、课表看板 | 待做 |
| 4 | CI通：Avalonia 原生 CI 内核，直接加载 `.cipx`，CI 设置页嵌进 STP 设置 | 待做（`.cipx` 管理已就位） |
| 5 | 插件全家桶迁到 `F:\<插件名>`、市场、更新、`.stpspi` 打包 | 待做（STI / CiTong 已迁） |

## 系统要求

| 项目 | 要求 |
| --- | --- |
| 系统 | Windows 10 2004+ / 11（x64） |
| 运行时 | .NET 10（开发机有 SDK 即可） |
| 触控 | 鼠标、触摸屏、手写笔（压感在阶段 2） |

## 致谢

- [inkeys](https://www.inkeys.top/)：批注交互的参考对象
- [ClassIsland](https://github.com/ClassIsland/ClassIsland)：插件体系、看板与提醒渲染的灵感来源
- [HarmonyOS Sans](https://developer.huawei.com/consumer/cn/)：界面字体
- 小米天气：天气数据来源（阶段 3 接入）
