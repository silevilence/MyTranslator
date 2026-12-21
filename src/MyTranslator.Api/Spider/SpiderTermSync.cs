using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.Terms;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class SpiderService
{
    private sealed record TermReceipt(SpiderTermResult[] Results);

    public async Task<SpiderTermResponse> SubmitTermsAsync(Guid taskId, SpiderTermBatch request, CancellationToken ct)
    {
        if (request.Items is not { Length: > 0 and <= 100 }
            || request.Items.Any(i => i is null || string.IsNullOrWhiteSpace(i.TermId))
            || request.Items.DistinctBy(i => i.TermId).Count() != request.Items.Length)
            throw new SpiderException("spider_invalid_data");
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var state = BookState.Read(binding);
        var terms = (await LiveTermsAsync(binding, state, ct)).ToDictionary(t => t.Id);
        var status = new Dictionary<string, string>();
        var ready = new List<SpiderTermUpdate>();
        foreach (var item in request.Items)
        {
            if (!terms.TryGetValue(item.TermId, out var term)) status[item.TermId] = "missing";
            else if (term.Version != item.Version) status[item.TermId] = "conflict";
            else if (term.Status != "confirmed" || !string.IsNullOrWhiteSpace(term.TargetTerm)
                     || string.IsNullOrWhiteSpace(item.TargetTerm)) status[item.TermId] = "invalid";
            else ready.Add(item with { TargetTerm = item.TargetTerm.Trim() });
        }
        if (ready.Count > 0)
        {
            var receipt = await client.RequestAsync<TermReceipt>(binding, "/term-translations", ct, new { items = ready });
            if (receipt.Results?.Length != ready.Count) throw new SpiderException("spider_invalid_response", 502);
            for (var i = 0; i < ready.Count; i++)
            {
                var item = receipt.Results[i];
                if (item is null || item.TermId != ready[i].TermId || item.Status is not ("saved" or "invalid" or "conflict" or "missing"))
                    throw new SpiderException("spider_invalid_response", 502);
                status[item.TermId] = item.Status;
            }
        }
        state.Terms = await LiveTermsAsync(binding, state, ct);
        var saved = ready.Where(i => status[i.TermId] == "saved").ToDictionary(i => i.TermId);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var task = await db.TranslationTasks.SingleAsync(t => t.Id == taskId, ct);
        if (task.GlossaryId == state.GlossaryId &&
            !await db.TranslationTasks.AnyAsync(t => t.Id != taskId && t.GlossaryId == state.GlossaryId, ct))
        {
            var keys = (await db.Terms.Where(t => t.GlossaryId == state.GlossaryId)
                .Select(t => t.SourceTermKey).ToListAsync(ct)).ToHashSet();
            var duplicates = state.Terms.Where(t => t.Status == "confirmed")
                .GroupBy(t => TermText.SourceKey(t.SourceTerm.Trim().Normalize()))
                .Where(g => g.Count() > 1).Select(g => g.Key);
            keys.UnionWith(duplicates);
            for (var i = 0; i < state.Terms.Length; i++)
            {
                var term = state.Terms[i];
                if (!saved.TryGetValue(term.Id, out var update) || term.TargetTerm != update.TargetTerm || term.Status != "confirmed") continue;
                var entry = BookTerm(task, state.GlossaryId, term);
                if (entry is null || !keys.Add(entry.SourceTermKey)) continue;
                db.Terms.Add(entry);
                state.Terms[i] = term with { Imported = true };
            }
        }
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(state.Terms, request.Items.Select(i => new SpiderTermResult(i.TermId, status[i.TermId])).ToArray());
    }

    public async Task<SpiderMatches> CheckTermsAsync(Guid taskId, SpiderTermCheck request, CancellationToken ct)
    {
        var binding = await BindingAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        if (!BookState.Read(binding).Rows(task).TryGetValue(request.SegmentId, out var row)
            || row.Segment.Version != request.Version)
            throw new SpiderException("segment_version_conflict", 409);
        var chapterId = row.Chapter.ChapterId;
        var paragraphIndex = row.Paragraph.Remote.ParagraphIndex;
        var materials = await MaterialsAsync(binding, ct, chapterId);
        var remote = materials.Chapters.SingleOrDefault(c => c.ChapterId == chapterId)?.Paragraphs
            .SingleOrDefault(p => p.ParagraphIndex == paragraphIndex);
        if (remote is null || remote.SourceText != row.Paragraph.Remote.SourceText)
            throw new SpiderException("spider_conflict", 409);
        object payload = request.Draft is null ? new { chapterId, paragraphIndex } : new { chapterId, paragraphIndex, request.Draft };
        var result = await client.RequestAsync<SpiderMatches>(binding, "/term-check", ct, payload);
        if (result.Matches is null || result.Matches.Any(m => m is null || m.Result is not ("found" or "not_found" or "missing_translation")))
            throw new SpiderException("spider_invalid_response", 502);
        return result;
    }
}
