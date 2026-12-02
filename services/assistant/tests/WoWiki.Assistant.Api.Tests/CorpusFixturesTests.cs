using System.Security.Cryptography;
using System.Text.Json;

namespace WoWiki.Assistant.Api.Tests;

public sealed class CorpusFixturesTests
{
    [Fact]
    public void SnapshotMatchesTheStarterInventoryAndManifest()
    {
        var data = File.ReadAllBytes(FixturePath("classes.json"));
        using var snapshot = JsonDocument.Parse(data);
        using var manifest = ReadFixture("classes.manifest.json");
        var metadata = manifest.RootElement;
        var records = snapshot.RootElement.EnumerateArray().ToArray();

        Assert.Equal("Classic Era", metadata.GetProperty("gameVersion").GetString());
        Assert.Equal("/api/classes", metadata.GetProperty("source").GetProperty("path").GetString());
        Assert.Equal(records.Length, metadata.GetProperty("recordCount").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), metadata.GetProperty("sha256").GetString());
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9" }, records.Select(record => record.GetProperty("id").GetString()));
        Assert.Equal(new[] { "Warrior", "Mage", "Priest", "Paladin", "Hunter", "Shaman", "Druid", "Rogue", "Warlock" },
            records.Select(record => record.GetProperty("name").GetString()));

        var fieldOrder = new[] { "id", "name", "roles", "resource", "armor", "description" };
        Assert.Equal(fieldOrder, Strings(metadata.GetProperty("fields")));
        Assert.All(records, record => Assert.Equal(fieldOrder, record.EnumerateObject().Select(property => property.Name)));
        Assert.Equal("Mana, Rage, or Energy", records[6].GetProperty("resource").GetString());
    }

    [Theory]
    [InlineData("evaluation-dev.json", "dev-")]
    [InlineData("evaluation-held-out.json", "held-")]
    public void EvaluationSplitHasBilingualCasesWithVerifiableGoldEvidence(string fileName, string idPrefix)
    {
        using var split = ReadFixture(fileName);
        using var snapshot = ReadFixture("classes.json");
        var records = snapshot.RootElement.EnumerateArray().ToDictionary(record => $"classes:{record.GetProperty("id").GetString()}");
        var families = split.RootElement.EnumerateArray().ToArray();
        var cases = families.SelectMany(family => family.GetProperty("cases").EnumerateArray().Select(testCase =>
            (Outcome: family.GetProperty("outcome").GetString(), Language: testCase.GetProperty("language").GetString()))).ToArray();

        Assert.Equal(12, families.Length);
        Assert.Equal(24, cases.Length);
        Assert.Equal(12, families.Select(family => family.GetProperty("family").GetString()).Distinct().Count());
        foreach (var language in new[] { "en", "tr" })
        {
            Assert.Equal(6, cases.Count(testCase => testCase == ("answerable", language)));
            Assert.Equal(3, cases.Count(testCase => testCase == ("ambiguous", language)));
            Assert.Equal(3, cases.Count(testCase => testCase == ("unsupported", language)));
        }

        foreach (var family in families)
        {
            var variants = family.GetProperty("cases").EnumerateArray().ToArray();
            Assert.Equal(new[] { "en", "tr" }, variants.Select(variant => variant.GetProperty("language").GetString()));
            Assert.All(variants, variant =>
            {
                var language = variant.GetProperty("language").GetString();
                var id = variant.GetProperty("id").GetString();
                Assert.StartsWith(idPrefix, id);
                Assert.EndsWith($"-{language}", id);
                Assert.False(string.IsNullOrWhiteSpace(variant.GetProperty("question").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(variant.GetProperty("acceptedAnswer").GetString()));
            });
            Assert.NotEmpty(Strings(family.GetProperty("disallowedInferences")));

            var evidence = family.GetProperty("evidence").EnumerateArray().ToArray();
            Assert.Equal(evidence.Select(item => item.GetProperty("sourceId").GetString()).Distinct(), Strings(family.GetProperty("requiredSourceIds")));
            if (family.GetProperty("outcome").GetString() == "answerable")
            {
                Assert.NotEmpty(evidence);
                Assert.All(evidence, item =>
                {
                    var sourceId = item.GetProperty("sourceId").GetString()!;
                    var field = item.GetProperty("field").GetString()!;
                    Assert.True(records.TryGetValue(sourceId, out var record), $"Missing source {sourceId}");
                    Assert.True(record.TryGetProperty(field, out var storedValue), $"Missing {sourceId}.{field}");
                    Assert.True(JsonElement.DeepEquals(storedValue, item.GetProperty("value")), $"Mismatched value for {sourceId}.{field}");
                });
            }
            else
            {
                Assert.Empty(evidence);
                Assert.False(string.IsNullOrWhiteSpace(family.GetProperty("reason").GetString()));
            }
        }
    }

    [Fact]
    public void DevelopmentAndHeldOutCasesKeepFamiliesAndVariantsSeparate()
    {
        using var development = ReadFixture("evaluation-dev.json");
        using var heldOut = ReadFixture("evaluation-held-out.json");
        var developmentFamilies = development.RootElement.EnumerateArray().ToArray();
        var heldOutFamilies = heldOut.RootElement.EnumerateArray().ToArray();
        Assert.Empty(developmentFamilies.Select(family => family.GetProperty("family").GetString())
            .Intersect(heldOutFamilies.Select(family => family.GetProperty("family").GetString()), StringComparer.OrdinalIgnoreCase));

        var cases = developmentFamilies.Concat(heldOutFamilies).SelectMany(family => family.GetProperty("cases").EnumerateArray()).ToArray();
        Assert.Equal(48, cases.Select(testCase => testCase.GetProperty("id").GetString()).Distinct().Count());
        Assert.Equal(48, cases.Select(testCase => testCase.GetProperty("question").GetString()).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private static string?[] Strings(JsonElement values) => values.EnumerateArray().Select(value => value.GetString()).ToArray();

    private static JsonDocument ReadFixture(string name) => JsonDocument.Parse(File.ReadAllBytes(FixturePath(name)));

    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);
}
