using System.Text.RegularExpressions;
using WoWiki.Assistant.Api.Retrieval;

namespace WoWiki.Assistant.Api.Answers;

internal sealed class AdventureAnswerService(GameContentClient content)
{
    private const RegexOptions MatchOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Level = new(@"\b(?:level|lvl)\s*(?<level>\d{1,3})\b", MatchOptions);
    private static readonly Regex Leveling = new(@"\b(?:where\s+(?:should|can|do)\s+i\s+(?:quest|level|go)|what\s+(?:should|can)\s+i\s+do\s+(?:at|when)|(?:quests?|zones?)\s+(?:can i|should i|for\s+(?:a\s+)?level|at\s+(?:a\s+)?level)|(?:recommend|suggest)\b.*\b(?:quests?|zones?|reach\w*\s+level))\b", MatchOptions);
    private static readonly Regex QuestTopic = new(@"\b(?:quests?|objectives?|prerequisites?|who (?:starts|gives)|where (?:do|can) i (?:start|pick up)|rewards?)\b", MatchOptions);
    private static readonly Regex ItemTopic = new(@"\b(?:items?|loot|drops?|dropped|craf\w*|recipe|materials?)\b", MatchOptions);
    private static readonly Regex ItemLookup = new(@"\b(?:where (?:can|do|could) i (?:get|find)|how (?:can|do) i (?:get|obtain)|what level (?:do|can) i (?:equip|use))\b", MatchOptions);
    private static readonly Regex MissingQuest = new(@"\b(?:this|that|the) quest\s*[?!.]*\s*$", MatchOptions);
    private static readonly Regex MissingItem = new(@"\b(?:this|that|the) item\s*[?!.]*\s*$", MatchOptions);
    private static readonly Regex DungeonLocation = new(@"\b(?:where (?:is|are)|entrance|location)\b", MatchOptions);
    private static readonly Regex Faction = new(@"\b(?:alliance|horde)\b", MatchOptions);
    private static readonly Regex ExplicitZone = new(@"\b(?:in|around)\s+(?<zone>[\p{L}'’][\p{L}'’ -]*?)(?=\s+(?:at|as|for|on|lvl|level)\b|[.?!,]|$)", MatchOptions);
    private static readonly Regex OtherEdition = new(@"\b(?:retail|forever|anniversary|hardcore|season of (?:discovery|mastery)|tbc|burning crusade|wrath(?: of the lich king)?|cataclysm|mists)\b", MatchOptions);
    private static readonly Regex UnavailableDetail = new(@"\b(?:drop (?:chance|rate)s?|coordinates?|xp per hour|experience per hour|optimized route|auction house prices?|(?:my|our) (?:account|quest log)|how (?:do|can) (?:i|we) (?:beat|kill|defeat))\b", MatchOptions);

    internal async Task<AssistantReply?> TryAnswerAsync(string question, CancellationToken cancellationToken)
    {
        var questTopic = QuestTopic.IsMatch(question);
        var itemTopic = ItemTopic.IsMatch(question);
        var zoneRequest = GetRequestedZone(question);
        var leveling = Leveling.IsMatch(question);
        if (!leveling && !questTopic && !itemTopic && !ItemLookup.IsMatch(question)) return null;
        if (OtherEdition.IsMatch(question) || UnavailableDetail.IsMatch(question)) return MissingEvidence();

        if (leveling) return await LevelingAdviceAsync(question, cancellationToken);

        var items = await content.GetItemsAsync(cancellationToken);
        var namedItems = FindNamed(question, items).ToArray();
        if (namedItems.Length > 1) return AssistantReply.Clarify("item");
        if (namedItems.Length == 1) return await DescribeItemAsync(namedItems[0], cancellationToken);

        if (questTopic)
        {
            var quests = await content.GetQuestsAsync(cancellationToken);
            var namedQuests = FindNamed(question, quests).ToArray();
            if (namedQuests.Length > 1) return AssistantReply.Clarify("quest");
            if (namedQuests.Length == 1) return DescribeQuest(namedQuests[0], items);
            if (zoneRequest is not null && !itemTopic) return DescribeZone(zoneRequest, GetFactions(question), quests);
            if (MissingQuest.IsMatch(question)) return AssistantReply.Clarify("quest");
        }

        var drops = items.Where(item => item.Acquisition is { Kind: "boss-drop", Boss: { } boss, Dungeon: { } dungeon }
            && (Mentions(question, boss) || Mentions(question, dungeon))).Take(4).ToArray();
        if (drops.Length > 0)
        {
            var includeLocation = DungeonLocation.IsMatch(question);
            var answers = await Task.WhenAll(drops.Select(item => DescribeItemAsync(item, cancellationToken, includeLocation)));
            if (answers.Any(answer => answer.Status != "answered")) return MissingEvidence();
            return new AssistantReply("answered", "Recorded drops.\n" + string.Join('\n', answers.Select(answer => answer.Answer)),
                answers.SelectMany(answer => answer.Sources).DistinctBy(source => source.Id).ToArray());
        }

        if (MissingItem.IsMatch(question)) return AssistantReply.Clarify("item");
        return questTopic || itemTopic ? MissingEvidence() : null;
    }

