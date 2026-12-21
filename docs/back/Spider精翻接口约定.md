# Spider 精翻接口约定

本增量扩展任务导入与工作台。外部任务来源为 Spider 精翻「外部执行」任务。书库采集、创建外部任务、生成令牌、整书导出在 Spider 完成。MyTranslator 后端直接访问 MCP 工具使用的外部 HTTP 接口，路径前缀为 `/api/refined-translations/tasks`，不用管理网页 API。所有 MyTranslator 入口仍要求本地 Bearer Token。

## 配置与连接

1. 已有 Spider 后端启动前设置 `REFINED_EXTERNAL_PORT=3001`，同机部署沿用默认回环地址。新建外部执行任务并生成该任务的令牌。在「新建任务 → Spider 精翻」填写 `http://127.0.0.1:3001` 和令牌。
2. Docker 中两个服务加入同一私有网络。Spider 容器设置 `REFINED_EXTERNAL_HOST=0.0.0.0`、`REFINED_EXTERNAL_PORT=3001`，只在私网提供此端口。若服务名为 spider，给 MyTranslator 的 api 容器设置 `Spider__AllowedOrigins__0=http://spider:3001`，在导入页填同一地址。回环地址指向 api 容器自身。跨主机请为外部端口提供 HTTPS 反向代理，管理端口保持私有。
3. 默认允许本机回环源，其他来源须在后端 `Spider:AllowedOrigins` 中逐项指定协议、主机和端口。地址只接受 HTTP(S) 根地址，禁止重定向。外部请求仅发送对应的任务令牌。令牌只在导入和更换时通过请求体提交，服务端用 ASP.NET Core Data Protection 保护后存库，不进入响应、日志、模型请求或浏览器持久存储。容器重建需要保留密钥目录或重新输入任务令牌。
4. `POST /api/spider/preview` 传 `{serviceUrl,token}`，按令牌列出唯一的 external 任务。返回 `{serviceUrl,remoteId,name,sourceLanguage,targetLanguage,total,completed,failed,localTaskId}`。未导入时 localTaskId 为空。只读预览不保存令牌。
5. `POST /api/tasks/{id}/spider/credentials` 传 `{token}`。用原绑定的服务重新预览，比对原任务 ID，一致才替换受保护的令牌并返回预览。不能通过此操作更换来源或远端任务。令牌失效不影响本地编辑。一个服务的一个任务只导入一次。

## 同步边界

`GET /terms`、`GET /titles`、`GET /reviews`、`GET /archive` 的列表统一返回 `{items,nextCursor}`。可传 `limit`（1–200，默认 100）和不透明的 `cursor`，末页 nextCursor 为空。游标绑定任务、资源、筛选与该批列表快照，跨列表使用或内容变化须从首页重读。无效页长返回 400 `invalid_pagination`，无效游标返回 400 `invalid_cursor`。正文回执、变更预览和交付检查是完整的单次核对结果。

### 导入正文

`POST /api/tasks/imports/spider` 传 `{serviceUrl,token,remoteId}`，再次比对授权任务，拉取完整材料并原子保存，返回标准任务摘要。服务与远端 ID 已存在时返回 409 `spider_already_imported`，可从预览打开已有任务。语言对按 AI 翻译契约规范化，摘要增量字段 `sourceLanguage` 与 `targetLanguage` 作为该任务初始语言。已有有效本地偏好优先。

摘要 `source.kind=spider`，本地正文格式为 markdown，提供正文 Markdown 快照下载。章节标题作为受保护的章分隔，章归属沿用分段 chapter 字段。每个可译段落为一个分段，换行、表格分隔和内联标记按 ADR-0002 提取，回写时还原。skipped 段、纯结构块按受保护块保存，不进入进度分母。原有译文为 translated，结构不匹配时保留原译供人工核对，回写前仍须满足占位符校验。无可译段或材料定位重复返回 422 `spider_invalid_data`。

### 任务术语

导入时读取全部术语，创建并绑定独立术语表。只有 confirmed 且已有译名的词条按原任务语言对进入本地术语表。按术语契约规范化后有重名或超过 500 字符的条目保留在外部清单并标为未带入，避免擅自选择译法。原有本地术语表和已有译文不变。AI 翻译、审核、规则、TM、人工保存与确认使用普通工作台契约。

`GET /api/tasks/{id}/spider/terms` 分页返回已读取的任务词条，`items` 中每项含 `id,sourceTerm,targetTerm,status,version,imported`。status 为 confirmed、pending 或 excluded。confirmed 且无译名为缺译名。imported 说明该词条是否曾带入本地表，后续手工编辑独立生效。

### 正文回写

以下相对路径均以 `/api/tasks/{id}/spider` 为前缀。

