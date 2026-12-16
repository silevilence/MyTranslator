> 🚨 逐段校对有明显障碍。主动退出会丢草稿，语言填错仍能按旧设置确认，连续按快捷键也会中断。

# MyTranslator · CAT 工作流审查

2026-12-16　·　Web 版 `6258de8`　·　个人用 AI 初译，再逐段校对、交付

## 审查结果

- 范围为登录、任务看板、导入与重新提取、参考资料、翻译和审核、编辑与确认、检查、术语表、翻译记忆库、导出、设置及 Token 管理。按《前端审查标准》五个维度走查。
- **结论为不通过。阻断 7 项，严重 8 项，一般 5 项，建议 3 项。** 按下表编号去重。阻断项按现行规范或功能失效判定，修复后须复查。产品能力差距另列，不把竞品有的功能一律算作本项目缺陷。
- 本轮只审查和设计。[完整重构方案](CAT工作台重构方案.md) 给出页面布局、接口边界、实施顺序和验收用例。

### 一笔金额怎样漏到了导出文件里

用五段英文帮助文档测试。本地模拟模型按测试安排把原文中的 **$50** 译成 **5 美元**。模拟审核在第 1 段留下严重意见，建议核对为 50 美元。回到页首，界面两处显示“完成”，下方明确写着“已确认 0 / 5”，右上角显示“译文已齐备，可按原格式下载”。点一次导出，下载的 TXT 里确实是 5 美元。

这符合《任务管理接口约定》的导出条件。风险在于，用户做交付决定时看不到那条意见。改成 50 美元并确认后，意见仍显示为“严重”，没有上次审核时的译文可供核对。**建议在导出旁列出待核对的数量，点击直达原段，仍允许下载未校对完的版本。** 本例用于验证工作流，不能据此判断模型翻译质量。

[审核后导出前的页首](cat-20261216/reviewed.png) · [同一次任务中的严重意见](cat-20261216/editor.png) · [修正后再次进入任务](cat-20261216/finaltop.png)

## 现场复现与优先级

文件简写中，`C/` 指 `src/MyTranslator.Shared/Components/`，`S/` 指 `src/MyTranslator.Shared/`，`W/` 指 `src/MyTranslator.Web/`，`A/` 指 `src/MyTranslator.Api/`。规范均在 `docs/front/`，接口约定在 `docs/back/`。条款后的“体验”表示产品判断，不是新增的强制条款。

### 先修这七处

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 交互与状态 | B1 主动退出丢草稿。保存第 2 段，再改一句，看到 ● 后点退出。没有确认框，重登只剩上一次保存的内容。先询问，再清凭据，保留 401 强制退出路径。 | 不通过 | 《设计》§1.5、《交互》§2 · `W/Layout/MainLayout.razor:55-58` 先退出，`C/TranslationEditor.razor:335-347` 无凭据时放行 | 阻断 |
| 需求符合 | B2 页面报错时仍用旧语言确认。先设 en → zh-CN，再把源语言改成 zh-CN 并离开输入框。两栏报错，点确认，实际 PUT 仍发 en → zh-CN，状态变成已确认。会让翻译记忆库沿用用户以为已改掉的语言对。无效时拦住所有依赖语言对的入口。 | 不通过 | 《任务管理》保存译文、《编辑器基础》数据与保存 · `W/Pages/TaskDetail.razor:165-171,405-416`，`C/TranslationEditor.razor:281-283,297-298` [现场](cat-20261216/pair.png) | 阻断 |
| 交互与状态 | B3 连续确认中断。从译文框按 Ctrl+Enter，第 3 段保存并进入第 4 段，焦点落到 BODY。再按一次仍停在第 4 段。Ctrl+S 后也失焦。保存后恢复插入点，换段后聚焦新译文。 | 不通过 | 《交互》§2、§5 · `C/TranslationEditor.razor:14,133,155-158,371-388`，`C/SegmentEditorPanel.razor:65-68,122` | 阻断 |
| 交互与状态 | B4 批量选择无法按原按钮取消。加载 245 段，连续两次点击“选择/取消已加载分段（最多 200）”，计数为 200 → 200。取消条件要求选满 245，选择却只取前 200。拆成“选前 200 段”和“清除选择”，逐个勾选也应限额。 | 不通过 | 《交互》§2、《任务管理》批量确认 · `C/TranslationEditor.razor:296,311-316` [现场](cat-20261216/batch.png) | 阻断 |
| 规范符合 | B5 输入错误时看见变量名。无效网址显示 `_urlError`，无匹配的选择器显示 `_selectorError`，空术语弹窗显示四个字段名，空提供商名称显示 `_nameError`。Razor 把字符串参数当字面量。改用实际本地化值并验证失败路径。 | 不通过 | 《组件》§4–5、《交互》§3 · `W/Pages/TaskImport.razor:34`，`C/ReextractionPanel.razor:19,119-127`，`C/TermEditDialog.razor:18,27,38,48`，`C/ProviderEditDialog.razor:16` [现场](cat-20261216/invalid.png) | 阻断 |
| 可访问性 | B6 高频按钮文字对比度不够。“确认”白字在亮色为 2.28∶1，暗色为 1.74∶1，暗色“保存”和“导出文件”为 2.54∶1。分开定义按钮前景及底色。 | 不通过 | 《设计》§3.3、《审查》维度四 · `S/Theme/MyTranslatorTheme.cs:48-73`，`C/SegmentEditorPanel.razor:74-79` [深色](cat-20261216/finaldark.png) | 阻断 |
| 规范符合 | B7 登录样例和占位符各自把字号写死为 13px。字号本身符合等宽层级，定义位置违反统一取值要求。改为共享主题变量。 | 不通过 | 《设计》§2、§3.3 · `W/Pages/Login.razor.css:19`，`C/SegmentMarkupViewer.razor.css:9` | 阻断 |

