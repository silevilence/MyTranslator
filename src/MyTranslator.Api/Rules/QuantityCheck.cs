using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MyTranslator.Api.TranslationMemory;

namespace MyTranslator.Api.Rules;

/// <summary>数量差异属于人工核对提示，不向硬性规则引擎注册为违规。</summary>
public sealed partial class QuantityCheck
{
    public bool Differs(string source, string? target, string markup) => target is not null &&
        !Read(source, markup).SequenceEqual(Read(target, markup));

    private static IEnumerable<(string Unit, decimal Value)> Read(string text, string markup)
    {
        var plain = TranslationMemoryMarkup.RemoveRegisteredReferences(text, markup).Normalize(NormalizationForm.FormKC);
        return Numbers().Matches(plain).Select(Parse).OrderBy(item => item.Unit, StringComparer.Ordinal).ThenBy(item => item.Value);
    }

    private static (string Unit, decimal Value) Parse(Match match)
    {
        var raw = match.Groups["number"].Value.Replace(" ", "").Replace("−", "-");
        var separator = Math.Max(raw.LastIndexOf(','), raw.LastIndexOf('.'));
        var integral = raw.Replace(",", "").Replace(".", "");
        if (separator >= 0 && !Grouped().IsMatch(raw))
            integral = integral.Insert(integral.Length - (raw.Length - separator - 1), ".");
        if (!decimal.TryParse(integral, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            return (raw, 0);
        var unit = match.Groups["unit"].Value.ToLowerInvariant();
        if (unit.Length == 0) unit = match.Groups["currency"].Value;
        return unit switch
        {
            "$" or "美元" or "usd" or "dollars" or "dollar" => ("usd", value),
            "€" or "欧元" or "eur" => ("eur", value),
            "¥" or "元" or "人民币" or "cny" => ("cny", value),
            "£" or "英镑" or "gbp" => ("gbp", value),
            "kg" or "千克" or "公斤" => ("g", Scale(value, 1000)),
            "克" => ("g", value),
            "km" or "千米" or "公里" => ("m", Scale(value, 1000)),
            "cm" or "厘米" => ("m", value / 100),
            "毫米" or "mm" => ("m", value / 1000),
            "米" => ("m", value),
            "升" or "l" => ("ml", Scale(value, 1000)),
            "毫升" => ("ml", value),
            _ => (unit, value)
        };
    }

    private static decimal Scale(decimal value, decimal factor) =>
        value <= decimal.MaxValue / factor && value >= decimal.MinValue / factor ? value * factor : value;

    [GeneratedRegex(@"(?<currency>[$€¥£])? *(?<number>[+−-]?[0-9]+(?:[., ][0-9]+)*) *(?<unit>[%€¥£$]|美元|欧元|英镑|人民币|元|千克|公斤|克|千米|公里|厘米|毫米|米|毫升|升|(?:usd|eur|cny|gbp|dollars?|kg|g|km|cm|mm|m|ml|l)(?![a-z]))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"^[+-]?[1-9][0-9]{0,2}(?:,[0-9]{3})+$")]
    private static partial Regex Grouped();
}