- `GET /changes` 只读本地状态，返回 `{extractionRevision,items,results,pending}`。items 为已保存、非空且与最后同步译文不同或冲突待核对的分段，含 segmentId、version、chapter、chapterId、chapterOrder（本地章节次序，从 1 开始）、paragraphIndex、order、translatedText（还原后的 Markdown）、status。status 为 ready 或最近的逐项结果，跳过段和未保存草稿不会提交。
- `POST /segments` 传 `{extractionRevision,items:[{segmentId,version}]}`，每批 1–100 个不同分段。服务端从任务映射取得原文位置与远端版本，重新校验本地版本、占位符并还原标记，按批生成 requestId。返回更新的 changes，results 按输入顺序报告 segmentId、order、status（saved、conflict、missing 或 invalid）。仅逐段回读原文和译文相符后更新同步记录。回写不改变确认状态，不等同于整书交付。

### 回执恢复与冲突

- changes 增加可空 pending，包含 requestId、count。发送前在本地保存原批次，结果不明时 `POST /retry` 传 `{extractionRevision,requestId}`，按原请求编号、原顺序和原内容重发。新的本地修改仍列为待回写。待恢复时禁止新批次和修订，返回 409 `spider_receipt_pending`。已过期的批次返回 409 `spider_conflict`。
- 对冲突项保留远端译文 remoteText、版本 remoteVersion。原文或跳过状态变化标为 source_changed，定位丢失为 missing，两者须先处理原文变更。版本冲突可调用 `POST /resolve` 传 `{extractionRevision,segmentId,version,remoteVersion,choice}`，返回最新 changes。服务端重新读远端版本，发生二次变化只更新对照信息。选 remote 用最新远端译文替换本地并记录历史，译文改变后需要重新确认。选 local 只更新同步基准，须另行回写。解决时不自动触发 AI、TM 或新一轮回写。

### 作品信息与卷章标题

- `GET /titles` 读取 Spider 最新材料，按作品、卷、章节分页返回，`items` 中每项为 `{kind,key,version,fields:[{name,source,translation}]}`。kind 为 metadata、volume、chapter。作品 key 固定为 metadata，按 title、author、description、原序 tag 展示非空来源。卷用原卷名去重和定位，章用远端 chapterId 定位。
- `POST /titles` 接受 `{kind,key,version,translations:[...]}`，按 fields 原顺序提供非空译文，标签逐项对应。先按 key、version 核对材料，再携带同一版本提交给 Spider。成功回读该项最新值。过期返回 409 `spider_conflict`，保留对照和草稿，由用户重新核对。正文及本地确认不变。

### 补译术语与段落预检

- `GET /terms?live=true` 查 Spider 实时清单，缺省查本地快照。已确认且无译名的词条允许补译。`POST /term-translations` 传 `{items:[{termId,version,targetTerm}]}`，每批 1–100 条。逐项核对当前状态和版本，返回 `{terms,results:[{termId,status}]}`，status 为 saved、missing、conflict 或 invalid。只补译名，保留 Spider 词条状态。成功项可加入本任务独占且仍在使用的原术语表，已存在的本地译法不覆盖。
- `POST /term-check` 传 `{extractionRevision,segmentId,version,draft}`。draft 为当前草稿，省略或 null 时核对 Spider 已保存译文。服务端核对原文位置，调用段落术语检查，返回 `{matches:[{termId,sourceTerm,targetTerm,result}]}`，result 为 found、not_found、missing_translation。不保存草稿、不修改同步记录。

### 交付核对

`GET /completion` 每次调用 Spider 的 completion，返回 `{checkedAt,localCompleted,localTotal,unsynced,pendingReceipt,complete,issues}`。前两项计数按本地进度口径，unsynced 按保存内容与同步基准不同或有未处理冲突的分段去重，pendingReceipt 为待核对批次的段数。complete 和 issues 反映远端检查原值，issues 仅作文本展示。远端完成不代表本地新稿已提交。结果标明检查时间，超过一分钟或发生修改需复查，失败不沿用旧的完成结论。

### 审核意见

- `GET /reviews` 实时读取 Spider 意见并与当前工作台审核意见对照，按远端 ID 合并。每项含 localId、remoteId（未关联一侧为空）、chapterId、chapter、paragraphIndices（空数组表示整章）、severity、suggestion、replacementText、resolution、resolutionNote、localDecision、stale。来源按 localId 和 remoteId 区分。外部处理结果展示在同步面板，独立于工作台的个人处理标记，不篡改 AI 意见快照。
- `POST /reviews` 传 `{extractionRevision,localId}`，仅提交未过期、本地与远端原译文一致的分段意见。把问题和建议合为 suggestion。登记待核对的提交，回执不明先从远端核对章节、段落、严重度和内容，不自动重发。原文修订后仍按提交时的位置核对，已过期的本地意见只关联、不再提交。返回关联后的意见。
- `POST /review-resolution` 传 `{extractionRevision,remoteId,previous,previousNote,resolution,note}`。previous 与 previousNote 为上次看到的处理结果与说明，变化返回 409 `spider_conflict`。resolution 支持 open、accepted、partially_accepted、rejected、resolved、ignored。说明按 Spider 规则去除首尾空白，空白说明记为 null。回读的处理结果或说明与提交值不符时返回 409 `spider_conflict`。Spider 没有提供审核意见的原子版本条件，核对与写入间仍可能发生并发修改。不得修改任何分段译文或确认状态。

