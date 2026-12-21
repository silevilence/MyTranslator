using MyTranslator.Api.Data;
using MyTranslator.Api.Terms;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class BookState
{
    public Guid GlossaryId { get; set; }
    public SpiderTerm[] Terms { get; set; } = [];
}

internal sealed partial class SpiderService
{
    private sealed record TermList(SpiderTerm[] Terms);

    public async Task<SpiderTerm[]> TermsAsync(Guid taskId, bool live, CancellationToken ct)
    {
        var binding = await BindingAsync(taskId, ct);
        var state = BookState.Read(binding);
        return live ? await LiveTermsAsync(binding, state, ct) : state.Terms;
    }

    private async Task<SpiderTerm[]> LiveTermsAsync(SpiderBinding binding, BookState state, CancellationToken ct)
    {
        var terms = (await client.RequestAsync<TermList>(binding, "/terms", ct)).Terms;
        if (terms is null || terms.Any(t => t is null || string.IsNullOrWhiteSpace(t.Id)
            || string.IsNullOrWhiteSpace(t.SourceTerm) || string.IsNullOrWhiteSpace(t.Version)
            || t.Status is not ("pending" or "confirmed" or "excluded"))
            || terms.Select(t => t.Id).Distinct().Count() != terms.Length)
            throw new SpiderException("spider_invalid_response", 502);

        var imported = state.Terms.Where(t => t.Imported).Select(t => t.Id).ToHashSet();
        return terms.Select(t => t with { Imported = imported.Contains(t.Id) }).ToArray();
    }

    private async Task ImportGlossaryAsync(TranslationTask task, SpiderBinding binding, BookState state, CancellationToken ct)
    {
        var terms = await LiveTermsAsync(binding, state, ct);
        var name = Path.GetFileNameWithoutExtension(task.FileName);
        if (name.Length > 80) name = name[..80];
        var glossary = new Glossary { Id = Guid.NewGuid(), Name = $"Spider · {name}" };
        db.Glossaries.Add(glossary);
        task.GlossaryId = state.GlossaryId = glossary.Id;
        var imported = new HashSet<string>();
        foreach (var group in TranslatedTerms(terms))
        {
            if (group.Count() != 1) continue;
            var item = group.Single();
            var term = BookTerm(task, glossary.Id, item);
            if (term is null) continue;
            db.Terms.Add(term);
            imported.Add(item.Id);
        }
        state.Terms = terms.Select(t => t with { Imported = imported.Contains(t.Id) }).ToArray();
    }

    private static IEnumerable<IGrouping<string, SpiderTerm>> TranslatedTerms(IEnumerable<SpiderTerm> terms) =>
        terms.Where(t => t.Status == "confirmed" && !string.IsNullOrWhiteSpace(t.TargetTerm))
            .GroupBy(t => TermText.SourceKey(t.SourceTerm.Trim().Normalize()));

    private static Term? BookTerm(TranslationTask task, Guid glossaryId, SpiderTerm term)
    {
        var source = term.SourceTerm.Trim().Normalize();
        var target = term.TargetTerm!.Trim().Normalize();
        if (source.EnumerateRunes().Count() > 500 || target.EnumerateRunes().Count() > 500) return null;
        return TermService.NewTerm(new CreateTermRequest(source, target, task.SourceLanguage!, task.TargetLanguage!,
            null, true), glossaryId);
    }
}
