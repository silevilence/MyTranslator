namespace MyTranslator.Contracts;

public sealed record SpiderPreview(string ServiceUrl, string RemoteId, string Name, string SourceLanguage,
    string TargetLanguage, int Total, int Completed, int Failed, Guid? LocalTaskId);
