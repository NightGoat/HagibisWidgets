# Hagibis Widgets development guidelines

Before implementing each feature or behavior change, assess its value, security risks, and resource usage. Trace what the application will do at startup, during normal operation, in the background, while its window is hidden, and after the feature is disabled. For small changes, keep the assessment brief and cover the relevant points.

## Security and data

- Identify what data the feature reads, stores, and sends, who can access it, and which permissions it needs. Use the least privilege and narrowest OAuth scopes that support the feature. Store secrets securely and keep them out of logs, test artifacts, and Git.
- Check the sources of files, network responses, and interprocess communication (IPC) messages. Validate inputs, bound their size, and verify the identity of recipients before sending secrets. Before adding a dependency, check its provenance and known vulnerabilities and consider whether existing code can meet the need.
- Weigh the feature's value against additional permissions, access to personal data, and ongoing background activity. If the risk is significant, explain it and propose a lower-risk option before implementation. Ask the user to decide when the feature requires new administrator privileges, broader account access, or transmission of personal data.

## Local and network resource usage

- For background work, identify what starts it, how often it runs, how many operations can run concurrently, and what stops it. Assess the relevant impact on CPU, memory, GPU, disk, battery, and network usage.
- Prefer events to polling where practical. Reuse existing data and connections, and cache results where appropriate. Limit concurrency and refresh frequency, redraw only changed areas, and release resources when the feature is disabled. Continue work while the window is hidden only when the feature requires it.
- For external requests, identify the destinations, expected request frequency and data volume, and behavior during outages or rate limiting. Set timeouts and response size limits where applicable. Keep regular refreshes separate from retries, use capped backoff after failures, and honor `Retry-After` when supplied.

## Verification and reporting

- Test normal operation and material failure cases, including disabling the feature, service outages, and denied permissions where relevant. Verify that existing widget behavior still works.
- When a change affects background work or network usage, measure the affected resources before and after under comparable conditions where practical. Report startup and steady-state behavior separately. For network traffic, check request counts, destinations, and data volume. Run long enough to observe the relevant intervals or state which intervals the measurement did not cover.
- In the final response, summarize material risks, mitigations, tests, and measurements. Distinguish observed results from estimates based on code inspection. State which scenarios you could not verify.
