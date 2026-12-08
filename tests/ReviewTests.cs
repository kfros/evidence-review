using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EvidenceReview;

namespace EvidenceReview.Tests;

public sealed class ReviewTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("evidence-tests-").FullName;
    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public async Task DecisionsSurviveRestartAndStaleTabsCannotOverwriteThem()
    {
        var study = CaseFile.Load();
        using (var store = new ReviewStore(study, null, directory))
        {
            var review = await store.OpenAsync("rules", default);
            Assert.Equal(5, review.Cards.Count);
            var card = review.Cards.First(c => c.Current.Signal == "spend");
            var edit = new Decision(review.Revision, "spend", "context", "accepted", "This purchase was for the existing tool.");
            await store.DecideAsync("rules", card.Id, edit, default);
            await Assert.ThrowsAsync<StaleReview>(() => store.DecideAsync("rules", card.Id, edit, default));
            var context = review.Cards.Single(c => c.GroupId == review.Groups.Last().Id);
            await Assert.ThrowsAsync<InputError>(() => store.DecideAsync("rules", context.Id,
                new(2, "spend", "supports", "accepted", null), default));
        }
        using var reopened = new ReviewStore(study, null, directory);
        var saved = await reopened.OpenAsync("rules", default);
        var kept = Assert.Single(saved.Cards, c => c.Status == "accepted");
        Assert.Equal("unclear", kept.Proposed.Relation);
        Assert.Equal("context", kept.Current.Relation);
        Assert.Contains("existing tool", kept.Note);
        Assert.Equal(2, reopened.Export("rules").Revision);
    }

    [Fact]
    public async Task ConcurrentOpensMakeOneModelRequestPerGroupAndKeepTheOriginalProposal()
    {
        var handler = new ChatEndpoint();
        using var client = new HttpClient(handler);
        using var store = new ReviewStore(CaseFile.Load(), Provider(client), directory);
        var reviews = await Task.WhenAll(store.OpenAsync("llm", default), store.OpenAsync("llm", default));
        Assert.Equal(3, handler.Calls);
        var review = reviews[0];
        Assert.Equal(3, review.Cards.Count);
        Assert.Contains("existing spend", review.Cards.First().Hint);
        Assert.Equal("supports", review.Cards.Last().Proposed.Relation);
        Assert.Equal("context", review.Cards.Last().Current.Relation);
        Assert.Equal(review.Cards.First().Current, reviews[1].Cards.First().Current);
    }

    [Theory]
    [InlineData("invented")]
    [InlineData("malformed")]
    public async Task AFaultInTheSecondResponseLeavesNoPartialReviewAndCanBeRetried(string fault)
    {
        var handler = new ChatEndpoint { FaultOnSecondResponse = fault };
        using var client = new HttpClient(handler);
        using var store = new ReviewStore(CaseFile.Load(), Provider(client), directory);
        await Assert.ThrowsAsync<ProviderError>(() => store.OpenAsync("llm", default));
        Assert.Throws<KeyNotFoundException>(() => store.Export("llm"));
        Assert.Equal(3, (await store.OpenAsync("llm", default)).Cards.Count);
        Assert.Equal(5, handler.Calls);
    }

    private static ModelExtractor Provider(HttpClient http) =>
        new(http, new Uri("http://localhost/v1/chat/completions"), "fixture", "fixture-key");

    private sealed class ChatEndpoint : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? FaultOnSecondResponse { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Calls++;
            Assert.Equal("/v1/chat/completions", req.RequestUri!.AbsolutePath);
            Assert.Equal("fixture-key", req.Headers.Authorization!.Parameter);
            using var request = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            var root = request.RootElement;
            Assert.Equal("fixture", root.GetProperty("model").GetString());
            using var source = JsonDocument.Parse(root.GetProperty("messages")[1].GetProperty("content").GetString()!);
            var quote = source.RootElement.GetProperty("text").GetString()!;
            if (Calls == 2 && FaultOnSecondResponse == "invented") quote = "I would pay extra for clip selection.";
            var observation = new Observation(quote, "intent", "supports", "Check willingness to pay.");
            string content = Calls == 2 && FaultOnSecondResponse == "malformed"
                ? "invalid JSON" : JsonSerializer.Serialize(new { observations = new[] { observation } }, Model.Json);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new { message = new { content } } } })
            };
        }
    }
}