    private async Task<AssistantReply> LevelingAdviceAsync(string question, CancellationToken cancellationToken)
    {
        var level = Level.Match(question);
        if (!level.Success) return AssistantReply.Clarify("level");
        if (!int.TryParse(level.Groups["level"].Value, out var playerLevel) || playerLevel is < 1 or > 60)
            return AssistantReply.Clarify("level");

        var factions = GetFactions(question);
        if (factions.Length != 1) return AssistantReply.Clarify("faction");

        var quests = await content.GetQuestsAsync(cancellationToken);
        var zone = GetRequestedZone(question);
        var options = quests.Where(quest => quest.Dungeon is null && quest.RequiredLevel <= playerLevel && Math.Abs(quest.Level - playerLevel) <= 1
                && ForFaction(quest, factions[0]) && (zone is null || quest.Zone.Equals(zone, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(quest => Math.Abs(quest.Level - playerLevel)).ThenBy(quest => quest.Name, StringComparer.Ordinal)
            .GroupBy(quest => quest.Zone).SelectMany(group => group.Take(2)).Take(3).ToArray();
        if (options.Length == 0) return MissingEvidence();

        var lines = options.Select(quest => $"In {quest.Zone}, look for {quest.Name} from {quest.Giver} (quest level {quest.Level}).{Prerequisite(quest)}");
        return new AssistantReply("answered", $"WoWiki quest options near level {playerLevel}.\n" + string.Join('\n', lines),
            options.Select(quest => Cite("quests", quest, quest.Prerequisite is null ? ["zone", "level", "requiredLevel", "faction", "giver"]
                : ["zone", "level", "requiredLevel", "faction", "giver", "prerequisite"])).ToArray());
    }

    private static AssistantReply DescribeZone(string zone, IReadOnlyList<string> factions, IReadOnlyList<QuestRecord> quests)
    {
        var options = quests.Where(quest => quest.Zone.Equals(zone, StringComparison.OrdinalIgnoreCase)
            && (factions.Count != 1 || ForFaction(quest, factions[0]))).OrderBy(quest => quest.Level).Take(4).ToArray();
        if (options.Length == 0) return MissingEvidence();

        var lines = options.Select(quest => $"{quest.Name} from {quest.Giver} (quest level {quest.Level}, {FactionText(quest.Faction)}).{Prerequisite(quest)}");
        return new AssistantReply("answered", $"Quests WoWiki lists in {options[0].Zone}.\n" + string.Join('\n', lines),
            options.Select(quest => Cite("quests", quest, quest.Prerequisite is null ? ["zone", "level", "faction", "giver"]
                : ["zone", "level", "faction", "giver", "prerequisite"])).ToArray());
    }

    private static AssistantReply DescribeQuest(QuestRecord quest, IReadOnlyList<ItemRecord> items)
    {
        var fields = new List<string> { "zone", "level", "requiredLevel", "faction", "giver", "objective" };
        if (quest.Prerequisite is not null) fields.Add("prerequisite");
        var details = $"{quest.Name} is a level {quest.Level} quest in {quest.Zone} ({FactionText(quest.Faction)}, available from level {quest.RequiredLevel}). Start with {quest.Giver}. {quest.Objective}{Prerequisite(quest)}";
        if (quest.RewardOptions.Length > 0)
        {
            details += $" Listed item reward options: {string.Join(", ", quest.RewardOptions.Select(reward => reward.Name))}.";
            fields.Add("rewardOptions");
        }
        var sources = new List<AssistantSource> { Cite("quests", quest, fields) };
        sources.AddRange(items.Where(item => item.Acquisition?.QuestId == quest.Id
            && quest.RewardOptions.Any(reward => reward.ItemId == item.Id && reward.Name == item.Name))
            .Select(item => Cite("items", item, ["acquisition"])));
        return new AssistantReply("answered", details, sources);
    }

    private async Task<AssistantReply> DescribeItemAsync(ItemRecord item, CancellationToken cancellationToken, bool includeDungeonLocation = false)
    {
        var minimum = item.RequiredLevel == 0 ? "No listed equip-level requirement" : $"Requires level {item.RequiredLevel}";
        var details = $"{item.Name}. {item.Source}. {minimum}.";
        var sources = new List<AssistantSource> { Cite("items", item, ["source", "requiredLevel"]) };
        switch (item.Acquisition)
        {
            case { Kind: "quest-reward", QuestId: { } questId }:
                var quest = (await content.GetQuestsAsync(cancellationToken)).FirstOrDefault(record => record.Id == questId
                    && record.RewardOptions.Any(reward => reward.ItemId == item.Id && reward.Name == item.Name));
                if (quest is not null)
                {
                    details += $" The quest starts with {quest.Giver} in {quest.Zone} ({FactionText(quest.Faction)}, available from level {quest.RequiredLevel}).{Prerequisite(quest)}";
                    sources.Add(Cite("quests", quest, quest.Prerequisite is null ? ["rewardOptions", "giver", "zone", "faction", "requiredLevel"]
                        : ["rewardOptions", "giver", "zone", "faction", "requiredLevel", "prerequisite"]));
                }
                break;
            case { Kind: "boss-drop", Dungeon: { } name, Boss: { } boss }:
                var dungeon = (await content.GetDungeonsAsync(cancellationToken)).FirstOrDefault(record => record.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && record.Bosses?.Contains(boss, StringComparer.OrdinalIgnoreCase) == true);
                if (includeDungeonLocation)
                {
                    if (dungeon is null || string.IsNullOrWhiteSpace(dungeon.Location)) return MissingEvidence();
                    details += $" {dungeon.Name} is in {dungeon.Location}.";
                }
                if (dungeon is not null) sources.Add(Cite("dungeons", dungeon, includeDungeonLocation ? ["bosses", "location"] : ["bosses"]));
                break;
            case { Kind: "crafting", Materials: { Length: > 0 } materials }:
                details += $" Materials: {string.Join(", ", materials.Select(material => $"{material.Quantity} × {material.Name}"))}.";
                sources[0] = Cite("items", item, ["source", "requiredLevel", "acquisition"]);
                break;
        }

        return new AssistantReply("answered", details, sources);
    }

    private static IEnumerable<T> FindNamed<T>(string question, IReadOnlyList<T> records) where T : IGameRecord =>
        records.Where(record => Mentions(question, record.Name));

    private static bool Mentions(string question, string name) => LexicalRetriever.Rank(question,
        [new SearchDocument("name", name, [], name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : null)], 1)
        .Any(hit => hit.HasExactTitle);

    private static AssistantSource Cite(string collection, IGameRecord record, IReadOnlyList<string> fields) =>
        new($"{collection}:{record.Id}", record.Name, fields, $"/database/{collection}?record={record.Id}");

    private static string[] GetFactions(string question) => Faction.Matches(question).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static bool ForFaction(QuestRecord quest, string faction) => quest.Faction == "Both" || quest.Faction.Equals(faction, StringComparison.OrdinalIgnoreCase);
    private static string? GetRequestedZone(string question)
    {
        var match = ExplicitZone.Match(question);
        var name = match.Groups["zone"].Value.Trim();
        return name.Length == 0 || name.Equals("Classic Era", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private static string Prerequisite(QuestRecord quest) => quest.Prerequisite is null ? "" : $" Prerequisite: {quest.Prerequisite}.";
    private static string FactionText(string faction) => faction == "Both" ? "Alliance and Horde" : faction;
    private static AssistantReply MissingEvidence() => new("insufficient_evidence", "I don't have that info in the Classic Era quest and item records.", []);
}
