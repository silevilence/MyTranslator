namespace MyTranslator.Contracts;

public sealed record SpiderPreview(string ServiceUrl, string RemoteId, string Name, string SourceLanguage,
    string TargetLanguage, int Total, int Completed, int Failed, Guid? LocalTaskId);

public sealed record SpiderTerm(string Id, string SourceTerm, string? TargetTerm, string Status, string Version, bool Imported);

public sealed record SpiderChange(Guid SegmentId, int Version, string Chapter, string ChapterId, int ParagraphIndex,
    int Order, string TranslatedText, string Status, string? RemoteText, string? RemoteVersion);
public sealed record SpiderResult(Guid SegmentId, int Order, string Status);
public sealed record SpiderPending(Guid RequestId, int Count);
public sealed record SpiderChanges(int ExtractionRevision, SpiderChange[] Items, SpiderResult[] Results, SpiderPending? Pending);
public sealed record SpiderRetry(int ExtractionRevision, Guid RequestId);
public sealed record SpiderResolution(int ExtractionRevision, Guid SegmentId, int Version, string RemoteVersion, string Choice);
public sealed record SpiderSelection(Guid SegmentId, int Version);
public sealed record SpiderSubmit(int ExtractionRevision, SpiderSelection[] Items);

public sealed record SpiderField(string Name, string Source, string? Translation);
public sealed record SpiderTitle(string Kind, string Key, string Version, SpiderField[] Fields);
public sealed record SpiderTitleUpdate(string Kind, string Key, string Version, string[] Translations);
