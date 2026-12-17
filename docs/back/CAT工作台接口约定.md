# CAT 工作台接口约定

所有入口沿用 Bearer、ProblemDetails 和原有错误码。任务写入沿用 TaskOperationLock、活动运行互斥与事务。范围限当前任务和提取修订。下述增量优先于原接口中相同字段的说明。

## 搜索与定位

GET /api/tasks 新增 name（文件名或网址包含）、pending（有待确认译文）、recent（按最近活动降序，再按任务 ID 降序）。游标绑定全部筛选及排序。列表项增加 lastActivityAt，旧任务回退创建时间，编辑与运行更新该时间。

POST /api/tasks/{id}/locate 为只读单处定位。正文 extractionRevision 必填，order 为基准段序号，direction 为 -1/0/1，0 取不早于基准的第一项，前后查找可循环。source、target、file、status（pending/translated/confirmed/unconfirmed）、severity（high/medium/low）、issue（failed/rule/term）取交集。术语要求明确的 sourceLanguage、targetLanguage。返回 matchCount、position、order、extractionRevision、totalCount 和按原顺序的 items（命中及前后各 10 段上下文，分段结构同 segments）。零结果 order 为空。无分页状态，每次在当前修订重新定位，条件改变从头查。失效修订 409 extraction_revision_changed，无效筛选 400 invalid_search，语言无效 400 invalid_language_tag。

## 审核版本和历史

GET /api/tasks/{id}/segments/{segmentId}/history?extractionRevision=1 返回 version、targetText、quantityDiffers（当前保存译文有数量差异时为 true）、edits（version、targetText、action）与按运行时间倒序的 reviews（runId、version、targetText、state、comments）。state 取 processing、failed、unknown、modified、current，空数组表示未审核，成功且 comments 为空表示无意见。旧数据不推算版本。重审保存独立意见快照。分段 reviewComments 仍只读，原顺序与字段保留，新增 decision 可空。
PUT 同前缀 /decision 接受 extractionRevision、version、runId、position（意见从零计）、decision（handled、keep、null 撤回）。只记录当前版针对该意见的个人选择，成功返回最新分段，不改译文、意见和确认状态。版本或意见替换返回 409 segment_version_conflict，非法值 400 invalid_decision。重审与重提取不继承选择。

## 数量人工核对

定位 issue=quantity 使用独立确定性检查。排除注册标记，比较规范化数字、币种、百分比及常用公制单位，差异仅为人工核对项，既不加入硬性违规也不阻断保存、翻译和导出。不推算汇率或不明确的换算。数量核对不调用 AI。

## 全任务核对

POST /api/tasks/{id}/checks 接受 extractionRevision 和可选明确语言对。一次数据库快照内复用规则、术语、数量和 TM 匹配。返回 extractionRevision、checkedAt、totalCount、affectedSegments（去重段数）、itemCount、counts（按类别）、coverage（各类 status 和 checkedSegments）、items（order、version、kind）。类别为 missing、rule、quantity、term、tm、high、medium、low、failed。缺译单列，不重复算作规则。处理过的意见移出待办。coverage 状态 completed、not_run、partial、processing、failed、stale、unknown，缺少语言不检查术语及 TM。任一接口故障显示失败，不以零替代。统计对应调用瞬间，保存、重审、重新提取后需重读。

## 记忆库短语

GET /api/tm/entries 增加可选 phrase=true。此时 query 对源文及译文做保留大小写的子串查找，按原无检索词顺序分页，不返回相似度。游标同时绑定模式和短语。省略 phrase 时保持原模糊查询规则。录入、删除与逐字对比沿用 TM 接口约定。

## 术语与重复句

POST /api/tasks/{id}/segments/{segmentId}/references 接受 extractionRevision、version 与可选明确语言对。返回 glossaryId、hits（sourceTerm、targetTerm、count、aligned）、repeats（同原文的 id、version、order、sourceFileName、before、after、targetText、compatible、confirmed）。仅在语言明确时返回术语。POST /api/tasks/{id}/synchronize 接受 extractionRevision、source（含 segmentId、version）和 items（1 到 200 个相同形状）。仅可用已保存非空译文，同原文、同标记表且未确认的目标逐段复核版本和格式，原子保存为 translated，保留历史。跳过的例外不写入。不兼容或重复 ID 返回 400 invalid_segment_batch。

## 资料交换

POST /api/exchange。sourceLanguage、targetLanguage 为明确且不同的语言。glossaryId 为空选择翻译记忆库，否则指定一本术语表。省略 content 导出所选语言对，返回 content 字符串。传入 content 先预览，显式 apply=true 才在事务中重新核对并新增。响应 items 每行 source、target、status（ready 可导入，duplicate、conflict、language、invalid 分别跳过重复、同源异译或属性冲突、语言不符、格式或标记不兼容），created 和 skipped 为新增及跳过数。不覆盖已有条目。格式无效返回 400 invalid_exchange。

UTF-8 TMX 1.4 支持每个 tu 两种 xml:lang 的纯文本 seg，标记表由 prop type="x-mytranslator-markup" 携带，内联元素跳过。术语使用 UTF-8 JSON 数组，字段与创建术语一致，导入目标由请求指定。界面单文件上限 4 MiB。

## 格式辅助与可选位置

新提取的字幕分段增加只读 subtitleStartMs、subtitleEndMs（毫秒，其他格式及旧记录可空），不参与重建。界面以非空白 Unicode 标量数（排除受保护引用）除以秒数，仅在超过 15 字/秒时提醒，不阻止导出。双语通读为分段内容预览，不执行原始标记或脚本。

GET /api/tasks/{id}/position?extractionRevision=1 返回 version 及 position（无记录或来自旧修订时为 null）。PUT 同路径提交 extractionRevision、order、sourceLanguage、targetLanguage 和上次读取的 version，写入后 version 加一。任务内共享，手动读写，语言必须明确。不传草稿。修订变化和活动运行沿用 409，位置并发变化返回 409 position_changed，段不存在返回 404 segment_not_found。
