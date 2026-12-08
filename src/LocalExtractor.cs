using System.Text.RegularExpressions;

namespace EvidenceReview;

public static class LocalExtractor
{
    private sealed record Rule(string Signal, Regex Match, string Reading);
    private static Regex Rx(string expression) => new(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));
    private static readonly Regex Hypothetical = Rx(@"\b(if|would|might|could|maybe|suppose|what if|если|бы|gdyby|jeśli)\b");
    private static readonly Regex Negation = Rx(@"\b(not|never|no longer|не|никогда|nie)\b|n['’]t\b");
    private static readonly Rule[] Rules = [
        new("intent", Rx(@"\b(?:i|we) (?:would|might|could|would happily) pay\b|\b(?:i|we)['’]d pay\b|\b(?:готов[аы]?|стал[а]? бы) (?:за это )?(?:платить|купить|заплатить)\b|\b(?:zapłaciłbym|zapłaciłabym|zapłacilibyśmy)\b"), "The speaker describes a possible future payment. Check the conditions and the item they would pay for."),
        new("spend", Rx(@"\b(?:i|we) (?:already |(?:switched|moved|migrated)\b[^.!?\n]{0,80}\band )?(?:pay|paid)\s+(?:for\b|[$€£]?\d|monthly\b|annually\b)|\b(?:i|we) (?:bought|renewed)\b|\b(?:i am|i['’]m|we are|we['’]re) paying\b|\b(?:i|we) went with .{0,55}[$€£]\s*\d|\b(?:я|мы) (?:уже )?(?:плачу|платим|заплатил[аи]?|оплатил[аи]?|купил[аи]?)\b|\bмы [^.!?\n]{0,80}\bи платим за\b|\b(?:płacę|płacimy|zapłacił[ae]m|kupił[ae]m|zapłaciliśmy)\b"), "The speaker reports an existing payment. Check what it purchased."),
        new("switch", Rx(@"\b(?:i|we) (?:switched|moved|migrated) (?:from|to|over)\b|\b(?:я|мы) (?:переш[её]л|перешл[аи]|сменил[аи]?)\b|\b(?:przeszedłem|przeszłam|przeszliśmy|przeniosł[ae]m się)\b"), "The speaker describes a change of product or process."),
        new("friction", Rx(@"\b(?:too expensive|too slow|takes too long|waste of time|post only|only post|spending more time|frustrating|слишком дорого|трачу время|слишком долго|za drogo|tracę czas)\b"), "The speaker reports a limitation or time cost."),
        new("benefit", Rx(@"\b(?:saves? (?:me |us )?time|saving (?:more )?time|works (?:well|fine) for me|экономит (?:мне )?время|oszczędza (?:mi )?czas)\b"), "The speaker describes a benefit of the current solution."),
        new("workaround", Rx(@"\b(?:i (?:manually|use a spreadsheet|keep a spreadsheet)|я (?:вручную|веду таблицу)|robię to ręcznie|używam arkusza)\b"), "The speaker describes a manual workaround.")
    ];
    private static readonly Regex Sentence = new(@"[^\n]+?(?:[.!?]+(?=\s|$)|(?=\n|$))", RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(500));

    public static List<Observation> Extract(string text)
    {
        var result = new List<Observation>();
        foreach (Match match in Sentence.Matches(text))
        {
            var quote = match.Value.Trim();
            // Questions and conditional/negative payments are not completed purchases.
            foreach (var rule in Rules)
            {
                if (!rule.Match.IsMatch(quote)) continue;
                if (rule.Signal is "spend" or "switch" && (quote.EndsWith('?') || Hypothetical.IsMatch(quote) || Negation.IsMatch(quote))) continue;
                if (rule.Signal is "benefit" or "intent" && Negation.IsMatch(quote)) continue;
                result.Add(new(quote, rule.Signal, "unclear", rule.Reading));
                if (result.Count == 12) return result;
            }
        }
        if (result.Count == 0)
        {
            var first = Sentence.Match(text);
            result.Add(new(first.Success ? first.Value.Trim() : text, "other", "unclear", "Review this excerpt manually. No rule matched."));
        }
        return result;
    }

    public static string? CheckPaymentIntent(Observation proposal)
    {
        if (proposal.Signal != "intent") return null;
        var actions = Extract(proposal.Quote).Select(o => o.Signal).ToHashSet();
        if (actions.Contains("intent")) return null;
        return actions.Contains("spend")
            ? "The model suggests willingness to pay. The quote mentions existing spend. Check the product and payment."
            : "Check which words express willingness to pay for the proposed product.";
    }
}