B5 的同类静态写法共 18 处，包含上面实测路径。另查 `C/ModelEditDialog.razor:18,26`、`C/GlossaryManager.razor:26`、`C/TaskReferencePanel.razor:40` 和两种运行面板第 27 行等。其余分支未逐个触发。对重新提取的服务端错误，还应收回组件内的错误码分支，统一走 `S/Services/ApiErrorMessageProvider.cs:41-51`。

### 影响校对效率与交付判断

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 需求符合 | S1 三处语言对相互独立。翻译填 en，审核与确认的源语言仍空白。审核自动识别时不注入术语，首次确认返回 422，草稿保留。默认共用任务语言，覆盖值单独标明。 | 不通过 | 体验，参见《任务参考资料与多术语表》任务参考资料 · `C/TranslationRunPanel.razor:219-220`，`C/ReviewRunPanel.razor:220-221`，`W/Pages/TaskDetail.razor:204-207`，`A/Translation/TranslationRunService.cs:129-132` | 严重 |
| 可访问性 | S2 按 15 次 ↓，右栏编辑第 16 段，左栏滚动位置仍为 0，第 16 行没有渲染。当前行还主要靠蓝线标识。按段定位虚拟列表，增加当前行文字与读屏状态。 | 不通过 | 《交互》§2、《设计》§1.3 · `C/TranslationEditor.razor:381-388`，`C/SegmentList.razor:5,79`，`C/SegmentList.razor.css:9-16` [第 16 段](cat-20261216/batch.png) | 严重 |
| 交互与状态 | S3 草稿已改为 75 美元，下面的“当前译文”仍写 50 美元、差异 0%。虽有上次保存提示，局部标题仍有歧义。传入现成的脏标记，保存后再比较。 | 不通过 | 《TM》§9.1 · `C/TranslationEditor.razor:66-74` 未传 `HasDirtyEdit`，`C/TmComparisonPanel.razor:6-9,126-150` [同屏对照](cat-20261216/dirty.png) | 严重 |
| 交互与状态 | S4 无效 Token 先提示“Token 已保存”，首个任务请求 401 后回到登录，仍见绿色提示，缺少失败原因。验证后再提示成功，明确说明失效。 | 不通过 | 《交互》§1、§3 · `W/Pages/Login.razor:84-98`，`S/Services/AuthStateProvider.cs:26-30`，`S/Services/ApiClient.cs:48-74` | 严重 |
| 需求符合 | S5 顶部导出区没有列出严重审核意见、未对齐术语或检查覆盖范围。已复现错误金额直接下载。提供交付前核对并允许继续导出。 | 不通过 | 体验，现行导出契约允许 · `W/Pages/TaskDetail.razor:38-60,216-222`，`A/Program.cs:54-56` | 严重 |
| 交互与状态 | S6 校对后仍显示原严重意见，无法区分已经修改、仍待核对和从未审核。保留只读原意见，补充审核对应版本和个人处理记录。 | 不通过 | 体验，《AI 审核》§12.1 要求只读 · `C/ReviewPanel.razor:4-26`，`C/SegmentEditorPanel.razor:83-84` | 严重 |
| 规范符合 | S7 进入任务先看到技术信息和参考资料。1440×900 已运行任务中，译文框上沿距文档顶部约 2515px。可点“编辑分段”跳转，1024×700 跳转后仍看不到输入框。恢复任务时直接展示校对区。 | 不通过 | 《设计》§1.4、《交互》§2 · `W/Pages/TaskDetail.razor:24-165`，`W/Layout/MainLayout.razor.css:1-4` [紧凑布局](cat-20261216/finalsmall.png) | 严重 |
| 需求符合 | S8 只能按顺序翻找。列表有审核意见数和违规，术语提示在详情，失败列表的序号不能跳转。重进又从第 1 段开始。补全任务筛选、定位与续校。 | 不通过 | 体验 · `C/TranslationEditor.razor:15-54,243-247`，`C/SegmentList.razor:41-51`，`C/TranslationRunPanel.razor:165-179` | 严重 |

