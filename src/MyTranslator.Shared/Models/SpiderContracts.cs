namespace MyTranslator.Contracts;

public sealed record SpiderPage<T>(T[] Items, string? NextCursor);

public sealed record SpiderPreview(string ServiceUrl, string RemoteId, string Name, string SourceLanguage,
    string TargetLanguage, int Total, int Completed, int Failed, Guid? LocalTaskId);

public sealed record SpiderTerm(string Id, string SourceTerm, string? TargetTerm, string Status, string Version, bool Imported);
public sealed record SpiderTermUpdate(string TermId, string Version, string TargetTerm);
public sealed record SpiderTermBatch(SpiderTermUpdate[] Items);
public sealed record SpiderTermResult(string TermId, string Status);
public sealed record SpiderTermResponse(SpiderTerm[] Terms, SpiderTermResult[] Results);
public sealed record SpiderTermCheck(int ExtractionRevision, Guid SegmentId, int Version, string? Draft);
public sealed record SpiderMatch(string TermId, string SourceTerm, string? TargetTerm, string Result);
public sealed record SpiderMatches(SpiderMatch[] Matches);

public sealed record SpiderChange(Guid SegmentId, int Version, string Chapter, string ChapterId, int ChapterOrder, int ParagraphIndex,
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

public sealed record SpiderCompletion(DateTimeOffset CheckedAt, int LocalCompleted, int LocalTotal, int Unsynced,
    int PendingReceipt, bool Complete, string[] Issues);

public sealed record SpiderReview(Guid? LocalId, string? RemoteId, string ChapterId, string Chapter, int[] ParagraphIndices,
    string Severity, string Suggestion, string? ReplacementText, string Resolution, string? ResolutionNote,
    string? LocalDecision, bool Stale);
public sealed record PublishReview(int ExtractionRevision, Guid LocalId);
public sealed record ResolveReview(int ExtractionRevision, string RemoteId, string Previous, string? PreviousNote,
    string Resolution, string? Note);

public sealed record SpiderChapterChange(string ChapterId, string Title, int? OldOrder, int? NewOrder,
    bool Changed, int ParagraphCount);
public sealed record SpiderParagraphChange(string ChapterId, string Chapter, int? OldIndex, int? NewIndex, string SourceText,
    string? TranslatedText, bool Confirmed);
public sealed record SpiderArchivedText(int ExtractionRevision, string ChapterId, string Chapter, int ParagraphIndex,
    string SourceText, string TranslatedText, bool Confirmed);
public sealed record SpiderSourcePreview(int ExtractionRevision, string Version, SpiderChapterChange[] Chapters, bool Reordered,
    SpiderParagraphChange[] Paragraphs);
public sealed record SpiderSourceUpdate(int ExtractionRevision, string Version, string Mode, string[] ChapterIds);
