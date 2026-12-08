using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

internal sealed record Snapshot(int SchemaVersion, DateOnly? BusinessDate, string? Currency, PaymentRow?[]? Transactions);
internal sealed record PaymentRow(string? Reference, string? OrderId, string? Type, long? AmountMinor);
internal sealed record Issue(string Code, string Detail, string? Source = null, string? Reference = null,
    string? ProcessorOrderId = null, string? MerchantOrderId = null);
internal sealed record OrderTotal(string OrderId, long ProcessorNetMinor, long MerchantNetMinor);

internal sealed record ReadinessReport(
    [property: JsonPropertyOrder(3)] IReadOnlyList<Issue> Issues,
    DateOnly? BusinessDate = null,
    string? Currency = null,
    long? ProcessorNetMinor = null,
    long? MerchantNetMinor = null,
    bool? AggregatesMatch = null,
    IReadOnlyList<OrderTotal>? Orders = null)
{
    [JsonPropertyOrder(-3)] public int SchemaVersion => 1;
    [JsonPropertyOrder(-2)] public string Status => Issues.Count == 0 ? "READY" : "BLOCKED";
    [JsonPropertyOrder(-1)] public string Scope => "synthetic";
}

internal static class Reconciliation
{
    private sealed record Payment(string Reference, string OrderId, string Type, long AmountMinor)
    {
        public long NetMinor => Type == "capture" ? AmountMinor : -AmountMinor;
    }

    public static ReadinessReport Compare(Snapshot processor, Snapshot merchant)
    {
        List<Issue> issues = [];
        var processorRows = Validate(processor, "processor", issues);
        var merchantRows = Validate(merchant, "merchant", issues);
        if (issues.Count != 0) return new(issues);
        if (processor.BusinessDate != merchant.BusinessDate)
            return new([new("business_date_mismatch", "Compare snapshots for the same business date.")]);

        foreach (var reference in processorRows.Keys.Union(merchantRows.Keys).Order(StringComparer.Ordinal))
        {
            var expected = processorRows.GetValueOrDefault(reference);
            var actual = merchantRows.GetValueOrDefault(reference);
            if (expected is null || actual is null)
            {
                var source = expected is null ? "processor" : "merchant";
                issues.Add(new("missing_transaction", $"Reference {reference} is absent from the {source} snapshot.",
                    source, reference, expected?.OrderId, actual?.OrderId));
                continue;
            }

            if (expected.OrderId != actual.OrderId)
                issues.Add(new("order_mismatch",
                    $"Reference {reference} belongs on {expected.OrderId} and is posted to {actual.OrderId} in the merchant export.",
                    Reference: reference, ProcessorOrderId: expected.OrderId, MerchantOrderId: actual.OrderId));
            if (expected.Type != actual.Type)
                issues.Add(new("type_mismatch", $"Expected type {expected.Type}, found {actual.Type}.", Reference: reference));
            if (expected.AmountMinor != actual.AmountMinor)
                issues.Add(new("amount_mismatch",
                    FormattableString.Invariant($"Expected {expected.AmountMinor} cents, found {actual.AmountMinor} cents."),
                    Reference: reference));
        }

        try
        {
            var processorOrders = TotalsByOrder(processorRows.Values);
            var merchantOrders = TotalsByOrder(merchantRows.Values);
            var orders = processorOrders.Keys.Union(merchantOrders.Keys).Order(StringComparer.Ordinal)
                .Select(id => new OrderTotal(id, processorOrders.GetValueOrDefault(id), merchantOrders.GetValueOrDefault(id)))
                .ToArray();
            var processorNet = orders.Sum(order => order.ProcessorNetMinor);
            var merchantNet = orders.Sum(order => order.MerchantNetMinor);
            return new(issues, processor.BusinessDate, processor.Currency, processorNet, merchantNet,
                processorNet == merchantNet, orders);
        }
        catch (OverflowException)
        {
            issues.Add(new("amount_overflow", "The transaction totals exceed the supported integer range."));
            return new(issues);
        }
    }

    private static Dictionary<string, Payment> Validate(Snapshot snapshot, string source, List<Issue> issues)
    {
        Dictionary<string, Payment> records = new(StringComparer.Ordinal);
        if (snapshot.SchemaVersion != 1 || snapshot.BusinessDate is null || snapshot.Currency != "AUD" ||
            snapshot.Transactions is not { Length: > 0 })
        {
            issues.Add(new("invalid_snapshot", "Supply version 1, a business date, AUD and at least one transaction.", Source: source));
            return records;
        }

        var issueCount = issues.Count;
        foreach (var row in snapshot.Transactions)
        {
            if (row is null || !IsId(row.Reference) || row.Type is not ("capture" or "refund") || row.AmountMinor is not > 0)
            {
                issues.Add(new("invalid_transaction", "A row needs a reference, a capture or refund type and a positive amount in cents.",
                    Source: source, Reference: IsId(row?.Reference) ? row!.Reference : null));
                continue;
            }

            if (!IsId(row.OrderId))
            {
                issues.Add(new("missing_order_reference", "The transaction requires a valid orderId.", source, row.Reference));
                continue;
            }

            var payment = new Payment(row.Reference!, row.OrderId!, row.Type, row.AmountMinor.Value);
            if (!records.TryAdd(payment.Reference, payment))
                issues.Add(new("duplicate_reference", "Each reference must occur once in the snapshot.", source, payment.Reference));
        }

        if (issues.Count == issueCount)
        {
            var capturedOrders = records.Values.Where(row => row.Type == "capture").Select(row => row.OrderId).ToHashSet();
            foreach (var refund in records.Values.Where(row => row.Type == "refund"))
                if (!capturedOrders.Contains(refund.OrderId))
                    issues.Add(new("missing_order_reference", $"The refund has no capture for {refund.OrderId} in this snapshot.",
                        source, refund.Reference));
        }
        return records;
    }

    private static bool IsId(string? value) => value is not null &&
        Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z", RegexOptions.CultureInvariant);

    private static Dictionary<string, long> TotalsByOrder(IEnumerable<Payment> rows) => rows
        .GroupBy(row => row.OrderId, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Sum(row => row.NetMinor), StringComparer.Ordinal);
}