### 其他发现

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 交互与状态 | G1 输入网址和 CSS 选择器后，按钮仍禁用，按 Tab 才启用。输入时同步有效性。 | 不通过 | 《交互》§3 · `W/Pages/TaskImport.razor:27-41`，`C/ReextractionPanel.razor:13-25` | 一般 |
| 交互与状态 | G2 尚无提供商时已提示去设置，仍能点开始翻译，实测 503 并重复显示入口。区分“已知没有配置”和“配置读取失败”。 | 不通过 | 《交互》§1、§3 · `C/TranslationRunPanel.razor:53-86`，`C/ReviewRunPanel.razor:53-60` | 一般 |
| 规范符合 | G3 无历史偏好时模拟系统暗色，页面仍是白底。上次手动设置应优先，未设置时跟随系统。 | 不通过 | 《设计》§2.1 · `S/wwwroot/js/storage.js:13-17`，`S/Services/ThemeService.cs:27-30`，`W/App.razor:6` | 一般 |
| 可访问性 | G4 分栏拖动区实测 10×684px，窄于项目 24px 目标。保留细线，扩大可抓取范围，避免遮住相邻控件。 | 不通过 | 《审查》维度四 · `C/EditorSplitArea.razor.css:4-9`，`C/EditorSplitArea.razor:8-11` | 一般 |
| 交互与状态 | G5 一个带粗体的短句产生四个只读引用、五个输入间隙，分成多行空线，容易填错位置。保持引用顺序，突出当前间隙和对应原文。 | 不通过 | 体验，ADR-0002 · `C/SegmentEditorPanel.razor:51-70`，`C/SegmentEditorPanel.razor.css:52-67` [实测](cat-20261216/tags.png) | 一般 |
| 工程质量 | N1 看板用循环渲染所有已加载任务，每 3 秒重读已加载页。添加虚拟化，采集长列表耗时后再决定是否改刷新契约。 | 建议 | `C/TaskDashboard.razor:80-82,267-296`。未测出渲染风暴 | 建议 |
| 工程质量 | N2 保存后等待摘要和全任务诊断，再换段。拆分关键保存与非阻塞诊断，保留版本校验。 | 建议 | `C/TranslationEditor.razor:281-288,373,393-432`。没有把潜在性能问题当成已测延迟 | 建议 |
| 交互与状态 | N3 首次配置存在“默认对”“提取修订”等内部词，任务编号占独立一行。改成直接说明本次使用的模型和影响范围，技术细节可展开。 | 建议 | `W/Pages/TaskDetail.razor:24-36`，`S/Resources/ReviewRunPanel.resx:18-35` | 建议 |

