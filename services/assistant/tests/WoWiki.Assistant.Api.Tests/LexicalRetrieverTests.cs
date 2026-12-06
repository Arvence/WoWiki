using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Tests;

public sealed class LexicalRetrieverTests
{
    [Theory]
    [InlineData("wArRiOr")]
    [InlineData("  What fuels WARRIOR’s abilities?!  ")]
    public void ExactTitleOutranksIncidentalText(string question)
    {
        SearchDocument[] documents =
        [
            new("guides:1", "Practice Guide", [new("description", "Warrior abilities and training.")]),
            new("classes:1", "Warrior", []),
        ];

        var hits = LexicalRetriever.Rank(question, documents);

        Assert.Equal(new[] { "classes:1", "guides:1" }, hits.Select(hit => hit.Document.SourceId));
        Assert.True(hits[0].HasExactTitle);
        Assert.Equal("name", Assert.Single(hits[0].Matches).Field);
    }

    [Fact]
    public void KeepsBothExplicitNamesInAComparison()
    {
        SearchDocument[] documents =
        [
            new("classes:8", "Rogue", [new("armor", "Leather", ["Leather"])]),
            new("classes:2", "Mage", [new("armor", "Cloth", ["Cloth"])]),
            new("guides:1", "Equipment Guide", [new("description", "Armor for a Mage and a Rogue.")]),
        ];

        var hits = LexicalRetriever.Rank("Mage vs. Rogue armor?", documents);

        Assert.Equal(new[] { "classes:2", "classes:8" }, hits.Where(hit => hit.HasExactTitle).Select(hit => hit.Document.SourceId));
    }

    [Fact]
    public void CapsSharedRoleMatchesAndBreaksScoreTiesBySourceId()
    {
        var documents = new (string Id, string Name)[] { ("7", "Druid"), ("6", "Shaman"), ("4", "Paladin"), ("3", "Priest") }
            .Select(record => new SearchDocument($"classes:{record.Id}", record.Name, [new("roles", "healer", ["healer"])]))
            .ToArray();

        var hits = LexicalRetriever.Rank("Which class is a HEALER?", documents);
        var repeated = LexicalRetriever.Rank("Which class is a HEALER?", documents.Reverse());

        Assert.Equal(new[] { "classes:3", "classes:4", "classes:6" }, hits.Select(hit => hit.Document.SourceId));
        Assert.Equal(hits.Select(hit => (hit.Document.SourceId, hit.Score)), repeated.Select(hit => (hit.Document.SourceId, hit.Score)));
        Assert.All(hits, hit => Assert.Equal("roles", Assert.Single(hit.Matches).Field));
    }

    [Theory]
    [InlineData("  ?!  ")]
    [InlineData("the and")]
    [InlineData("warriorship")]
    [InlineData("What should I do at level 35?")]
    public void ReturnsNoHitsForQueriesWithoutMatchingTerms(string question)
    {
        SearchDocument[] documents = [new("classes:1", "Warrior", [new("resource", "Rage", ["Rage"])])];

        Assert.Empty(LexicalRetriever.Rank(question, documents));
    }

    [Fact]
    public void RanksStructuredFieldsFromAnotherContentSource()
    {
        SearchDocument[] documents =
        [
            new("guides:1", "Travel Guide", [new("description", "Paths from the Harbor District.")]),
            new("dungeons:1", "Practice Hall", [new("location", "Harbor District", ["Harbor District"])]),
        ];

        var hits = LexicalRetriever.Rank("What is in the Harbor District?", documents);

        Assert.Equal("dungeons:1", hits[0].Document.SourceId);
        Assert.Equal(new[] { "harbor district" }, Assert.Single(hits[0].Matches).Terms);
    }

    [Fact]
    public void KeepsLiteralClassValuesInTheLabeledProjection()
    {
        var record = new ClassRecord("7", "Druid", ["tank", "healer", "damage"], "Mana, Rage, or Energy", "Leather", null);

        var document = ClassSearchProjection.Create(record);
        var hit = Assert.Single(LexicalRetriever.Rank("Which class uses energy?", [document]));

        Assert.Equal(
            "source: classes:7\nname: Druid\nroles: tank, healer, damage\nresource: Mana, Rage, or Energy\narmor: Leather",
            document.ToLabeledText());
        Assert.Equal("resource", Assert.Single(hit.Matches).Field);
        Assert.Equal(new[] { "energy" }, hit.Matches[0].Terms);
    }
}
