# Partner Payment Readiness Kit

A fictional retailer is preparing to launch a payments integration. The processor and merchant both report A$175.00 net, but the merchant posts a partial refund to the wrong order. The readiness CLI identifies that mismatch and blocks sign-off on the synthetic checks.

The simulated processor is an ASP.NET Core Minimal API. The .NET 10 CLI reads its local HTTP snapshot and one merchant JSON export. It compares each transaction by processor reference and emits JSON to standard output. It runs locally without credentials, a database, or a payment provider account.

## Run locally

Install the .NET 10 SDK and run from the checkout root.

```sh
dotnet build src/ProcessorApi/ProcessorApi.csproj
dotnet build src/ReadinessCli/ReadinessCli.csproj
dotnet run --project src/ProcessorApi/ProcessorApi.csproj --no-build -- --urls http://127.0.0.1:5096
```

Leave the API running and use the commands in the [two-minute walkthrough](docs/walkthrough.md) from a second terminal. The repo includes the [blocked result](results/blocked.json), the [ready result](results/ready.json), and a [go-live checklist](docs/go-live-checklist.md).

## Snapshot and outcome

Each fixture uses schema version 1, one business date, and AUD. Transaction rows contain `reference`, `orderId`, `type` and `amountMinor`. References are shared across the two exports and unique within each export. IDs and references are case-sensitive. Captures and refunds both use positive integer cents. Refunds subtract from the net and must have an order with a capture in the same snapshot.

The CLI emits `BLOCKED` and exits `1` for mismatched records or incomplete evidence. When either source cannot be validated, it reports the failure without emitting totals based on partial inputs. It emits `READY` and exits `0` when the synthetic checks pass. Actual launch approval stays with the operator.

## Run the tests

```sh
dotnet test --project tests/Readiness.Tests/Readiness.Tests.csproj --configuration Release
```

xUnit starts the real API on an ephemeral loopback port and invokes the built CLI as a subprocess. The suite checks the two fixtures, missing sources, and missing order references. GitHub Actions runs the same suite. The sample JSON results are checked against the CLI output.
