namespace MyTranslator.Contracts;

public sealed record SpiderPreview(string ServiceUrl, string RemoteId, string Name, string SourceLanguage,
    string TargetLanguage, int Total, int Completed, int Failed, Guid? LocalTaskId);

public sealed record SpiderTerm(string Id, string SourceTerm, string? TargetTerm, string Status, string Version, bool Imported);