## 逐项走查

| 用户想做的事 | 实际结果与第一次卡住的位置 | 改动方向与依据 |
|---|---|---|
| 登录并进入任务 | 无凭据会转登录，有效凭据可进入。无效时 S4。静态代码显示开发示例区域一直渲染，只有一键填入按钮受配置控制。 | 登录失败原位提示，生产隐藏整个示例块。`W/Pages/Login.razor:32-49` |
| 找到昨天未校完的文档 | [看板](cat-20261216/home.png)能显示完成与确认两条进度，筛选只有任务状态。完成也可能一段未确认。 | 增加文件名搜索、待校对和继续位置。`C/TaskDashboard.razor:33-45,97-110` |
| 上传单文件或混合文件 | TXT 单文件成功，TXT 与 SRT 生成一个任务。再次选文件会替换原清单，容易误以为追加。 | 区分“添加”和“重新选择”，原有限额继续生效。`C/FileImportPanel.razor:11-39,107-122` |
| 输入网址或调整 HTML 提取范围 | 无效 URL 和无匹配选择器见 B5、G1。有效选择器预览并应用后从 2 段变 1 段。没有访问外部网页。 | 展示可识别的错误和前后差异，保留丢失译文警告。`C/ReextractionPanel.razor:43-47,141-153` |
| 让 AI 按背景和术语翻译 | 参考资料可选一份术语表，另有背景保存。自动识别不会注入术语，条件离开始按钮较远。 | 在开始旁显示“本次不使用术语”及原因。`C/TaskReferencePanel.razor:16-36`，S1 |
| 配好模型并开始翻译 | 浏览器实测空配置、缺名称、默认模型和 5 段成功。通用模型实测，专用格式仅核对代码和契约。 | 让创建与修复入口就近出现，审核只让选可用通用模型。`C/ProviderModelPicker.razor:100-134`，G2 |
| 追踪运行并处理失败 | 运行结果显示成功数、耗时和过程入口。失败明细是静态编号，局部失败仅查实现。 | 最近记录收在侧面，序号直达分段。`C/TranslationActivityPanel.razor:5-28`，S8 |
| 阅读 AI 审核意见 | 实测审核不改译文，严重意见有问题和建议。新旧意见难分，未审核也可能显示“暂无审核意见”。 | 先呈现审核覆盖情况，再呈现意见。`C/ReviewPanel.razor:4-28`，S6 |
| 编辑、清空、离开和恢复 | 切段自动保存、Ctrl+S、普通导航拦截、清空弹窗取消均可用。退出、连续键与回到上次位置见 B1、B3、S8。 | 把主动离开统一起来。`C/TranslationEditor.razor:318-347` |
| 批量确认 | 245 段加载成功，选择到 200 后无法一键取消。批量提交还可能遇到未翻译项。 | 操作前说明范围和无译文数量，整批失败保留勾选。B4 |
| 查违规、术语及历史译文 | 未译段有红色提示。新增 settings → 设置项后，编辑器正确显示期望译法出现 0 次。确认后能看到历史对比，改草稿时 S3。 | 区分“上次保存”和“正在编辑”，提供插入术语及复用参考。`C/RuleViolationBadge.razor:6-19`，`C/TermHint.razor:16-27` |
| 编辑带标记或字幕的句子 | HTML 标签受到保护。非法 SRT 指向第 1 条第 2 行，合法字幕显示编辑提示，但看不到持续时间。 | 改善间隙显示，字幕时长是后续能力。`C/SegmentEditorPanel.razor:37-70`，`ROADMAP.md:46-51` |
| 下载译文交付 | 实际读取 TXT，解包 ZIP 确认有两个原文件名和译文，字幕仍为 0 至 1 秒。下载入口对内容风险提示有限。 | 预览并核对后仍用现有导出。`W/Pages/TaskDetail.razor:38-56,343-370`，S5 |
| 管理访问凭据 | 临时库生成、隐藏、撤销测试凭据，撤销弹窗说明后果，撤销后状态更新。未读写系统剪贴板。 | 一次性展示和危险操作确认保留。`C/TokenManagementPanel.razor:24-49` |

## 和成熟 CAT 工具相比

