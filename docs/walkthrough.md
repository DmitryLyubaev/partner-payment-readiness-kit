# Two-minute walkthrough

Before the demo, [build the projects and start the simulated processor](../README.md#run-locally). Keep the API running. Open another terminal in the repo root.

## 0:00 - Reproduce the block

```sh
dotnet run --project src/ReadinessCli/ReadinessCli.csproj --no-build -- --processor http://127.0.0.1:5096/payments --merchant fixtures/merchant-broken.json
```

Both daily nets are `17500` cents, or A$175.00. The output says `BLOCKED` and the command exits `1`. Under `issues`, show that refund `REF-01` belongs on `ORDER-A` at the processor and is posted to `ORDER-B` in the merchant export. The `orders` entries show the balances swapped by A$25.00. [Blocked result](../results/blocked.json)

## 0:50 - Verify the corrected export

```sh
dotnet run --project src/ReadinessCli/ReadinessCli.csproj --no-build -- --processor http://127.0.0.1:5096/payments --merchant fixtures/merchant-corrected.json
```

The same check returns `READY` and exits `0`. Both views now show A$75.00 for `ORDER-A` and A$100.00 for `ORDER-B`. The daily total remains A$175.00. [Ready result](../results/ready.json)

Read the last exit code immediately after each command with `$LASTEXITCODE` in PowerShell or `echo $?` in a POSIX shell.

## 1:30 - Hand back the evidence

Share the two JSON reports. Point out the business date, refund reference and original mismatch, then show the corrected per-order totals. Use the [go-live checklist](go-live-checklist.md) to record the operator's decision. The reports describe synthetic evidence.
