# CAT 工作台接口约定

所有入口沿用 Bearer、ProblemDetails 和原有错误码。任务写入沿用 TaskOperationLock、活动运行互斥与事务。范围限当前任务和提取修订。下述增量优先于原接口中相同字段的说明。

## 搜索与定位

GET /api/tasks 新增 name（文件名或网址包含）、pending（有待确认译文）、recent（按最近活动降序，再按任务 ID 降序）。游标绑定全部筛选及排序。列表项增加 lastActivityAt，旧任务回退创建时间，编辑与运行更新该时间。

POST /api/tasks/{id}/locate 为只读单处定位。正文 extractionRevision 必填，order 为基准段序号，direction 为 -1/0/1，0 取不早于基准的第一项，前后查找可循环。source、target、file、status（pending/translated/confirmed/unconfirmed）、severity（high/medium/low）、issue（failed/rule/term）取交集。术语要求明确的 sourceLanguage、targetLanguage。返回 matchCount、position、order、extractionRevision、totalCount 和按原顺序的 items（命中及前后各 10 段上下文，分段结构同 segments）。零结果 order 为空。无分页状态，每次在当前修订重新定位，条件改变从头查。失效修订 409 extraction_revision_changed，无效筛选 400 invalid_search，语言无效 400 invalid_language_tag。
