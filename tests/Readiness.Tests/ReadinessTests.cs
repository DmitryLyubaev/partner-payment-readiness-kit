using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;

public sealed class ReadinessTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Theory]
    [InlineData("merchant-broken.json", "blocked.json", "BLOCKED", 1)]
    [InlineData("merchant-corrected.json", "ready.json", "READY", 0)]
    public async Task UsesTheSameCheckWhenBothDayTotalsMatch(string name, string example, string status, int exitCode)
    {
        await using var api = await RunningProcessor.Start();
        using var result = await RunCli(api.SnapshotUrl, Fixture(name), exitCode);
        var report = result.RootElement;
        using var sample = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "results", example), Cancellation));
        Assert.True(JsonElement.DeepEquals(sample.RootElement, report), "The saved example differs from the CLI report.");
        Assert.Equal(1, report.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(status, report.GetProperty("status").GetString());
        Assert.Equal("AUD", report.GetProperty("currency").GetString());
        Assert.True(report.GetProperty("aggregatesMatch").GetBoolean());
        Assert.Equal(17500, report.GetProperty("processorNetMinor").GetInt64());
        Assert.Equal(17500, report.GetProperty("merchantNetMinor").GetInt64());
        var orders = report.GetProperty("orders").EnumerateArray().ToDictionary(
            row => row.GetProperty("orderId").GetString()!);
        Assert.Equal(7500, orders["ORDER-A"].GetProperty("processorNetMinor").GetInt64());
        Assert.Equal(10000, orders["ORDER-B"].GetProperty("processorNetMinor").GetInt64());
        var issues = report.GetProperty("issues").EnumerateArray();
        if (status == "READY")
        {
            Assert.Empty(issues);
            Assert.Equal(7500, orders["ORDER-A"].GetProperty("merchantNetMinor").GetInt64());
            Assert.Equal(10000, orders["ORDER-B"].GetProperty("merchantNetMinor").GetInt64());
            return;
        }
        var issue = Assert.Single(issues);
        Assert.Equal("order_mismatch", issue.GetProperty("code").GetString());
        Assert.Equal("REF-01", issue.GetProperty("reference").GetString());
        Assert.Equal("ORDER-A", issue.GetProperty("processorOrderId").GetString());
        Assert.Equal("ORDER-B", issue.GetProperty("merchantOrderId").GetString());
        Assert.Equal(10000, orders["ORDER-A"].GetProperty("merchantNetMinor").GetInt64());
        Assert.Equal(7500, orders["ORDER-B"].GetProperty("merchantNetMinor").GetInt64());
    }

    [Theory]
    [InlineData("processor")]
    [InlineData("merchant")]
    public async Task MissingSourceBlocksWithTheSourceName(string source)
    {
        await using var api = await RunningProcessor.Start();
        var url = source == "processor" ? api.Origin + "/unavailable" : api.SnapshotUrl;
        var file = Fixture(source == "merchant" ? "absent.json" : "merchant-corrected.json");
        using var result = await RunCli(url, file, 1);
        var issue = ReadBlockedIssue(result, "source_unavailable");
        Assert.Equal(source, issue.GetProperty("source").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ORDER-MISSING")]
    public async Task MissingOrderReferenceBlocks(string? order)
    {
        await using var api = await RunningProcessor.Start();
        var json = JsonNode.Parse(await File.ReadAllTextAsync(Fixture("merchant-corrected.json"), Cancellation))!;
        var refund = json["transactions"]![2]!.AsObject();
        if (order is null) refund.Remove("orderId");
        else refund["orderId"] = order;
        using var result = await RunWithMerchantJson(api.SnapshotUrl, json);
        var issue = ReadBlockedIssue(result, "missing_order_reference");
        Assert.Equal("merchant", issue.GetProperty("source").GetString());
        Assert.Equal("REF-01", issue.GetProperty("reference").GetString());
    }

    [Fact]
    public async Task RejectsFractionalMinorUnits()
    {
        await using var api = await RunningProcessor.Start();
        var json = JsonNode.Parse(await File.ReadAllTextAsync(Fixture("merchant-corrected.json"), Cancellation))!;
        json["transactions"]![2]!["amountMinor"] = 2500.5m;
        using var result = await RunWithMerchantJson(api.SnapshotUrl, json);
        var issue = ReadBlockedIssue(result, "invalid_source");
        Assert.Equal("merchant", issue.GetProperty("source").GetString());
    }

    private static async Task<JsonDocument> RunWithMerchantJson(string url, JsonNode json)
    {
        var file = Path.Combine(Path.GetTempPath(), $"payment-readiness-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(file, json.ToJsonString(), Cancellation);
            return await RunCli(url, file, 1);
        }
        finally { File.Delete(file); }
    }

    private static JsonElement ReadBlockedIssue(JsonDocument result, string code)
    {
        Assert.Equal("BLOCKED", result.RootElement.GetProperty("status").GetString());
        var issue = Assert.Single(result.RootElement.GetProperty("issues").EnumerateArray());
        Assert.Equal(code, issue.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(issue.GetProperty("detail").GetString()));
        return issue;
    }

    private static async Task<JsonDocument> RunCli(string url, string file, int expectedExit)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { Path.Combine(AppContext.BaseDirectory, "ReadinessCli.dll"),
                     "--processor", url, "--merchant", file })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(Cancellation);
            var error = process.StandardError.ReadToEndAsync(Cancellation);
            await process.WaitForExitAsync(Cancellation).WaitAsync(TimeSpan.FromSeconds(15), Cancellation);
            Assert.True(process.ExitCode == expectedExit,
                $"Expected exit {expectedExit}, got {process.ExitCode}. {await output} {await error}");
            Assert.Equal("", await error);
            return JsonDocument.Parse(await output);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private sealed class RunningProcessor(WebApplication app) : IAsyncDisposable
    {
        public string Origin => app.Urls.Single();
        public string SnapshotUrl => Origin + "/payments";

        public static async Task<RunningProcessor> Start()
        {
            var app = ProcessorApp.Build(["--urls", "http://127.0.0.1:0", "--Logging:LogLevel:Default", "Warning"]);
            await app.StartAsync(Cancellation);
            return new RunningProcessor(app);
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
