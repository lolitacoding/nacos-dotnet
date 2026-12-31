# 0.3.0 包结构与客户端接入整理计划

> `0.3.0` 已完成 P0–P5 的开发、验证和发布。[0.3.0 正式版](https://github.com/lolitacoding/nacos-dotnet/releases/tag/v0.3.0) 已于 2026-12-31 发布；预览版与正式版均通过 NuGet 官方源四包消费，正式版 API 基线、十项标签流水线及官网 0.3.0 线上验收均已完成。
> 下文保留规划时的基线和目标。最终 API、迁移步骤及本地验证结果见[迁移指南](migration-to-0.3.0.md)和[变更记录](../CHANGELOG.md#local-validation)。

## 1. 版本目标与已确定决策

将当前五个 NuGet 包收敛为四个：主包吸收 DI、通用宿主生命周期和通用健康检查，保留 Configuration、ServiceDiscovery、AspNetCore 三个适配包。

划分原则：**主包提供 Nacos 原生能力和通用应用接入；具有独立使用场景与依赖体系的生态适配，单独发布。** 源码目录、命名空间与 NuGet 包无需一一对应，行为边界通过独立 API 表达。

- `Lolitacoding.Nacos.Extensions.DependencyInjection` 的能力并入主包，`0.3.0` 不再发布该独立包。
- 不新增 `Extensions.Hosting`、通用 `Extensions`、`Core` 或 `Abstractions` 包。
- Config、Naming、Lock、AI 注册中心的原生客户端继续留在主包。
- Configuration、ServiceDiscovery 保留各自的 Microsoft 扩展依赖；YamlDotNet 只留在 Configuration。
- 主包不引用 `Microsoft.AspNetCore.App`，也不引入模型提供商、MCP 执行 SDK 或 Agent 框架。
- DI 注册、宿主预连接、健康检查分别显式启用；合包不等于自动开启所有功能。
- 保持 `.NET 11`、Nacos 3.x 支持范围、统一版本、MinVer、SourceLink、签名和既有发布渠道。
- 未来的 `Extensions.AI` 单独适配 `Microsoft.Extensions.AI`；本版仅确定边界，不交付该包。

## 2. 目标包结构

| 0.3.0 包 | 负责的能力 | 主要依赖边界 | 用户选择依据 |
| --- | --- | --- | --- |
| `Lolitacoding.Nacos` | 原生客户端、协议、认证、传输、缓存、诊断；DI、Options、HTTP 客户端工厂、显式宿主启动管理、通用健康检查 | Protobuf、gRPC、实际使用的 Microsoft.Extensions 库 | 直接调用或在容器、通用 Host 中使用 Nacos |
| `Lolitacoding.Nacos.Extensions.Configuration` | `IConfiguration` 配置源、JSON/YAML/Properties 解析、热更新、配置源日志接入 | 主包、Configuration/Hosting 等所需微软库、YamlDotNet | 使用 Nacos 提供应用配置 |
| `Lolitacoding.Nacos.Extensions.ServiceDiscovery` | `Microsoft.Extensions.ServiceDiscovery` 的端点解析适配 | 主包、Microsoft ServiceDiscovery | 使用标准 .NET 服务发现管线 |
| `Lolitacoding.Nacos.AspNetCore` | Web 监听地址推断、依赖 Web 生命周期的实例自动注册与注销 | 主包、`Microsoft.AspNetCore.App` | Web 应用需要自动发布实际监听地址 |

四个包之间的依赖方向：

```text
Lolitacoding.Nacos.Extensions.Configuration ────┐
Lolitacoding.Nacos.Extensions.ServiceDiscovery ─┼──> Lolitacoding.Nacos
Lolitacoding.Nacos.AspNetCore ──────────────────┘
```

三个适配包互不要求安装。主包不反向引用适配包；主包可包含不同的 DI、Hosting、Diagnostics 源码目录。

将来的 `Extensions.AI` 依赖主包及所需的 AI/MCP SDK，负责 MCP 会话、可执行工具和 Prompt 消息适配。Nacos AI 注册中心的协议访问、资源模型和订阅继续留在主包，不因名称中有 AI 就整体迁出。

## 3. 能力迁移与兼容性

| 当前内容 | 0.3.0 归属 | 迁移要求 |
| --- | --- | --- |
| DI 包的 `NacosServiceCollectionExtensions` | 主包 | 保留 `AddNacos` 的注册入口，移出隐式启动连接行为；保留命名 HTTP 客户端定制能力 |
| DI 包的 `NacosHostedService` | 主包内部 Hosting 实现 | 通过独立公共入口启用，按声明的模块执行启动操作，复用 DI 中的客户端 |
| AspNetCore 的 `NacosHealthChecksBuilderExtensions` | 主包 | 显式注册，按应用策略读取状态，Worker 可直接使用 |
| AspNetCore 的地址解析与自动注册 | AspNetCore | 保留 `IServer`、实际监听地址和 `ApplicationStarted` 相关逻辑，不只留下地址辅助方法 |
| 原生 Naming 实例注册/注销 | 主包 | 继续供手动调用；本版不另建 Worker 自动注册框架 |
| Configuration 的 Host 重载与延迟日志 | Configuration | 与配置源一起交付，不依赖独立的自家 DI/Hosting 包 |

实施前固定一份公共 API 迁移表，逐项列出原程序集、原命名空间、目标程序集、目标命名空间和调用变化。新增宿主入口在本文暂称 `AddNacosHostedService`；最终签名、模块选项名称和扩展方法命名空间在第一个 API 设计任务中确定，本文不把草案当作现有 API。

兼容性处理原则：

- 本次是明确的接入方式变更，升级时移除旧 DI 包引用，统一升级保留的四个包并重新编译。
- 不为旧 DI 包另发空兼容包，不以类型转发层维持旧程序集的二进制兼容；已发布的旧版本保留。
- 即使某个类型保留原命名空间，程序集迁移仍需说明；不能将源码可能兼容写成二进制兼容。
- 不支持旧 DI 包与 `0.3.0` 主包混用；消费端验证应检查旧包、旧程序集及重复扩展方法是否残留。
- 不因兄弟包之间需要协作就新增公开“交接接口”。`EditorBrowsable(Never)` 不能免除公共 API 的兼容责任。
- 对主包、旧 DI 包和 AspNetCore 的 `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` 做显式迁移审阅，记录移动、删除和新增，避免通过清空历史基线掩盖变化。

## 4. 客户端生命周期约定

### 4.1 注册、按需使用与预连接

当前 [`NacosClientFactory`](../src/Lolitacoding.Nacos/Client/NacosClientFactory.cs) 的 `ConnectAsync()` 固定连接 Config 和 Naming；当前 DI 注册会添加调用它的 hosted service。Configuration Provider 也调用同一个入口，因此只读配置也会打开 Naming。

0.3.0 将这些行为拆开：

| 入口或场景 | 目标行为 |
| --- | --- |
| `AddNacos(...)` | 注册和验证选项、客户端及依赖，不自行添加启动预连接或健康检查 |
| 解析模块客户端、查询本地状态 | 不因此建立网络连接或创建无关模块的连接 |
| 模块首次实际操作 | 按需建立该模块需要的连接；共享地址、认证、HTTP 等基础资源 |
| 显式宿主启动入口 | 按选定模块预连接，保留明确的启动失败与容错策略；没有声明模块时不预连接 |
| Configuration Provider | 在配置构建阶段激活自己的 Config 客户端，不连接 Naming、Lock、AI |
| ServiceDiscovery / Web 自动注册 | 声明并满足自己的 Naming 需求，不连接无关 Config；不默默修改 readiness 策略 |

增加模块定向预连接能力。旧的无参 `NacosClient.ConnectAsync()` 保留其显式预连接 Config + Naming 的含义；新宿主入口和各适配层不再将它作为无条件的通用启动路径。最终重载与默认值在 API 迁移表中明确，迁移说明须区分手动调用和自动启动。

重复注册、组合调用各适配入口时，共享同一个宿主客户端，不重复创建 hosted service、认证实例或模块连接。DI 容器拥有其创建的根客户端；Hosting 使用该实例，模块的最终释放由根客户端协调。

### 4.2 连接初始化、取消与释放

现有 [`NacosLazyModuleConnection`](../src/Lolitacoding.Nacos/Transport/NacosLazyModuleConnection.cs) 提供串行初始化基础，但创建尝试仍使用首个调用者的取消令牌。扩展到 Config、Naming 前，必须完成以下约定及专项测试：

- 同一模块同一时间只有一个连接初始化尝试，成功后由并发调用复用。
- 初始化失败不永久缓存失败结果，后续调用可以重新尝试。
- 单个调用者取消只结束自己的等待；共享尝试由客户端关闭令牌和连接超时控制。
- 客户端关闭时停止或取消初始化，禁止发布新连接，并完成未发布对象的清理。
- 失败创建与正常释放均清理 channel、stream、事件订阅及后台任务；不能只检查 socket。
- 重复和并发释放具有一致的完成语义，不产生重复释放、悬挂任务或释放后继续注册资源。
- 既有重连、订阅恢复和实例重放继续有效；不把“首次连接”和“断线恢复”混为同一个状态。

AI、Lock 的既有延迟创建路径也纳入检查：创建连接后 `ConnectAsync` 失败时，外围连接对象及事件订阅必须有清理所有者。本版不借此重写协议或重连算法。

### 4.3 预连接与健康检查

使用共同的模块描述和状态查询，但分别配置“启动时预连接”和“失联后影响 readiness”。可以共用一个配置对象中的独立字段，不能直接把预连接集合当作必需模块集合。

- 健康检查移入主包，但只在显式调用 `AddNacosHealthCheck(...)` 时注册；注册检查不额外安排启动连接。
- 每次检查仅读取已声明范围的本地状态，不发请求、不触发连接、不创建无关模块。
- 不再固定要求 Config 和 Naming 同时在线；应用可根据缓存与业务需求决定控制面断连是否影响接流量。
- 必需模块在宿主启动流程中主动激活，或由手动使用者明确激活，避免“没有连接就不接流量，没有流量就不连接”的循环。
- 空检查集合、尚未激活的模块和不支持检查的模块必须有明确校验/状态语义，不能静默报告健康。
- HTTP 模式的 AI 没有 gRPC 连接不代表失败。本版不新增统一主动探测；缺少可靠本地状态的模块不进入可配置检查范围，并明确说明支持范围。
- 宿主 Config 的状态不等于配置源 bootstrap 的加载状态，不能用前者冒充后者。
- 提供 Worker 的 `IHealthCheckPublisher` 等输出示例；不要求 Worker 引入 ASP.NET Core 或开放 HTTP 端点。

### 4.4 Configuration bootstrap 的所有权

本版明确接受配置源与宿主各自拥有客户端，不自动交接或共享客户端实例：配置源在容器构建前工作，宿主的连接配置还可能来自该配置源；两者的集群、命名空间、凭据和连接策略可以不同。

- bootstrap 只连接 Config；宿主客户端按实际使用模块工作。
- 普通远程配置变更只更新配置数据并触发 reload token；显式 `IConfigurationRoot.Reload()` 引起的 Provider `Load()` 才创建候选客户端并在成功后替换旧客户端。
- 候选加载失败时释放候选，保留原数据和订阅；Provider 仅释放自己拥有的客户端与订阅。
- 补齐 bootstrap 的连接配置能力，优先复用 `NacosOptions` 的表达和校验，避免持续镜像地址、TLS、认证等字段；配置源自身保留 DataIds、格式解析等选项。旧字段的迁移映射在 API 设计任务中列明。
- 文档明确两客户端、认证与连接数量的成本，不将移除项目引用描述成连接复用。

外部传入客户端、lease/leave-open 或统一客户端池均不属于本版目标。

## 5. 依赖与 Native AOT

主包主动承担通用接入依赖，不再追求隔离所有 DI/Hosting 类型，但保留 Native AOT 和裁剪能力。

- 按实际使用直接声明 Hosting 抽象、DI、Options、HTTP、HealthChecks 等所需依赖；继续由 `Directory.Packages.props` 管理版本，不依赖偶然的传递引用。
- 主包现有 `Microsoft.Extensions.Http` 在合并后承载实际 HTTP 工厂注册用途，不再按先前“纯原生核心”的讨论机械移除。
- 主包不引用完整 ASP.NET Core 共享框架；只为使用 `IHostedService` 不应引入不需要的完整 Host 实现。
- 当前 DI 的 `section.Bind(options)` 不能直接搬入后忽略 AOT 告警。`AddNacos(Action<NacosOptions>)` 必须具备经验证的 AOT 路径。
- 配置节重载优先采用经验证的绑定源生成或明确映射；`AuthProvider`、加密提供程序等运行时对象不通过配置反射实例化。若仍存在不支持 AOT 的入口，逐入口准确标注限制并更新说明，不全局压制 IL 告警或降低质量门槛。
- `Sample.Aot` 保留直接创建客户端路径，并增加真实 DI 注册路径；更新“DI 包的反射绑定不在主包证明范围”这一已不适用的注释。

## 6. 源码、工程与测试影响清单

| 范围 | 需要处理的文件或目录 | 影响 |
| --- | --- | --- |
| 解决方案 | [`Lolitacoding.Nacos.slnx`](../Lolitacoding.Nacos.slnx) | 移除独立 DI 项目，保留四个发布项目 |
| 主包工程 | [`Lolitacoding.Nacos.csproj`](../src/Lolitacoding.Nacos/Lolitacoding.Nacos.csproj) | 合入能力、补直接依赖，删除针对 DI 包访问内部 TLS 工厂的 `InternalsVisibleTo` |
| DI 实现 | [`NacosServiceCollectionExtensions.cs`](../src/Lolitacoding.Nacos/DependencyInjection/NacosServiceCollectionExtensions.cs)、[`NacosHostedService.cs`](../src/Lolitacoding.Nacos/Hosting/NacosHostedService.cs) | 移入主包并分离注册与启动；旧项目随迁移退役 |
| 健康检查 | [`NacosHealthChecksBuilderExtensions.cs`](../src/Lolitacoding.Nacos/Diagnostics/NacosHealthChecksBuilderExtensions.cs) | 移入主包，修改模块选择与副作用，迁移测试及公共 API |
| 运行时装配 | `src/Lolitacoding.Nacos/Client/`、`Transport/`、各模块及 `NacosOptions.cs` | 定向创建/连接、初始化状态与所有权、状态只读查询、新选项及校验 |
| 三个适配工程 | Configuration、ServiceDiscovery、AspNetCore 的 `.csproj` 和接入代码 | 删除 DI 项目引用，保留主包及自己的必要依赖；更新启动行为 |
| 构建与版本 | [`Directory.Packages.props`](../Directory.Packages.props)、[`Directory.Build.props`](../Directory.Build.props) | 补直接依赖版本、核查打包假设；不误删测试仍使用的微软 DI/Hosting 包 |
| API 基线 | 主包、旧 DI、AspNetCore 的 `PublicAPI.*.txt` | 记录程序集/命名空间迁移、旧声明移除和新入口 |
| 单元测试 | `tests/Lolitacoding.Nacos.Tests/` 的 DependencyInjection、AspNetCore、Client、Transport、Configuration、ServiceDiscovery 及相关模块测试 | 修改旧启动断言，补初始化和所有权测试；健康检查不再要求 Web 测试宿主 |
| 集成测试 | 两个测试工程文件、`tests/Lolitacoding.Nacos.IntegrationTests/` | 移除 DI 项目引用；验证模块隔离、重连、配置重载和 Web 注册 |
| 示例 | `Sample.ConfigConsole`、`Sample.AspNetCore`、`Sample.AIRegistry` 的项目和入口；`Sample.OpenTelemetry` 的入口及说明 | 更新引用、using 和显式启动；OpenTelemetry 当前经传递依赖使用 DI，也需核查 |
| AOT 示例 | `samples/Sample.Aot/` | 更新证明范围、依赖和示例路径，运行发布验证 |
| 辅助工具 | [`tools/sync-public-api.ps1`](../tools/sync-public-api.ps1)、[`tools/test.ps1`](../tools/test.ps1) | 核查迁移后的调用方式；前者默认只处理主包，不能代替所有程序集的 API 审阅；没有证据则不改工具实现 |

## 7. 需要更新的文档与说明

| 文档或说明 | 0.3.0 需要更新的内容 |
| --- | --- |
| [`README.md`](../README.md) | 四包职责表、最小安装选择、DI/启动/健康检查入口、模块连接说明和 AOT 承诺 |
| [`src/Lolitacoding.Nacos/README.md`](../src/Lolitacoding.Nacos/README.md) | 吸收原 DI README 的注册、Options、HTTP 客户端定制和生命周期说明；更新适配包列表 |
| `src/Lolitacoding.Nacos.Extensions.DependencyInjection/README.md` | 有效内容迁入主包后随旧项目退役；同步处理当前文档中指向它的链接 |
| [`src/Lolitacoding.Nacos.Extensions.Configuration/README.md`](../src/Lolitacoding.Nacos.Extensions.Configuration/README.md) | 直接依赖主包、bootstrap 配置和所有权、双客户端及 Config-only 行为 |
| [`src/Lolitacoding.Nacos.Extensions.ServiceDiscovery/README.md`](../src/Lolitacoding.Nacos.Extensions.ServiceDiscovery/README.md) | 移除独立 DI 安装/using 要求；解释 Naming 使用与预连接 |
| [`src/Lolitacoding.Nacos.AspNetCore/README.md`](../src/Lolitacoding.Nacos.AspNetCore/README.md) | 新依赖关系、主包健康检查来源；保留 Web 自动注册的完整生命周期说明 |
| [`docs/quickstart.md`](quickstart.md) | 避免五包全装；展示手动客户端、DI-only、显式 Host、Config-only、Naming-only、AI-only 及 Web 场景 |
| [`docs/configuration.md`](configuration.md) | 宿主选项、预连接与 readiness 独立策略、容错/超时语义、bootstrap 选项迁移 |
| [`docs/faq.md`](faq.md) | 包选择、双客户端/连接数量、默认启动变化、健康检查、AOT；修正当前仍写五包及 `0.1.0` 的安装说明 |
| 新增 `docs/migration-to-0.3.0.md` | 旧包删除、类型/程序集/using 对照、重新编译、禁止混用旧 DI 包、显式启动、健康检查和 bootstrap 配置迁移 |
| [`docs/migration-from-nacos-sdk-csharp.md`](migration-from-nacos-sdk-csharp.md) | 更新接入示例与启动/释放约定，衔接本版迁移文档 |
| [`docs/protocol-notes.md`](protocol-notes.md)、[`docs/java-parity.md`](java-parity.md) | 只更新受影响的客户端装配、模块连接和本地扩展说明，保留协议事实 |
| [`docs/releasing.md`](releasing.md) | 四对打包产物、四包消费端验证、旧 DI 退役与 Pages 索引规则 |
| [`docs/performance.md`](performance.md)、[`benchmarks/README.md`](../benchmarks/README.md) | 核查是否引用旧连接/接入前提；有变化时说明新测量条件，保留历史测量事实 |
| [`samples/Sample.OpenTelemetry/README.md`](../samples/Sample.OpenTelemetry/README.md) | 启动策略、就绪检查及控制面断连预期；代码与说明一致 |
| [`site/index.html`](../site/index.html)、[`site/README.md`](../site/README.md) | 四包表、安装命令、依赖描述、当前稳定版与索引规则；健康检查面向 Worker 的能力说明 |
| [`CHANGELOG.md`](../CHANGELOG.md) | 实施完成后新增 `0.3.0` breaking changes、迁移入口与实际验证结果，保留旧版本发布事实 |
| [`PLAN.md`](../PLAN.md) | 链接本计划，标明旧架构草案与新版本计划的适用关系；保留已发布阶段记录 |
| 公共 API 的 XML 注释、示例注释 | 更新 `AddNacos`、连接、关闭、HTTP 客户端定制和健康检查的行为描述，清理“单一连接”等过时表述 |

历史说明不做全文替换：旧 changelog 的固定版本包链接、已发布阶段的“五包”验证记录继续保留。FAQ 的 “all five parts” 等功能数量也不能误改成包数量。计划未实施期间，当前快速开始和官网仍应准确描述已发布版本。

外部 [`lolitacoding/aspire`](https://github.com/lolitacoding/aspire) 集成列为跨仓库兼容核查项：检查是否引用旧 DI 包、旧命名空间或旧启动行为。本仓库计划不代表已经修改或发布外部仓库。

## 8. CI、NuGet 与官网发布影响

### 8.1 打包与消费端

- [`ci.yml`](../.github/workflows/ci.yml) 的内联校验当前要求五个 `.nupkg`、五个 `.snupkg` 并枚举五个程序集；修改为目标四包的精确集合。仓库没有独立的 `tools/pack-and-validate.ps1`。
- 检查四个包的程序集、README、nuspec、符号、版本和依赖；确认没有旧 DI 包产物、旧程序集或对旧 DI 包的依赖。
- 新建干净消费端验证主包、Configuration、ServiceDiscovery、AspNetCore 的最小安装路径；适配包可以传递引入主包，不要求重复安装所有包。
- 先使用本地打包产物验证；预览版发布后再用独立包缓存从 NuGet 验证，正式版重复执行必要的发布消费检查。不能用项目引用测试代替包消费测试。
- `0.3.0` 旧 DI 包不发布；旧版本仍可使用。若后续需要 NuGet 弃用说明，单独处理元数据，不删除或改写旧发布事实。

### 8.2 Pages 与版本选择

[`tools/sync-site.ps1`](../tools/sync-site.ps1) 当前硬编码五个包 ID，要求 HTML 存在每个包的版本链接，并通过包含“五个包均已发布”的正则更新版本。这三处需要一起调整；[`pages.yml`](../.github/workflows/pages.yml) 的五包步骤说明也要更新。

- 候选版本小于 `0.3.0` 时按历史五包检查；从 `0.3.0` 起按四包检查，不等待不会发布的 DI `0.3.0`。
- 官网包表与所展示稳定版本的包集合一致，不能只替换版本号而留下 DI `0.3.0` 链接，也不能为旧版本提前展示不存在的能力。
- 四包尚未全部索引、网络失败或索引超时时保留上次已部署站点，不对外声明发布完成。
- 验证旧五包标签、五到四的切换、新四包标签、部分索引和失败保留场景；测试使用固定响应或模拟源，不依赖 NuGet 实时索引时间。
- 保持稳定版筛选和按数字比较版本的规则。若更新资源版本、404 或 sitemap，继续沿用站点同步规则。

## 9. 实施顺序与任务

分阶段提交，包迁移与生命周期改造可分别审阅；中间状态不作为完整的 `0.3.0` 对外发布。

| 阶段 | 任务 | 完成条件 |
| --- | --- | --- |
| P0：固定 API 与迁移对照 | 明确公共命名空间、宿主入口、模块定向预连接、健康检查支持范围、bootstrap 配置形式及 AOT 绑定路径 | 有逐项 API/选项迁移表与行为约定，无关键默认值空白 |
| P1：工程和包迁移 | DI/Hosting/健康检查移入主包；更新项目引用、直接依赖、API 基线、测试和示例编译 | 四个发布项目可构建，旧 DI 项目无残余引用；类型移动记录完整 |
| P2：模块生命周期 | 分离注册/启动；Config/Naming 定向连接；补初始化、取消、关闭和失败资源清理；明确预连接/健康策略 | 专项行为测试通过，未使用模块无额外连接 |
| P3：配置与应用接入 | bootstrap 仅 Config、保持所有权；完善选项与迁移；更新 Web 和 Worker 示例 | 配置重载、故障恢复、注册注销及组合使用通过验证 |
| P4：文档与发布流程 | 完成第 7、8 节清单，迁移文档、CI、官网及历史版本包集合处理 | 文档与产物一致，四包本地消费与 Pages 固定场景验证通过 |
| P5：预览与正式发布 | 发布预览验证破坏性变更，再按既有流程准备 `v0.3.0` | 正式版验收清单完成，发布说明使用实际结果 |

## 10. 验收矩阵

| 场景 | 必须验证的结果 |
| --- | --- |
| DI-only | 注册、解析和宿主默认启动不产生隐式模块连接；没有自动健康检查或预连接服务 |
| Config-only（按需操作或定向连接） | 只连接 Config；无 Naming/AI/Lock 握手和心跳，无无关模块启动失败 |
| Naming-only（按需操作或定向连接） | 服务发现或注册只激活 Naming，重连后订阅与注册恢复 |
| 旧显式连接入口 | 无参 `ConnectAsync()` 保持 Config + Naming 语义；新 Host、Configuration、ServiceDiscovery 和 Web 注册不再无条件调用它 |
| AI-only | 不因 Host 接入连接 Config/Naming；遵守既有 HTTP/gRPC 传输选择，HTTP-only 资源不强开 AI gRPC |
| 混合模块 | 各模块连接独立、共享基础资源，重复接入没有重复连接或 hosted service |
| 并发首次使用 | 同模块只有一个初始化尝试，成功连接复用；失败后下一次可以成功 |
| 取消隔离 | 首调用者或等待者取消不取消其他调用者的共享连接尝试 |
| 关闭竞态 | 建连中关闭、重复/并发释放、创建失败均无未清理对象、事件订阅和后台任务 |
| 显式预连接 | 遵守模块、超时、取消和启动容错配置；必需模块不陷入等待流量才能连接的循环 |
| 健康检查 | 只观察声明且支持的模块；与预连接策略可不同，不触发网络活动；Worker 有可观察输出 |
| 配置源与宿主并用 | bootstrap/宿主各自所有权清楚；显式 reload 成功替换、失败保留，普通变更不重建客户端 |
| Web 自动注册 | 实际监听地址发布、注销和断线重放仍正确；没有将 Web 框架依赖带入主包 |
| Native AOT | 直接创建和主包 DI delegate 路径发布通过；配置节入口按承诺验证，无全局告警压制 |
| NuGet 消费 | 四包干净恢复/构建/运行，无旧 DI 包依赖或程序集冲突，保留包版本一致 |
| CI / Pages | 精确四对产物，旧五包与新四包规则均正确，索引失败不发布错误站点 |

运行现有单元测试和受影响的真实服务端集成测试，保留当前 Nacos 版本矩阵；不以未来新增测试的预计数量替代实际结果。

## 11. 发布完成清单与范围限制

- [x] 四包工程、依赖、公共 API 及迁移表完成，旧 DI 项目退出解决方案和发布产物。
- [x] 注册/启动/健康检查边界和模块生命周期满足验收矩阵。
- [x] bootstrap 配置、所有权和 AOT 路径明确，示例与新接入方式一致。
- [x] 第 7 节当前版本文档更新完毕，历史发布记录保留。
- [x] 本地 Release 构建、全量单元测试、既有集成矩阵、Linux x64 Native AOT、四包消费及 Pages 离线切换验证通过。
- [x] 开发提交 `6c61c7a` 的八项远程 CI 与 Windows Native AOT 验证通过，PR #4 已合并。
- [x] 预览版和正式版迁移说明完整，外部 Aspire 兼容状态如实记录。
- [x] `v0.3.0-preview.1` 标签流水线全部十项任务通过，四包与 GitHub Release 已发布。
- [x] 预览版四包均已在 NuGet 官方源索引，四个独立消费端使用全新缓存完成还原、Release 构建及运行。
- [x] 正式版公共 API 已晋升到四份 Shipped 基线，四份 Unshipped 仅保留 `#nullable enable`；Release 构建与 1,170 项单元测试通过。
- [x] `v0.3.0` 指向完整验证通过的 `f7932b4`，十项标签流水线成功，四包、符号包和正式 GitHub Release 已发布。
- [x] 正式版四包精确版本页面全部可访问，官方源四个独立消费端完成还原、Release 构建与运行，无旧 DI 包或 SDK 版本漂移。
- [x] Pages 在四包全部索引后自动部署，官网 0.3.0 的 55 项线上检查和浏览器交互验收通过。
- [x] changelog 使用实际正式发布、官方消费及官网验收结果，保留历史验证和范围限制。

本版不实现 AI/MCP 执行适配、bootstrap 自动共享、统一主动探测、更多 NuGet 拆分或新的客户端池/命名客户端体系。包体、依赖数量和连接数量分别记录，不能将合包宣传成减少所有依赖，也不能将按需连接宣传成完全零对象或零内存开销。

### 本地验证记录

2026-12-31 核对的本地结果如下，测试报告位于仓库的 `TestResults/`。

| 验证范围 | 结果 | 报告 |
| --- | --- | --- |
| Release 解决方案构建 | 12 个项目，零警告零错误，启用 `ContinuousIntegrationBuild` | `artifacts/ci-030/` |
| 单元测试 | 1,170/1,170 通过，无跳过 | `unit-030-ci.trx` |
| Nacos 3.0.2 基础集成 | 34/34 通过 | `nacos-3.0.2-final.trx` |
| Nacos 3.2.4 基础与 AI 集成 | 63/63 通过，其中基础 34 项、AI 29 项 | `nacos-3.2.4-final.trx` |
| Nacos 3.3.0 基础集成 | 34/34 通过 | `nacos-3.3.0-base-revalidation.trx` |
| Nacos 3.3.0 Agent、HTTP 发布与 Lock 集成 | 18/18 通过 | `nacos-3.3.0-agent-revalidation.trx` |
| Linux x64 Native AOT | 本机容器内发布并运行，读取真实配置及 DI Config readiness 通过 | `artifacts/check-030/aot-linux-x64/` |
| Worker | 真实 Nacos 配置读取、配置推送、健康状态输出及关闭通过 | `samples/Sample.ConfigConsole/` |
| 本地预览包 | `0.3.0-preview.1` 的四对包与四个单引用消费端通过 | `artifacts/preview-030/package/release/` |
| 本地正式版本包 | `0.3.0` 的四对包与四个单引用消费端通过 | `artifacts/check-030/package/release/` |
| Pages 离线验证 | 旧版五包、新版四包、索引不完整和网络失败场景通过 | `tools/test-sync-site.ps1` |

以上集成测试合计 149 项，与既有 CI 五组矩阵一致。首轮 Nacos 3.3.0 基础集成遇到 Docker 未实际映射 HTTP 端口，测试容器已补充端口映射检查与重试，基础组及 Agent 组复测全部通过。

本地包通过 `MinVerVersionOverride` 验证预览及正式版本形态。Windows Native AOT 使用远程 Windows runner 验证。2026-12-31，提交 `b53f5af` 的八项远程验证全部通过，覆盖 1,170 项单元测试、149 项集成测试、Windows x64 Native AOT 发布、四对包及四个独立消费端。[PR 验证流水线](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52953012373)

后续开发提交 `6c61c7a` 的[八项远程验证](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52958534051)全部通过，PR #4 已合并到 `main`。
`v0.3.0-preview.1` 的[标签流水线](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52961842439)全部十项任务成功，包含 NuGet 发布与 GitHub Release。
随后执行 `tools/test-packages.ps1 -FromNuGet -Version 0.3.0-preview.1`，四包从官方源完成独立消费验收，精确版本页面全部可访问。
正式版基线晋升后的本地 Release 构建零警告、零错误，1,170 项单元测试全部通过且无跳过。

### 正式发布验收记录

2026-12-31，正式准备提交 `f7932b4` 的[八项 PR 验证](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52967750810)全部通过，[PR #5](https://github.com/lolitacoding/nacos-dotnet/pull/5) 已合并。
`v0.3.0` 标签指向该提交，其[正式标签流水线](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52970846295)全部十项任务成功，包含 NuGet 发布与正式 GitHub Release。
独立核对该标签流水线的六份 TRX：1,170 项单元测试、149 项集成测试全部通过，无失败、无跳过；Windows x64 Native AOT、四对包及四个产物消费端验证通过。

四个 `0.3.0` 包的 NuGet 精确版本页面全部返回 HTTP 200。执行 `tools/test-packages.ps1 -FromNuGet -Version 0.3.0`，仅使用 nuget.org 和全新缓存，四个独立消费端均完成还原、Release 构建与运行，构建零警告、零错误；依赖和程序集检查未发现旧 DI 包或 SDK 版本漂移。

[Pages 自动部署](https://github.com/lolitacoding/nacos-dotnet/actions/runs/52972855836)在四包全部索引后成功，随后对[官网](https://lolitacoding.github.io/nacos-dotnet/)执行 55 项线上检查，确认四包链接、两处安装命令、固定 `v0.3.0` 的文档链接、0.3.0 接入说明、静态资源、404、robots 及 sitemap 均正确。浏览器验收确认主题切换、四个代码面板、方向键切换与安装命令复制反馈正常。

P5 发布验收已完成。外部 Aspire 仓库的兼容核查和发布仍按第 7 节记录的跨仓库范围单独处理。
