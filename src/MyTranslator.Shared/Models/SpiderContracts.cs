namespace MyTranslator.Contracts;

public sealed record SpiderPreview(string ServiceUrl, string RemoteId, string Name, string SourceLanguage,
    string TargetLanguage, int Total, int Completed, int Failed, Guid? LocalTaskId);

public sealed record SpiderTerm(string Id, string SourceTerm, string? TargetTerm, string Status, string Version, bool Imported);

public sealed record SpiderChange(Guid SegmentId, int Version, string Chapter, string ChapterId, int ParagraphIndex,
    int Order, string TranslatedText, string Status);
public sealed record SpiderResult(Guid SegmentId, int Order, string Status);
public sealed record SpiderChanges(int ExtractionRevision, SpiderChange[] Items, SpiderResult[] Results);
public sealed record SpiderSelection(Guid SegmentId, int Version);
public sealed record SpiderSubmit(int ExtractionRevision, SpiderSelection[] Items);
