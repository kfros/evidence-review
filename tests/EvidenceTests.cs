using EvidenceReview;

namespace EvidenceReview.Tests;

public class EvidenceTests
{
    [Theory]
    [InlineData("I pay $18 per month for exports.", "spend")]
    [InlineData("I would pay for this if it supported exports.", "intent")]
    [InlineData("The subscription is listed at $29 per month.", "other")]
    [InlineData("I wouldn't pay for this.", "other")]
    [InlineData("We switched to a competing service and pay for it.", "switch,spend")]
    [InlineData("The editor saves me time.", "benefit")]
    public void RulesDistinguishTheActionDescribedByTheSpeaker(string excerpt, string actions)
    {
        var result = LocalExtractor.Extract(excerpt);
        Assert.Equal(actions.Split(',').Order(), result.Select(o => o.Signal).Order());
        Assert.All(result, o => Assert.Contains(o.Quote, excerpt));
    }

    [Fact]
    public void TheCaseGroupsThreeRepostsButKeepsAnIndependentComment()
    {
        var groups = Model.Group(CaseFile.Load().Sources);
        Assert.Equal(new[] { 3, 1, 1 }, groups.Select(g => g.Sources.Count));
        var first = groups[0].Sources[0];
        var distinctPeople = Model.Group([first, first with { Id = "other", Actor = "another speaker" }]);
        Assert.Equal(2, distinctPeople.Count);
    }

    [Fact]
    public void EvidenceMustMatchTheOriginalWording()
    {
        const string excerpt = "I pay $58/month. I post only two clips.";
        var real = new Observation("I post only two clips.", "friction", "unclear", "Few clips used.");
        Assert.Equal(17, Model.Anchor(real, excerpt).Offset);
        Assert.Throws<InputError>(() => Model.Anchor(real with { Quote = "I POST only two clips." }, excerpt));
    }
}
