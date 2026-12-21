using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class SpiderService
{
    private sealed record TitleReceipt(string Status);

    public async Task<SpiderTitle[]> TitlesAsync(Guid taskId, CancellationToken ct) =>
        Titles(await MaterialsAsync(await BindingAsync(taskId, ct), ct));

    private static SpiderTitle[] Titles(RemoteMaterials book)
    {
        if (book.Metadata is not { Source.Tags: not null, Translation.Tags: not null }
            || book.Volumes.Any(v => v is null || string.IsNullOrWhiteSpace(v.Source)))
            throw new SpiderException("spider_invalid_response", 502);

        var rows = new List<SpiderTitle>();
        var source = book.Metadata.Source;
        var translated = book.Metadata.Translation;
        var fields = new List<SpiderField>();
        void AddField(string key, string? value, string? target)
        {
            if (!string.IsNullOrWhiteSpace(value)) fields.Add(new(key, value, target));
        }
        AddField("title", source.Title, translated.Title);
        AddField("author", source.Author, translated.Author);
        AddField("description", source.Description, translated.Description);
        for (var i = 0; i < source.Tags.Length; i++)
            fields.Add(new("tag", source.Tags[i], translated.Tags.ElementAtOrDefault(i)));
        if (fields.Count > 0) rows.Add(new("metadata", "metadata", book.Metadata.Version, fields.ToArray()));

        foreach (var volume in book.Volumes.DistinctBy(v => v.Source))
            rows.Add(new("volume", volume.Source, volume.Version, [new("volume", volume.Source, volume.Translation)]));
        foreach (var chapter in book.Chapters)
            rows.Add(new("chapter", chapter.ChapterId, chapter.Version, [new("chapter", chapter.Title, chapter.TranslatedTitle)]));
        return rows.ToArray();
    }

    public async Task<SpiderTitle> SubmitTitleAsync(Guid taskId, SpiderTitleUpdate request, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        async Task<SpiderTitle> ReadAsync() =>
            Titles(await MaterialsAsync(binding, ct, request.Kind == "chapter" ? request.Key : null))
                .SingleOrDefault(t => t.Kind == request.Kind && t.Key == request.Key)
            ?? throw new SpiderException("spider_not_found", 404);
        var current = await ReadAsync();
        if (string.IsNullOrWhiteSpace(request.Version) || current.Version != request.Version)
            throw new SpiderException("spider_conflict", 409);
        if (request.Translations is null || request.Translations.Length != current.Fields.Length
            || request.Translations.Any(string.IsNullOrWhiteSpace))
            throw new SpiderException("spider_invalid_data");
        var values = request.Translations.Select(s => s.Trim()).ToArray();
        object update = current.Kind switch
        {
            "volume" => new { current.Kind, current.Version, source = current.Key, translation = values[0] },
            "chapter" => new { current.Kind, current.Version, chapterId = current.Key, translation = values[0] },
            _ => new { current.Kind, current.Version, translation = MetadataUpdate(current.Fields, values) }
        };
        var receipt = await client.RequestAsync<TitleReceipt>(binding, "/titles", ct, update, HttpMethod.Put);
        if (receipt.Status != "saved") throw new SpiderException("spider_invalid_response", 502);
        var saved = await ReadAsync();
        if (!saved.Fields.Select(f => f.Translation).SequenceEqual(values))
            throw new SpiderException("spider_conflict", 409);
        return saved;
    }

    private static Dictionary<string, object> MetadataUpdate(SpiderField[] fields, string[] values)
    {
        var translation = new Dictionary<string, object>();
        var tags = new List<string>();
        for (var i = 0; i < fields.Length; i++)
        {
            if (fields[i].Name == "tag") tags.Add(values[i]);
            else translation[fields[i].Name] = values[i];
        }
        translation["tags"] = tags;
        return translation;
    }
}
