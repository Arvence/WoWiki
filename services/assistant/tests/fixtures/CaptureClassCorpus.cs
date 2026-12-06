#:project ../../src/WoWiki.Assistant.Api/WoWiki.Assistant.Api.csproj
#:property AssemblyName=WoWiki.Assistant.CorpusCapture
#:property PublishAot=false

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using WoWiki.Assistant.Api;

if (args.Length != 2 || !AssistantOptions.IsBaseAddress(args[0]) || !new Uri(args[0]).IsLoopback)
{
    Console.Error.WriteLine("Usage: CaptureClassCorpus <loopback backend origin> <new output file>");
    return 1;
}

using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
{
    BaseAddress = new Uri(args[0]),
    Timeout = TimeSpan.FromSeconds(5),
};

var records = await new ClassContentClient(client).GetClassesAsync(CancellationToken.None);
var expectedNames = new[] { "Warrior", "Mage", "Priest", "Paladin", "Hunter", "Shaman", "Druid", "Rogue", "Warlock" };
if (!records.Select(record => record.Id).SequenceEqual(Enumerable.Range(1, expectedNames.Length).Select(number => number.ToString(CultureInfo.InvariantCulture)))
    || !records.Select(record => record.Name).SequenceEqual(expectedNames))
{
    throw new InvalidDataException("Expected the nine starter classes from a freshly seeded database.");
}

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, NewLine = "\n" };
await using var output = File.Open(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.None);
var data = JsonSerializer.SerializeToUtf8Bytes(records, options);
await output.WriteAsync(data);
Console.WriteLine($"{records.Count} records. SHA-256 {Convert.ToHexStringLower(SHA256.HashData(data))}");
return 0;
