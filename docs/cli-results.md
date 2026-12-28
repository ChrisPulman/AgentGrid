# Validated task results

Use a completed task's main answer as a JSON result with a local schema.

```powershell
agentgrid-node task result --id <task-uuid> --schema result-schema.json
```

The command connects with the existing pinned host credentials, replays retained answer events and waits for an ordered confirmation. It reads the main lane only. A successful response contains `taskId`, `type` equal to `result` and a JSON `value`. The command does not submit another turn or answer approvals. Retrying is read-only.

The answer must be one complete JSON value. Markdown fences, prose, duplicate object keys, malformed JSON, a missing answer and results that exceed 1 MiB fail validation. Completed results alone are eligible. Active, queued, failed and cancelled tasks return `incomplete_result` with exit code 7. An approval wait returns exit code 6. An unknown task returns 5. A schema mismatch returns `invalid_result` with exit code 7 and omits the answer. Connection and credential failures retain the task command's existing machine-readable errors.

Schemas are bounded to 64 KiB and 32 nested schemas. Supported assertions are boolean schemas, a single `type`, `properties`, `required`, `additionalProperties` as a boolean or schema, homogeneous `items`, `enum`, `const`, `minimum`, `maximum`, `minItems`, `maxItems`, `minLength` and `maxLength`. String lengths count Unicode scalar values. Integer checks and numeric bounds use the decimal range supported by .NET. Decimal assertions outside that range are rejected or fail validation. The metadata fields `title`, `description` and the HTTPS 2020-12 or 2019-09 `$schema` declarations are accepted. Every unsupported keyword, including `$ref`, composition, patterns and formats, produces a usage error before connecting. No external schema is fetched.

For example, require a nonnegative count and reject extra properties.

```json
{
  "type": "object",
  "properties": { "count": { "type": "integer", "minimum": 0 } },
  "required": ["count"],
  "additionalProperties": false
}
```

The schema validates the output shape. It does not establish the factual correctness of the agent's answer. If host retention no longer contains the complete answer, the client cannot reconstruct it and validation fails.
