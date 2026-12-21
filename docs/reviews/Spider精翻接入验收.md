# Spider 精翻接入验收

2026-12-21，覆盖 [ROADMAP 第十一章](../../ROADMAP.md#十一外部任务来源与-spider-精翻接入) 三期。按[接口约定](../back/Spider精翻接口约定.md)接入 Spider 外部执行任务。用户操作步骤见 [README](../../README.md#接入-spider-精翻任务)。

**本机通过。** 三章样书最终有 8 个可译分段，8 段有译文，1 段经人工确认，另有 1 个跳过段。未同步正文 0 段，待核对回执 0 段。Spider 外部 HTTP 接口和 MCP 的 `check_completion` 都返回完成，无交付缺项。检查导出的 TXT、Markdown ZIP 与 EPUB，顺序、标题与正文相符。

## 环境与边界

| 项目 | 做法与结果 |
|---|---|
| 本机服务 | Windows 上运行 MyTranslator Release API 和裁剪后的 Web。加载本地 ts_novel_spider `ccfa245` 的 `ControlCenterService`、真实外部 HTTP 路由和 stdio MCP 服务。监听回环地址，使用独立内存书库、临时 SQLite、临时令牌及合成日译中样书。未改 Spider 仓库，未访问正式部署。 |
| MCP 对照 | 用 Spider 自带 SDK 连接 `refined-external-mcp.js`。核对 `list_tasks` 的授权范围、`read_materials` 的逐章材料以及 `check_completion` 的完成标记和缺项。MyTranslator 运行时直接访问同一外部 HTTP 服务，无需启动 MCP 子进程。 |
| 本地资源 | 复用 .NET SDK、NuGet 缓存、本机 Edge、Playwright、Node.js 和 Spider 已有构建与依赖。模型请求由本机 OpenAI 兼容替身处理，核对发送范围和返回内容。未下载模型、浏览器或安装包，未评估真实模型译文质量。 |
| 容器 | 本机无 Docker、Podman 或可用的 WSL 发行版，未运行镜像或容器网络。按 API Dockerfile 的复制范围在独立目录离线还原与发布 Release 成功。HTTP 替身验证允许的 `http://spider:3001` 及协议、主机、端口和路径不匹配时的拒绝行为。实际容器 DNS、网络与密钥卷仍需在部署环境验证。 |
| 回归 | `dotnet build MyTranslator.slnx --no-restore` 为 0 警告、0 错误。随后 `dotnet test MyTranslator.slnx --no-build --no-restore` 通过 578 个，API 335 个、共享层 243 个，0 跳过。普通 Markdown 和 URL 导入的 HTML 分别经替身翻译、导出，与期望文件逐字比较，保留粗体、HTML 和受保护的 pre。 |

## 样书操作与核对

1. 在同一本书创建两个独立外部执行任务。预览各自只显示被授权的任务。撤销旧令牌后，换入另一任务令牌被拒绝，换入原任务的新令牌成功，本地译文还在。检查前端持久存储、MyTranslator 响应、日志、模型请求及临时数据库与 WAL，未发现样书的明文 Spider 令牌。
2. 从「新建任务 → Spider 精翻」导入两章同名样书。两章都有第 0 段和重复句。6 段中 1 段跳过，1 段已有译文，初始 1/5 段有译文、0 段已确认。AI 只收到 4 个缺译分段和适用术语。已有译文未改变，多行表格保持一段。审核覆盖 5 段。人工改译和确认后，Spider 正文未变。
3. 对当前草稿和 Spider 已保存正文分别核对术语。切换草稿后，延迟响应不覆盖新状态。只勾选第二章第 0、1 段，代理在 Spider 已保存后断开连接。重启 MyTranslator 后，以同一请求编号和原内容恢复回执。第一章同序号段未变，成功项不再出现在待回写清单中。另一次中断无需重启即可恢复。
4. 模拟另一端人工改译，同批同时出现成功和冲突。对照后可以采用远端，也可以保留本地再选择回写。活动翻译期间改写返回 `409 task_busy`。自动化用例补充旧修订、部分失败、重复提交、超限拒收、原文变化和连续修订保留冲突。
5. 对照补全作品名、作者、简介、标签、共用卷名及同名章标题。另一端修改标题时收到冲突，重读仍保留草稿。正文已齐但缺卷名和整章审核意见未处理时，交付检查仍列 2 项。发布分段意见并同步说明，另一端处理整章意见后刷新可见。双向同步不改变译文或确认状态。
6. 新增同名章节，取消后仍为 5 段，应用后为 7 段，重复比较无新增。仅指定第 6 段补译，第 7 段仍待翻译。随后在第二章首部插段并改写第三章一段，应用后为 8 段。原第 3 段移至第 4 段，分段 ID、已确认状态和译文都保留。旧译「春雨」可查。选第 7 段补译和回写时，只改动第三章第 0 段。应用修订前后对比 Spider 原文无变化。API 用例另覆盖中间插章、调序、删段和重复句歧义。
7. 追加 205 个缺译词。浏览器跨页编辑第 1、9、190 条，按名称查到第 204 条并补译，另核对末条。其余 200 条通过 API 分两批各 100 条提交，逐条回读。核对成功结果过期后撤下通过提示，模拟 502 也不沿用旧结论，重查后恢复。
8. 下载 Spider 纯译文的三种格式。检查「冬雪卷」下「第一个早晨」至「第三个早晨」顺序、远端校对句、表格单元格、段内换行和新旧章译文。Markdown 保留粗体和表格，EPUB 解包检查章节 XHTML 及导航，均无内部占位符。跳过的扉页保持原文。

**交付边界**　网页端已有导入和工作台入口，共享组件覆盖正文、术语、作品与标题、交付核对、审核意见、章节变化。任务创建、令牌签发、书库阅读和整书导出仍由 Spider 负责。MAUI 桌面端属 ROADMAP 第六章。Spider 的审核处理接口缺少原子版本条件，已在写前核对和写后回读结果及说明，仍不能排除两次请求之间的并发覆盖。

## 审查结果

- 范围为 `a3c90f2...d9ae323` 中的 Web 导入页、工作台及共享组件。未新增页面。下表按 [前端审查标准](../front/审查标准.md) 给出修复后的结果，文件行号对应此范围末端。组件位于 `src/MyTranslator.Shared/Components`，页面位于 `src/MyTranslator.Web/Pages`。
- 结论为通过（阻断 0 / 严重 0 / 一般 0 / 建议 0）。未发现需调整的规范。
- 在真实 Edge 无头模式验证 1024×768、1440×900、1920×1080 以及亮暗主题。以浏览器操作覆盖主要流程，以代码和自动化测试检查其余路径。未进行屏幕阅读器实机测试。

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 需求符合 | 契约与错误映射 | 通过 | `SpiderPanelBase.cs:40` 统一请求，`Services/ApiErrorMessageProvider.cs:41` 按 code 查 `Resources/Errors.resx:301` | — |
| 需求符合 | ROADMAP 验收 | 通过 | `TaskImport.razor:51`、`SpiderWorkspace.razor:7`，上述样书流程及专项 API 回归 | — |
| 需求符合 | 401 与访问保护 | 通过 | `Services/ApiClient.cs:70`，未登录及本地 401 均转到登录页，Spider 令牌失效留在工作台 | — |
| 需求符合 | 任务状态与进度 | 通过 | `SpiderDelivery.razor:29` 区分本地计数、回执和远端结果，过期、草稿及失败时不显示已通过 | — |
| 需求符合 | 刷新后保存内容 | 通过 | `SpiderBody.razor:111`、`SpiderConflictTests.cs:108`，重启后恢复原批，保留后续编辑 | — |
| 规范符合 | 主题色与字号 | 通过 | `SpiderConnection.razor:8`、`SpiderDelivery.razor:29` 使用 Typo、Color、Severity | — |
| 规范符合 | 字体 | 通过 | `Theme/MyTranslatorTheme.cs:14`、`wwwroot/css/mt.css:5`，标记预览沿用 mt-mono | — |
| 规范符合 | 语义色 | 通过 | `SpiderSource.razor:123` 已确认用绿色，`SpiderReviews.razor:38` 来源及意见用信息色 | — |
| 规范符合 | 自适应 | 通过 | `TranslationEditor.razor:102`、`SpiderBody.razor:49`，沿用断点与自动换行，三档宽度下文档和面板均无横向溢出 | — |
| 规范符合 | 通用组件 | 通过 | `SpiderWorkspace.razor:7` 使用 MudTabs，`SpiderTitleDialog.razor:4` 使用 MudDialog | — |
| 规范符合 | 领域组件复用 | 通过 | `TaskDetail.razor:74`、`TaskDetail.razor:89` 复用共享面板和令牌组件 | — |
| 规范符合 | 文案归集 | 通过 | `MyTranslator.Shared.csproj:33` 起登记资源，`SpiderPanelTests.cs:23` 验证中文错误和组件资源 | — |
| 交互与状态 | 分级反馈 | 通过 | `SpiderBody.razor:10`、`SpiderBody.razor:55`、`SpiderBody.razor:169` 分别处理横幅、加载和结果 | — |
| 交互与状态 | 危险操作 | 通过 | `ConfirmDialog.razor:15` 红色确认按钮，`SpiderPanelBase.cs:24` 仅明确同意才继续，实测取消不提交 | — |
| 交互与状态 | 自动保存、改动和确认 | 通过 | `SegmentList.razor:27`、`TranslationEditor.razor:723`，正文回写保留确认状态 | — |
| 交互与状态 | 快捷键与帮助 | 通过 | `TranslationEditor.razor:698` 至 731，列表上下键、F2、工具栏问号与 Esc 实测，保存及确认沿用共享编辑器 | — |
| 交互与状态 | 空态、加载和失败 | 通过 | `SpiderTerms.razor:42`、`SpiderSource.razor:145`，重试回到相应读取或检查动作 | — |
| 可访问性 | 键盘顺序与 Esc | 通过 | `SpiderEditBase.cs:30`、`SpiderTermDialog.razor:14`，连续 Tab 20 次不丢焦点，Esc 可退出 | — |
| 可访问性 | 焦点可见 | 通过 | `MyTranslator.Web/wwwroot/css/app.css:22` 的主色焦点环，输入框沿用 MudBlazor 聚焦样式 | — |
| 可访问性 | 状态三通道 | 通过 | `SpiderBody.razor:34`、`SpiderSource.razor:99` 有颜色、图标与文字 | — |
| 可访问性 | 亮暗正文对比度 | 通过 | `Theme/MyTranslatorTheme.cs:37`，浏览器抽测面板正文亮色约 15.16∶1，暗色按透明度合成后约 6.67∶1 | — |
| 可访问性 | 可见标签 | 通过 | `SpiderConnection.razor:12`、`SpiderTermDialog.razor:34`，服务、令牌与逐词编辑框均有标签 | — |
| 可访问性 | 图标名称 | 通过 | `TranslationEditor.razor:73` 的图标按钮有 aria-label，`SpiderBody.razor:73` 带分段号 | — |
| 可访问性 | 动态播报 | 通过 | `SpiderConnection.razor:17`、`SpiderDelivery.razor:18` 使用 aria-live，分页计数有 status | — |
| 可访问性 | 触控目标 | 通过 | `SpiderWorkspace.razor:7`、`SpiderTerms.razor:7`，抽测面板 13 个可见操作目标，宽高均至少 24 像素 | — |
| 可访问性 | 弹窗焦点 | 通过 | `SpiderTerms.razor:162`、`SpiderTermDialog.razor:5`，键盘打开、焦点留在弹窗、关闭后返回触发按钮 | — |
| 可访问性 | 关键信息常显 | 通过 | `SpiderBody.razor:77` 至 92，位置、两端译文和状态可直接查看 | — |
| 工程质量 | 双主题 | 通过 | `Theme/MyTranslatorTheme.cs:47`、`Theme/MyTranslatorTheme.cs:68`，实测标题、原文修订和交付核对 | — |
| 工程质量 | 长列表与渲染 | 通过 | `SpiderTerms.razor:58` 虚拟化术语表，`SpiderTermDialog.razor:66` 将可编辑字段限制为每页 8 个，保留跨页输入 | — |
| 工程质量 | 样式隔离 | 通过 | `SpiderBody.razor.css:1`、`SpiderSource.razor.css:1` 仅控制预览换行，未增加静态行内样式 | — |
| 工程质量 | 组件版本 | 通过 | `MyTranslator.Shared.csproj:28`、`MyTranslator.Web.csproj:18` 均为 MudBlazor 9.8.0 | — |
| 工程质量 | 无废弃实现 | 通过 | `SpiderWorkspace.razor:7` 至 26 六个面板均有入口，检查增量未发现注释掉的旧实现 | — |

浏览器验收另发现确认框取消时仍可执行操作、正文回执丢失后未立即提供恢复入口、长表编辑时虚拟行回收导致焦点丢失。已在 `34f83ed` 和 `087e39f` 修复并复测。后续并发回归复现同一处理结果下说明被改写、回执丢失后修订导致审核意见显示两次，已在 `d9ae323` 修复。再用真实本机 Spider 验证说明去空白、清空、另一端并发改写后回读返回 409。

以下两项独立审查以 `git diff a3c90f2...bbd17f0` 为范围，行号指向初审版本。表中保留各自发现与修复结果。

## Standards

| 初审发现 | 证据与依据 | 处理 |
|---|---|---|
| API 镜像发布阻断 | `MyTranslator.Api.csproj:11` 引用 SpiderContracts.cs，`MyTranslator.Api/Dockerfile:8–10` 只复制了原共享文件，见《GitHub Actions 发布约定》42 行 | `1a48e7a` 补齐复制范围，离线复现发布成功 |
| 连续原文修订清掉尚未处理的冲突 | `SpiderRevision.cs:96–97,110–124`、`SpiderWrite.cs:61,97`，违背精翻契约的冲突与修订约定 | `afced64` 延续未决状态和最新对照版本，加入回归 |
| 混排代码块进入待译正文 | `MarkdownExtraction.cs:163–178` 仅保护整段代码，与 ADR-0002 的保护要求不符 | `afced64` 按 Markdown 块保护并回归 |
| 去除首尾空白后仍认为已同步 | `SpiderWrite.cs:77,137` 与正文预览和回写契约不符 | `afced64` 保留预览原值，提交前按 Spider 的实际保存规则拒绝不一致的内容 |
| 术语预检的旧错误仍可能覆盖新草稿 | `SpiderTerms.razor:95–110`、`SpiderPanelBase.cs:49–52`，见 AGENTS 第 10 节 | `02451d0` 检查组件是否已关闭、草稿或请求是否已变更 |
| 重试恢复到无关清单或原文预览 | `SpiderTerms.razor:42`、`SpiderSource.razor:24`，见《交互规范》第 3 节 | `02451d0` 区分预检、术语列表和旧译读取 |
| 原文变化标签缺少图标和语义色 | `SpiderSource.razor:46,95,99`，见《设计规范》第 2.2 节 | `02451d0` 补齐三通道 |
| 旧译、审核意见、标题和术语列表缺游标 | `SpiderEndpoints.cs:15,21,29,41`，见 AGENTS 第 6 节 | `02451d0` 用 OpaqueCursorCodec，校验资源和快照，页长 1–200 |
| 重复逻辑建议 | `SpiderGlossary.cs:46`、`SpiderTermSync.cs:53` 的术语筛选和分组 | `02451d0` 复用 TranslatedTerms |
| 数字代表页签的可读性建议 | `SpiderDelivery.razor:54–57` 用数字跳转 | `02451d0` 改为 SpiderWorkspace.Tab |

## Spec

未发现超出第十一章范围的功能。初审有五处实现不完整。

| ROADMAP 验收原文 | 初审发现 | 处理 |
|---|---|---|
| 「冲突段不被静默覆盖」 | `SpiderRevision.cs:96–97,110–124` 再次修订可能解除未处理冲突 | `afced64` 加入连续修订用例 |
| 「回执丢失时用相同 `requestId` 原样重试，修订后用新批次提交」 | Spider `routes/refined-external.ts:18` 有 8 MiB 上限，`SpiderWrite.cs:84,104–115,145` 遇明确拒收仍锁住批次 | `afced64` 预检序列化字节数，413 允许缩小范围 |
| 「同步严重度、涉及段落、建议、处理结果与说明」 | `SpiderReviews.cs:62–63,76–77,149–150` 本地改译后禁止处理已发布、仍待处理的远端意见 | `afced64` 区分本地快照过期和远端已被取代 |
| 「允许保留远端或选用本地版本」 | `SpiderWrite.cs:57,67–68` 回到上次同步译文时冲突从清单消失 | `afced64` 未裁决的冲突保留在对照清单 |
| 「重新翻译和回写只影响选定段落」 | `TranslationContracts.cs:3–9`、`TranslationRunProcessor.cs:96–104` 缺少限定补译范围的请求和执行逻辑 | `046ee89` 增加可选 segmentOrders，持久化范围并验证实际模型输入 |

Standards 共 10 项，最严重的是 API 镜像缺依赖导致发布阻断。Spec 共 5 项，最严重的是再次修订会解除未处理的冲突。两组均已修复。
