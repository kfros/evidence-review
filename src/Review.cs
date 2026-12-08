using System.Text.Json;
using System.Text.Json.Serialization;

namespace EvidenceReview;

public sealed record Capture(string Id, string Title, string Actor, string Url, string Origin, string Text);
public sealed record CaseFile(string Hypothesis, List<Capture> Sources)
{
    public static CaseFile Load()
    {
        using var stream = typeof(CaseFile).Assembly.GetManifestResourceStream("EvidenceReview.clips.json")
            ?? throw new InvalidDataException("Missing public case.");
        return JsonSerializer.Deserialize<CaseFile>(stream, Model.Json) ?? throw new InvalidDataException("Empty case.");
    }
}

public sealed record SourceGroup(string Id, List<Capture> Sources);
public sealed record Observation(string Quote, string Signal, string Relation, string Reading);
public sealed record Card(string Id, string GroupId, Observation Proposed, Observation Current,
    int Offset, string Status, string Note, string? Hint);
public sealed record Review(string Hypothesis, string Mode, string? ModelName, int Revision,
    List<SourceGroup> Groups, List<Card> Cards);
public sealed record Decision(int Revision, string Signal, string Relation, string Status, string? Note);
public sealed class InputError(string message) : Exception(message);
public sealed class ProviderError(string message) : Exception(message);
public sealed class StaleReview() : Exception("Another tab saved a decision. Reload the review before editing again.");

public static class Model
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };
    public static readonly string[] Signals = ["spend", "switch", "intent", "workaround", "friction", "benefit", "other"];
    public static readonly string[] Relations = ["supports", "challenges", "context", "unclear"];

    // Different speakers can quote the same sentence. Only group long, identical
    // excerpts when the researcher has also established a shared speaker and origin.
    public static List<SourceGroup> Group(IEnumerable<Capture> sources) =>
        sources.GroupBy(s => (Actor: s.Actor.ToUpperInvariant(), s.Origin, s.Text,
            Unique: string.IsNullOrWhiteSpace(s.Actor) || s.Text.Length < 40 ? s.Id : ""))
            .Select((group, i) => new SourceGroup($"G{i + 1:00}", group.ToList())).ToList();

    public static (Observation Value, int Offset) Anchor(Observation? value, string source)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.Quote))
            throw new InputError("An observation needs a quote.");
        int offset = source.IndexOf(value.Quote, StringComparison.Ordinal);
        if (offset < 0) throw new InputError("The quote does not occur verbatim in the source.");
        if (!Signals.Contains(value.Signal) || !Relations.Contains(value.Relation))
            throw new InputError("Unknown observation label.");
        if (string.IsNullOrWhiteSpace(value.Reading) || value.Reading.Length > 1500)
            throw new InputError("Provide a short interpretation.");
        return (value, offset);
    }
}
