using System.Text.Json;
using System.Text.Json.Serialization;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.Strict,
    AllowDuplicateProperties = false
};

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("Usage: ReadinessCli --processor http://127.0.0.1:<port>/payments --merchant <export.json>");
    return 0;
}

ReadinessReport report;
if (args is ["--processor", var address, "--merchant", var file])
    report = await Run(address, file, json);
else if (args is ["--merchant", var reversedFile, "--processor", var reversedAddress])
    report = await Run(reversedAddress, reversedFile, json);
else
    report = new([new("invalid_arguments", "Supply both --processor and --merchant. See --help.")]);

Console.WriteLine(JsonSerializer.Serialize(report, json));
return report.Status == "READY" ? 0 : 1;

static async Task<ReadinessReport> Run(string address, string file, JsonSerializerOptions json)
{
    if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttp ||
        url.Host != "127.0.0.1" || url.UserInfo.Length != 0)
        return new([new("invalid_arguments", "Use an HTTP processor URL at 127.0.0.1.", Source: "processor")]);

    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 1_048_576
    };
    var (processor, processorIssue) = await ReadSource("processor", () => client.GetStringAsync(url), json);
    var (merchant, merchantIssue) = await ReadSource("merchant", () => File.ReadAllTextAsync(file), json);
    List<Issue> issues = [];
    if (processorIssue is not null) issues.Add(processorIssue);
    if (merchantIssue is not null) issues.Add(merchantIssue);

    return processor is null || merchant is null
        ? new ReadinessReport(issues)
        : Reconciliation.Compare(processor, merchant);
}

static async Task<(Snapshot?, Issue?)> ReadSource(string source, Func<Task<string>> load, JsonSerializerOptions json)
{
    try
    {
        var snapshot = JsonSerializer.Deserialize<Snapshot>(await load(), json);
        return snapshot is not null
            ? (snapshot, null)
            : (null, new("invalid_source", "The source must contain a snapshot object.", Source: source));
    }
    catch (JsonException)
    {
        return (null, new("invalid_source", "The source does not match the snapshot JSON format.", Source: source));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                  HttpRequestException or OperationCanceledException or ArgumentException)
    {
        var detail = source == "processor"
            ? "Could not read the simulated processor snapshot over HTTP."
            : "Could not read the merchant export file.";
        return (null, new("source_unavailable", detail, Source: source));
    }
}