旧译发生修改会使本地意见快照过期，已提交的远端意见仍可根据实际修改结果处理。状态为 superseded 的远端意见只能查看。原文多次修订不得自动解除仍未裁决的译文冲突。

### 章节变动

- `GET /source` 返回只读预览 `{extractionRevision,version,chapters,reordered}`。只列有变化的章节，字段为 chapterId、title、oldOrder、newOrder、changed、paragraphCount。顺序从 1 开始，旧顺序为空表示新增，新顺序为空表示移除。changed 表示既有章节的原文、标题、段落位置或跳过状态改变。reordered 表示共有章节相对次序改变。比较依据为章节 ID，重名不合并。
- `POST /source` 传 `{extractionRevision,version,mode:"append",chapterIds}`，仅追加选定的新章，按 Spider 顺序排列共同章节，已从远端移除的章节暂留在末尾。允许仅调整共有章节次序。已存在章节的原文、译文和确认状态不变。服务端重新获取材料核对预览版本，期间本地分段版本、远端材料有变化返回 409 `spider_conflict`。等待回执时返回 409 `spider_receipt_pending`。成功后返回新任务摘要，提取修订递增，旧游标和批次失效。此操作只更新本地任务。

- 预览还含 `paragraphs`，只展开原文有变及移除的旧章。每行含 chapterId、chapter、oldIndex、newIndex、sourceText、translatedText、confirmed。段落序号从 0 开始。两侧均有序号表示保留，仅有旧序号表示不再沿用，仅有新序号表示采用 Spider 的新段。不会把无法对应的两行假定为同一段。
- `POST /source` 以 mode 为 `revise`、chapterIds 为空数组时，同步全部原文变化（含增删章和调序）。旧章内原文及跳过状态相同且能唯一对应的段落保留本地译文和确认状态，更新远端版本。两侧译文同时有变时保留本地内容并标记冲突。对新增、改写和歧义段按新材料导入，旧译和旧审核意见留作核对，旧检查结果不再适用。若应用后没有可译分段则返回 422 `spider_invalid_data`，原任务保持不变。
- `GET /archive` 只查本地旧译，无需 Spider 在线。每项含 extractionRevision、chapterId、chapter、paragraphIndex、sourceText、translatedText、confirmed。受影响章节原有本地审核意见在 `GET /reviews` 标记为 stale，不可再提交。工作台分段历史 action 新增 `source_revision`，表示审核后原文章节有变化。仅按修订后的新序号继续回写，旧版本不得使用。以上操作均不改变 Spider 书库原文。

在 Spider 工作台可按当前分段或多个分段序号补译。使用 [AI 翻译接口](AI 翻译接口约定.md) 的 `segmentOrders`，分段序号从 1 开始，独立于各章内的 Spider 段落序号。原文修订后须重新选段。

### 正文提交限制

- 正文 JSON 按 Spider 的 8 MiB 请求上限预检，超限或收到外部 413 返回 413 `spider_batch_too_large`，允许改选较小批次，不产生待恢复回执。回执未知与明确拒收分开处理。
- Spider 保存时会剔除译文首尾空白。预览保留完整内容，含首尾空白的分段提交返回 422 `spider_outer_whitespace`，请在本地核对后再提交。段内换行、表格、混排代码块须原样还原。未决冲突始终留在对照列表，直到人工处理。

### 并发与错误

- 以服务源、远端任务 ID、章节 ID 和从 0 开始的段落序号定位。Spider 的不透明 version 与本地提取修订、分段版本独立。保存、分段确认、翻译和审核只写本地。回写只包含用户选择的已保存内容，保留未同步项和逐项结果。回执不明时保留发送批次，重启后可原样重试。
- 同步改写、换令牌与应用修订均走 TaskOperationLock，活动翻译或审核返回 409 `task_busy`。本地修改原子保存，网络期间不持有 SQLite 写事务。过期修订返回 409 `extraction_revision_changed`，过期分段版本返回 409 `segment_version_conflict`。
- 错误响应沿用 ProblemDetails 与稳定 code。400 `spider_invalid_url` 地址不合法或未允许，422 `spider_token_invalid` 缺少或失效的任务令牌，403 `spider_forbidden` 令牌不属于指定任务，404 `spider_not_found` 绑定或远端记录不存在，409 `spider_conflict` 外部版本或内容冲突，422 `spider_invalid_data` 材料或参数无效，502 `spider_unavailable` 无法访问外部服务，502 `spider_invalid_response` 外部响应不符合约定。不透传远端响应正文或异常，远端 401 不触发 MyTranslator 登录跳转。
