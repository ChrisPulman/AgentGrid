# Fleet usage and quotas

Open **Settings → General → Fleet usage and quotas**. Refresh to read the latest retained conversations and the most recent account observations from this Master. Filtering matches projects, hosts, installations, agents and requested models. Choose a UTC year for an annual breakdown, or group by month. The CSV button exports the visible rows to a new file.

## How to read the numbers

- Each physical attempt is counted once by run ID across repeated reports, handovers and copied histories. A retry with a different run ID consumes its own tokens. The start time determines the UTC year and month.
- Reports cover retained structured task history. Deleting the last retained copy removes its contribution. Older free-text summaries have no reliable per-model attribution and are counted separately. New reports require updated orchestrators. Providers can omit usage, cache counts or both.
- A missing report contributes no measured tokens. Compare the run count with the report count. The cache hit rate divides known cache reads by input tokens for attempts with cache measurements. Missing cache data stays visible.
- The reported model is the one requested by the task. Provider defaults without a concrete model remain unpriced. Configured prices recalculate the entire selected history. Estimates cover priced reports only. They are independent of budget enforcement and exclude provider billing adjustments, taxes, credits and subscription fees.

## Configure prices and shared accounts

Use **Prices and pools**. The example below prices one model and maps two installations to one shared quota. Replace the sample identifiers with values from **Shared quotas**. Save to store the configuration in the Master's `reporting.json`. Never put credentials in this file.

```json
{
  "rates": [
    { "model": "small", "input": 1, "output": 4, "cached": 0.25 }
  ],
  "pools": [
    { "hostId": "11111111-1111-1111-1111-111111111111", "installationId": "work", "poolId": "team" },
    { "hostId": "22222222-2222-2222-2222-222222222222", "installationId": "work", "poolId": "team" }
  ]
}
```

Rates are USD per million tokens. Multiply uncached input, cached input and output by their respective rates, add them and divide by one million. Missing cache measurements use the full input rate. Explicit zero rates are valid.

## External quota observations

Import a local JSON array under **Shared quotas**. A successful import replaces external observations for this window. The file limit is 1 MiB and 4,096 observations. Enter an ISO 8601 observation time and the exact pool and window names used by the provider. Use a percentage or a used amount and limit in matching units.

```json
[
  {
    "poolId": "team",
    "window": "weekly",
    "provider": "Codex",
    "source": "Team capacity report",
    "observedAt": "2026-12-28T09:00:00Z",
    "resetsAt": "2027-01-01T00:00:00Z",
    "usedPercent": 42
  }
]
```

The latest observation for each pool and window represents the account. Windows remain independent. Installations default to separate pools until mapped. A shared quota never combines distinct runs into a single run. Observations older than 15 minutes, offline reports, future timestamps and expired windows indicate stale data. Partial observations can omit limits or usage. The report does not change scheduling or override account state.

## Headless export

Run the Master executable with a new destination path. The export reads the last saved Master profile and does not launch the GUI or a node. Use the same `AGENTGRID_HOME` as the Master. The optional second argument selects a year or `all`. The optional third argument enables monthly grouping.

```text
AgentGrid --usage-export annual.csv
AgentGrid --usage-export months.csv 2026 monthly
AgentGrid --usage-export history.csv all monthly
```

Exit code 0 means success, 1 indicates a profile or file error, and 2 indicates invalid arguments. CSV contains installation identifiers, host and project names, token counts, reporting coverage and estimated costs. Review it before sharing. Existing files are never overwritten.
