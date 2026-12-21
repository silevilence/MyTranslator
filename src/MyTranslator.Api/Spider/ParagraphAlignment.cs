namespace MyTranslator.Api.Spider;

/// <summary>只在同一章内匹配完全相同的段落。重复句必须在相同的相邻锚点之间唯一。</summary>
internal static class ParagraphAlignment
{
    private readonly record struct Key(string Text, bool Skipped);
    private readonly record struct Context(Key Text, int Left, int Right);

    public static Dictionary<int, int> Match(IReadOnlyList<BookParagraph> previous, RemoteParagraph[] current)
    {
        var before = previous.Select(p => ToKey(p.Remote)).ToArray();
        var after = current.Select(ToKey).ToArray();
        if (before.SequenceEqual(after))
            return current.Select((p, i) => (Old: previous[i].Remote.ParagraphIndex, New: p.ParagraphIndex))
                .ToDictionary(x => x.Old, x => x.New);

        var oldUnique = Unique(before);
        var newUnique = Unique(after);
        var anchors = oldUnique.Where(p => newUnique.ContainsKey(p.Key)).ToDictionary();
        var matches = anchors.ToDictionary(p => previous[p.Value].Remote.ParagraphIndex,
            p => current[newUnique[p.Key]].ParagraphIndex);
        var oldContexts = Unique(Contexts(before, anchors));
        var newContexts = Unique(Contexts(after, anchors));
        foreach (var (context, index) in oldContexts)
        {
            if (anchors.ContainsKey(context.Text) || !newContexts.TryGetValue(context, out var target)) continue;
            matches.Add(previous[index].Remote.ParagraphIndex, current[target].ParagraphIndex);
        }
        return matches;
    }

    private static Key ToKey(RemoteParagraph p) => new(p.SourceText, p.Status == "skipped");

    private static Dictionary<T, int> Unique<T>(T[] items) where T : notnull =>
        Enumerable.Range(0, items.Length).GroupBy(i => items[i]).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single());

    private static Context[] Contexts(Key[] items, Dictionary<Key, int> anchors)
    {
        var result = new Context[items.Length];
        var left = -1;
        for (var i = 0; i < items.Length; i++)
        {
            result[i] = new(items[i], left, -1);
            if (anchors.TryGetValue(items[i], out var position)) left = position;
        }
        var right = -1;
        for (var i = items.Length - 1; i >= 0; i--)
        {
            result[i] = result[i] with { Right = right };
            if (anchors.TryGetValue(items[i], out var position)) right = position;
        }
        return result;
    }
}
