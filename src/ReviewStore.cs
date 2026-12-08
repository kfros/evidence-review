using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EvidenceReview;

public sealed class ReviewStore : IDisposable
{
    private readonly CaseFile study;
    private readonly ModelExtractor? provider;
    private readonly FileStream writerLease;
    private readonly string directory;
    private readonly SemaphoreSlim rulesGate = new(1);
    private readonly SemaphoreSlim modelGate = new(1);
    private readonly string caseVersion;

    public ReviewStore(CaseFile study, ModelExtractor? provider, string directory)
    {
        this.study = study;
        this.provider = provider;
        this.directory = Directory.CreateDirectory(directory).FullName;
        caseVersion = Hash(JsonSerializer.Serialize(study, Model.Json));
        writerLease = new FileStream(Path.Combine(this.directory, ".writer.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private SemaphoreSlim Gate(string mode) => mode switch
    {
        "rules" => rulesGate,
        "llm" when provider != null => modelGate,
        "llm" => throw new InputError("Configure a model before starting an LLM review."),
        _ => throw new InputError("Unknown extraction mode.")
    };

    private string FileFor(string mode)
    {
        string extractor = mode == "rules" ? "rules-v1" : provider!.Name + "/" + ModelExtractor.PromptVersion;
        return Path.Combine(directory, Hash(caseVersion + "/" + extractor + "/" + mode) + ".json");
    }

    private static Review Load(string path) =>
        JsonSerializer.Deserialize<Review>(File.ReadAllBytes(path), Model.Json)
            ?? throw new InvalidDataException("Empty review file.");

    private static void Save(string path, Review review)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, review, Model.Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    public async Task<Review> OpenAsync(string mode, CancellationToken token)
    {
        var gate = Gate(mode);
        await gate.WaitAsync(token);
        try
        {
            string path = FileFor(mode);
            if (File.Exists(path)) return Load(path);
            var groups = Model.Group(study.Sources);
            var cards = new List<Card>();
            foreach (var group in groups)
            {
                var source = group.Sources[0];
                var observations = mode == "rules" ? LocalExtractor.Extract(source.Text)
                    : await provider!.Extract(study.Hypothesis, source, token);
                foreach (var observation in observations.Distinct())
                {
                    var (value, offset) = Model.Anchor(observation, source.Text);
                    var current = source.Origin == "ORGANIC_DISCUSSION" ? value : value with { Relation = "context" };
                    cards.Add(new($"C{cards.Count + 1:00}", group.Id, value, current, offset, "pending", "",
                        mode == "llm" ? LocalExtractor.CheckPaymentIntent(value) : null));
                }
            }
            var review = new Review(study.Hypothesis, mode, mode == "llm" ? provider!.Name : null, 1, groups, cards);
            token.ThrowIfCancellationRequested();
            Save(path, review);
            return review;
        }
        finally { gate.Release(); }
    }

    public async Task<Review> DecideAsync(string mode, string cardId, Decision edit, CancellationToken token)
    {
        var gate = Gate(mode);
        await gate.WaitAsync(token);
        try
        {
            string path = FileFor(mode);
            if (!File.Exists(path)) throw new KeyNotFoundException();
            var review = Load(path);
            if (review.Revision != edit.Revision) throw new StaleReview();
            int index = review.Cards.FindIndex(c => c.Id == cardId);
            if (index < 0) throw new KeyNotFoundException();
            var card = review.Cards[index];
            var source = review.Groups.Single(g => g.Id == card.GroupId).Sources[0];
            if (source.Origin != "ORGANIC_DISCUSSION" && edit.Relation != "context")
                throw new InputError("Only a context relation is available for this source.");
            if (edit.Status is not ("accepted" or "rejected" or "pending") || edit.Note?.Length > 1000)
                throw new InputError("Invalid decision or note longer than 1,000 characters.");
            var (current, _) = Model.Anchor(card.Current with { Signal = edit.Signal, Relation = edit.Relation }, source.Text);
            review.Cards[index] = card with { Current = current, Status = edit.Status, Note = edit.Note?.Trim() ?? "" };
            var updated = review with { Revision = checked(review.Revision + 1) };
            Save(path, updated);
            return updated;
        }
        finally { gate.Release(); }
    }

    public Review Export(string mode)
    {
        _ = Gate(mode);
        string path = FileFor(mode);
        if (!File.Exists(path)) throw new KeyNotFoundException();
        // Writers replace the full file atomically. Share deletion on Windows.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<Review>(stream, Model.Json) ?? throw new InvalidDataException("Empty review file.");
    }

    public void Dispose()
    {
        rulesGate.Dispose();
        modelGate.Dispose();
        writerLease.Dispose();
    }
}
