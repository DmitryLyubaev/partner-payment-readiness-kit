# Go-live checklist

Use this page to hand back the result of the simulated reconciliation. The operator owns the launch decision.

| Check | Evidence to retain |
| --- | --- |
| Confirm scope | Record the business date, currency and fixture versions. Verify that both snapshots cover the same synthetic day. |
| Verify the source data | Confirm that both the processor snapshot and merchant export are readable, and every transaction has the expected processor reference and order ID. Resolve any missing evidence before rerunning. |
| Review the blocked result | Save the JSON and exit code. Record the refund reference, its processor order, its merchant order and both per-order nets. Record the mismatch even when the day totals agree. |
| Verify the correction | Rerun the same CLI with the corrected merchant export and the same processor snapshot. Retain the JSON, the exit code and the matching per-order totals. |
| Record the operator decision | Bring the blocked and corrected evidence to the operator. Record the reviewer, date and decision in the launch record. `READY` means the synthetic checks passed. |

For the sample handover, compare the [blocked report](../results/blocked.json) with the [ready report](../results/ready.json). The [walkthrough](walkthrough.md) shows how to reproduce both reports.