对照的是厂商及项目手册，未在本机对比运行竞品。下列“缺口”指本次看到的 Web 工作流，后端已有部分能力。

| 工作环节 | 可借鉴的做法 | MyTranslator 现状与取舍 |
|---|---|---|
| 找到要处理的句子 | [Trados Studio 2024 课程](https://www.trados.com/media/es/images/Trados%20Studio%202024%20-%20Level%201%20-%20course%20outline%20EN_tcm238-165629.pdf#page=3)有未翻译筛选，[OmegaT 菜单手册](https://omegat.sourceforge.io/manual-latest/en/chapter.menus.html)提供下一未译段、下一不重复段等导航。 | 本系统有上下段和批量确认。AI 初译后，最需要的是“下一未确认段”和“下一条严重意见”，否则未译数为零时帮助有限。 |
| 核对并修订 | [Trados 官方审校培训](https://www.trados.com/media/images/trados-groupshare-2020-for-translators-and-reviewers_tcm234-169617.pdf#page=2)列出修订、批注和按条件筛选。[OmegaT 的检查菜单](https://omegat.sourceforge.io/manual-latest/en/chapter.menus.html)可检查项目或当前文件。 | 保留 AI 审核意见与规则违规的区别。优先做可定位的列表、旧意见标记和修改前后对比，个人场景暂缓多人审批。 |
| 复用已有翻译 | [Trados 课程](https://www.trados.com/media/es/images/Trados%20Studio%202024%20-%20Level%201%20-%20course%20outline%20EN_tcm238-165629.pdf#page=3)涵盖片段检索和重复句传播。[OmegaT 编辑菜单](https://omegat.sourceforge.io/manual-latest/en/chapter.menus.html)支持插入、替换匹配。 | 已有确认沉淀、相似匹配和逐字差异。Web 缺少选词查译、直接复用和重复句一致性处理。现有 `GET /api/tm/entries` 只按源文相似度查，不能保证搜到短语。见《TM》§5.1、`C/TmComparisonPanel.razor:48-85`。 |
| 准备交付 | [Trados 官方操作指南](https://www.trados.com/media/images/translate-file-in-10-easy-steps-2022-rws-en-1_tcm234-213936.pdf#page=2)将预览、质量检查纳入翻译流程。[OmegaT 窗口手册](https://omegat.sourceforge.io/manual-latest/en/chapter.windows.and.dialogs.html)提供搜索和筛选。 | 当前重新提取预览针对原文，和查看最终译文是两件事。先做双语通读和交付核对，再按格式扩展预览。 |
| 迁移旧资料 | [OmegaT 入门手册](https://omegat.sourceforge.io/manual-latest/en/chapter.instant.start.guide.html)说明使用既有翻译记忆和术语资源。 | 已有 TM 条目 API 与多术语表，未找到 Web 端 TM 管理或 TMX 交换入口。先接现有接口查旧译，再按实际文件需求做 TMX、术语表导入导出。`A/TranslationMemory/TranslationMemoryEndpoints.cs:11-80`，`W/Layout/MainLayout.razor:21-40` |

## 五维核对记录

同一问题在此引用原编号，不重复计数。“通过”只覆盖所列场景。“未验证”表示证据不足。

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 需求符合 | 字段、状态、错误映射 | 不通过 | B2、B5。字幕定位映射正常，`S/Services/ApiErrorMessageProvider.cs:74-84` | 阻断 |
| 需求符合 | ROADMAP 导入、编辑、审核及看板验收抽查 | 不通过 | `ROADMAP.md:143-149,222,253-265`，B3、B4 | 阻断 |
| 需求符合 | 无凭据拦截和 401 跳转 | 通过 | `W/App.razor:14-25`，`S/Services/ApiClient.cs:48-74`，无效凭据实测。提示另见 S4 | — |
| 需求符合 | 完成和确认进度 | 通过 | 实测 5/5、0/5，确认一段后 5/5、1/5。`C/ProgressBoard.razor:5-15` | — |
| 需求符合 | 保存后重新进入 | 通过 | Ctrl+S 后重登看到了保存的第 2 段，`C/TranslationEditor.razor:281-288` | — |
| 规范符合 | 视觉值、字号与字体 | 不通过 | B7。UI、等宽栈顺序符合 `S/Theme/MyTranslatorTheme.cs:12-30` | 阻断 |
| 规范符合 | 语义色映射 | 通过 | `C/ReviewPanel.razor:43-49`，`C/RuleViolationBadge.razor:11`，`C/TmComparisonPanel.razor:33-45`。对比度另见 B6 | — |
| 规范符合 | 断点与组件复用 | 通过 | `C/TranslationEditor.razor:42-58`，`C/EditorSplitArea.razor:17-38`。1280 双栏、1024 下叠；紧凑可见性见 S7 | — |
| 规范符合 | 通用组件和 RCL 领域组件 | 通过 | `W/Pages/TaskDetail.razor:110-179`，`C/ConfirmDialog.razor:4-19`，ADR-0001 | — |
| 规范符合 | 可见文案集中管理 | 不通过 | B5。静态壳边界另列，`W/wwwroot/index.html:32-34` | 阻断 |
| 交互与状态 | 反馈分级及空、加载、失败 | 不通过 | 看板空态和骨架存在 `C/TaskDashboard.razor:49-76`。错误路径见 B5、S4、G2 | 阻断 |
| 交互与状态 | 危险操作确认与离开保护 | 不通过 | 清空和撤销有红色确认按钮 `C/ConfirmDialog.razor:14-19`，主动退出见 B1 | 阻断 |
| 交互与状态 | 切换即存、脏标记、确认流转 | 不通过 | 切换即存和 ● 实测有效；非法语言仍能确认见 B2 | 阻断 |
| 交互与状态 | ↑↓、F2、?、Esc、保存与确认 | 不通过 | 列表 ↓、帮助、F2 聚焦面板、Esc 关闭通过。Ctrl+Enter 连按失败见 B3；↑ 同路径代码核对 `C/TranslationEditor.razor:350-373` | 阻断 |
| 工程质量 | 双主题可读性 | 不通过 | B6、G3 | 阻断 |
| 工程质量 | 长列表虚拟化与重复渲染 | 部分通过 | `C/SegmentList.razor:5`、`C/TermsPanel.razor:92` 有虚拟化，看板见 N1。未做性能剖析 | 建议 |
| 工程质量 | CSS 隔离与动态样式 | 通过 | 列表和详情有独立样式，分栏比例为动态变量 `C/EditorSplitArea.razor:6,41-42` | — |
| 工程质量 | MudBlazor 版本 | 通过 | `W/MyTranslator.Web.csproj:18`，`S/MyTranslator.Shared.csproj:27` 均 9.8.0，MAUI 尚未实现 | — |
| 工程质量 | 死代码和旧实现 | 未验证 | 未做全仓可达性分析。`C/TmComparisonPanel.razor:126-150` 的脏态分支在该入口未接入，见 S3 | — |

### 可访问性十项

| 维度 | 条目 | 结果 | 证据 | 严重度 |
|---|---|---|---|---|
| 可访问性 | 1 键盘路径、顺序、Esc | 不通过 | B3、S2，`C/TranslationEditor.razor:350-388` | 阻断 |
| 可访问性 | 2 焦点可见 | 不通过 | 原文和分割条有样式 `C/SegmentEditorPanel.razor.css:90-92`，连续保存后焦点消失，B3 | 阻断 |
| 可访问性 | 3 状态有颜色、图标、文字 | 部分通过 | 任务及审核徽标符合 `C/TaskStatusBadge.razor:4-23`；当前编辑行缺少独立文字或语义，S2 | 严重 |
| 可访问性 | 4 两种主题对比度 | 不通过 | B6。计算取浏览器中启用按钮的前景及实色底，按相对亮度比计算。亮色保存为 5.17∶1 | 阻断 |
| 可访问性 | 5 表单有可见标签 | 通过 | 抽查语言、网址、术语及译文组。`W/Pages/TaskImport.razor:27-35`、`C/SegmentEditorPanel.razor:51-68` | — |
| 可访问性 | 6 图标按钮有可访问名称 | 部分通过 | 编辑器和导航有标签 `C/TranslationEditor.razor:25-33`；登录显隐图标未显式传中文名称 `W/Pages/Login.razor:26-28`，最终读屏名称未验证 | — |
| 可访问性 | 7 进度和通知播报 | 部分通过 | `C/ProgressBoard.razor:5`、`C/TranslationActivityPanel.razor:5` 有 polite 区域。Snackbar 实际朗读及重复播报未验证 | — |
| 可访问性 | 8 24px 点击目标 | 不通过 | 确认并下一段 114×28px，分割条见 G4 | 一般 |
| 可访问性 | 9 弹窗焦点约束与归还 | 通过 | 清空弹窗按 5 次 Tab 后焦点仍在框内，Esc 回到清空按钮。`C/TranslationEditor.razor:318-334` | — |
| 可访问性 | 10 不依赖悬停获取关键信息 | 通过 | 标记可聚焦且有描述，违规文字常显。`C/SegmentMarkupViewer.razor:13-21`，`C/RuleViolationBadge.razor:8-18` | — |

## 规范缺陷与适用范围

1. 《设计规范》§2.2 把绿色、红色限制在分段确认和违规等语义，《交互规范》§4 又规定任务完成用绿、失败用红。建议分别列任务、分段、系统反馈三组。此次按各自条款检查，未将任务绿色本身算错。
2. 《设计规范》§4.1 的 1280、1600 两端区间重叠。建议写明 1024–1279、1280–1599、1600 及以上。《翻译编辑器基础接口约定》末尾仍称固定双栏，现有 `C/EditorSplitArea.razor:6-13` 已支持拖拽，建议更新历史说明。
3. 《组件规范》§2 点名 Mud 虚拟列表，《审查标准》维度五检查虚拟化能力。术语列表使用框架 `Virtualize`，需明确允许的组件范围。此次仅判定已虚拟化，未替项目批准技术例外。
4. 《组件规范》§3 要求红字确认，实际为红底白字。`W/wwwroot/index.html:32-34` 将启动壳声明为本地化例外，《组件规范》§5 未写此例外。建议分别明确危险按钮的前景要求、启动前静态文案边界。未修改任何规范。
5. 《交互规范》§2 要求左只读、右编辑。方案沿用此结构。如将来改成表格行内直接编辑，须先按 frontend-coding 逐点确认规范变动。审核意见按现行契约只读，个人处理状态需独立设计。

## 验证边界

- 2026-12-16，Windows、Edge 无头模式、开发构建、本地 SQLite、独立会话。复用本机 .NET 10.0.301、NuGet 缓存、现有 Playwright 与 Edge，未下载依赖。`dotnet build MyTranslator.slnx --no-restore` 为 0 警告、0 错误。本轮未重跑全量单元测试。
- Web 请求转到独立本机 API，真实 Worker 连接本机模拟的 OpenAI 兼容服务，未发送用户文档或调用付费模型。浏览器覆盖 1024×700、1280×800、1440×900、1920×1080。截图来自不同测试阶段，进度有所不同。
- 未做真人访谈、屏幕阅读器实听、真实模型质量比较、生产发布、并发压力、真实外部网页导入成功、完整 EPUB 和 VTT 回归。凭据复制没有操作系统剪贴板验证。所有结论限于上述实测或标明的代码证据。

## 从译员角度归纳

**H1 状态可见、H5 预防错误**　确认与导出要在动作旁显示当前语言、未确认数量和检查覆盖情况。见 B2、S5、S6。

**H2 贴近日常用语、H9 帮助恢复**　反馈要说清哪一栏怎么改。见 B5、S4、N3。

**H3 用户控制、H4 一致性**　离开、退出、取消选择都有可预测的结果。见 B1、B4、S1。

**H6 减少记忆、H7 操作效率、H8 视觉层次**　当前分段、输入焦点和下一处问题始终在工作区。见 B3、S2、S7、S8。

**H10 就地帮助**　保留问号快捷键帮助，把自动识别对术语的影响放到开始按钮附近。见 S1、G2。

## 优先行动

1. 先保护译文与翻译记忆库，修完 B1–B7，再复查阻断项。
2. 把任务页首屏留给当前分段，支持连续确认、续校和按问题跳转。
3. 导出前展示尚待核对的内容，允许返回修订，也允许保留未确认状态下载。
