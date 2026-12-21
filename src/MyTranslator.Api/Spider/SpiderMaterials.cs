using System.Text.Json;
using MyTranslator.Api.Data;

namespace MyTranslator.Api.Spider;

internal sealed record RemoteMaterials(RemoteChapter[] Chapters, RemoteVolume[] Volumes, RemoteMetadata Metadata);
internal sealed record RemoteVolume(string Source, string? Translation, string Version);
internal sealed record RemoteMetadata(BookFields Source, BookFields Translation, string Version);
internal sealed record BookFields(string? Title, string? Author, string? Description, string[] Tags);

internal sealed record RemoteChapter(string ChapterId, string Title, string? TranslatedTitle, string? VolumeTitle,
    string Version, RemoteParagraph[] Paragraphs);

internal sealed record RemoteParagraph(int ParagraphIndex, string SourceText, string? TranslatedText, string Status, string Version);

// 远端响应不参与本地 ID 分配，所有映射由导入或显式应用修订产生。
internal sealed class BookChapter
{
    public required string ChapterId { get; init; }
    public required string Title { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public List<BookParagraph> Paragraphs { get; init; } = [];
}

internal sealed class BookParagraph
{
    public required RemoteParagraph Remote { get; set; }
    public Guid? SegmentId { get; set; }
    public string? LastTarget { get; set; }
    public string? Issue { get; set; }
    public RemoteParagraph? Observed { get; set; }
}

internal sealed partial class BookState
{
    public List<BookChapter> Chapters { get; init; } = [];

    public static BookState Read(SpiderBinding binding) =>
        JsonSerializer.Deserialize<BookState>(binding.StateJson)!;

    public void Store(SpiderBinding binding) => binding.StateJson = JsonSerializer.Serialize(this);
}
