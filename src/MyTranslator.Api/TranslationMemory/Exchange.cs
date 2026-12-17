using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.Terms;
using MyTranslator.Api.Translation;

namespace MyTranslator.Api.TranslationMemory;

internal static class Exchange
{
    internal sealed record Request(string SourceLanguage, string TargetLanguage, Guid? GlossaryId, string? Content, bool Apply = false);
    private sealed record Row(string Source, string Target, string Status);
    private const string Markup = "x-mytranslator-markup";
    private static readonly XName Lang = XNamespace.Xml + "lang";

    internal static async Task<IResult> RunAsync(Request input, AppDbContext db, TranslationMemoryService memory, CancellationToken ct)
    {
        if (!Bcp47LanguageTag.TryNormalize(input.SourceLanguage ?? "", out var from) ||
            !Bcp47LanguageTag.TryNormalize(input.TargetLanguage ?? "", out var to) || from == to)
            return Invalid();
        try
        {
            await using var transaction = input.Apply ? await db.Database.BeginTransactionAsync(ct) : null;
            if (input.GlossaryId is Guid id)
            {
                await GlossaryService.RequireAsync(db, id, ct);
                var terms = await db.Terms.AsNoTracking().Where(t => t.GlossaryId == id && t.SourceLanguage == from && t.TargetLanguage == to).ToListAsync(ct);
                if (input.Content is null)
                    return Results.Ok(new { content = JsonSerializer.Serialize(terms.Select(t => new
                        { t.SourceLanguage, t.TargetLanguage, t.SourceTerm, t.TargetTerm, t.Notes, t.CaseSensitive }), JsonSerializerOptions.Web) });
                var rows = ReadTerms(input.Content, id, from, to, terms, db);
                if (input.Apply) await db.SaveChangesAsync(ct);
                return await FinishAsync(rows);
            }

            var entries = await db.TranslationMemoryEntries.AsNoTracking()
                .Where(t => t.SourceLanguage == from && t.TargetLanguage == to).ToListAsync(ct);
            if (input.Content is null) return Results.Ok(new { content = Export(entries, from, to) });
            var batch = new List<CreateTranslationMemoryEntryRequest>();
            var result = ReadMemory(input.Content, from, to, entries, batch);
            if (input.Apply && batch.Count > 0) await memory.CreateAsync(batch, ct);
            return await FinishAsync(result);

            async Task<IResult> FinishAsync(List<Row> rows)
            {
                if (transaction is not null) await transaction.CommitAsync(ct);
                var ready = rows.Count(r => r.Status == "ready");
                return Results.Ok(new { items = rows, created = input.Apply ? ready : 0, skipped = rows.Count - ready });
            }
        }
        catch (Exception e) when (e is XmlException or JsonException or TermRequestException or ArgumentException) { return Invalid(); }
    }

    private static IResult Invalid() => Results.Problem(statusCode: 400, extensions: new Dictionary<string, object?> { ["code"] = "invalid_exchange" });

    private static List<Row> ReadTerms(string content, Guid id, string from, string to, List<Term> terms, AppDbContext db)
    {
        var known = terms.ToDictionary(t => t.SourceTermKey);
        var rows = new List<Row>();
        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            try
            {
                var request = TermEndpoints.ParseCreate(item);
                var term = TermService.NewTerm(request, id);
                string status;
                if (term.SourceLanguage != from || term.TargetLanguage != to) status = "language";
                else if (known.TryGetValue(term.SourceTermKey, out var old))
                    status = (old.TargetTerm, old.CaseSensitive, old.Notes) == (term.TargetTerm, term.CaseSensitive, term.Notes) ? "duplicate" : "conflict";
                else
                {
                    known.Add(term.SourceTermKey, term);
                    db.Terms.Add(term);
                    status = "ready";
                }
                rows.Add(new(term.SourceTerm, term.TargetTerm, status));
            }
            catch (TermRequestException) { rows.Add(new("", "", "invalid")); }
        }
        return rows;
    }

    private static List<Row> ReadMemory(string content, string from, string to, List<TranslationMemoryEntry> entries,
        List<CreateTranslationMemoryEntryRequest> batch)
    {
        using var reader = XmlReader.Create(new StringReader(content), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        var body = xml.Element("tmx")?.Element("body") ?? throw new XmlException();
        var rows = new List<Row>();
        var keys = entries.Select(e => e.ContentKey).ToHashSet();
        var sources = entries.Select(e => e.SourceText).ToHashSet();
        foreach (var unit in body.Elements("tu"))
        {
            var variants = unit.Elements("tuv").ToArray();
            XElement? Variant(string language) => variants.FirstOrDefault(v => string.Equals((string?)v.Attribute(Lang), language, StringComparison.OrdinalIgnoreCase));
            var source = Variant(from)?.Element("seg");
            var target = Variant(to)?.Element("seg");
            var sourceText = source?.Value ?? "";
            var targetText = target?.Value ?? "";
            var status = "invalid";
            if (source is null || target is null) status = "language";
            else if (variants.Length == 2 && !source.HasElements && !target.HasElements && variants.All(v => v.Elements("seg").Count() == 1))
            {
                try
                {
                    var markupTable = JsonSerializer.Deserialize<JsonElement>(unit.Elements("prop").FirstOrDefault(p => (string?)p.Attribute("type") == Markup)?.Value ?? "[]");
                    var request = TranslationMemoryEndpoints.ParseEntry(JsonSerializer.SerializeToElement(new
                        { sourceText, targetText, sourceLanguage = from, targetLanguage = to, markupTable }));
                    var key = TranslationMemoryService.Prepare(request).ContentKey;
                    if (keys.Contains(key)) status = "duplicate";
                    else if (!sources.Add(request.SourceText)) status = "conflict";
                    else
                    {
                        keys.Add(key);
                        batch.Add(request);
                        status = "ready";
                    }
                }
                catch (Exception e) when (e is JsonException or TranslationMemoryRequestException) { status = "invalid"; }
            }
            rows.Add(new(sourceText, targetText, status));
        }
        return rows;
    }

    private static string Export(IEnumerable<TranslationMemoryEntry> entries, string from, string to)
    {
        var header = new XElement("header", new XAttribute("creationtool", "MyTranslator"), new XAttribute("creationtoolversion", "1"),
            new XAttribute("segtype", "paragraph"), new XAttribute("o-tmf", "MyTranslator"), new XAttribute("adminlang", "zh"),
            new XAttribute("srclang", from), new XAttribute("datatype", "plaintext"));
        return new XElement("tmx", new XAttribute("version", "1.4"), header,
            new XElement("body", entries.Select(e => new XElement("tu",
                new XElement("prop", new XAttribute("type", Markup), e.MarkupTableJson),
                new XElement("tuv", new XAttribute(Lang, from), new XElement("seg", e.SourceText)),
                new XElement("tuv", new XAttribute(Lang, to), new XElement("seg", e.TargetText)))))).ToString();
    }
}
