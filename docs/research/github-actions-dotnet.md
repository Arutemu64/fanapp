# GitHub-hosted CI for .NET Batch 1

Use the first pull request to validate the [foundation job](../../.github/workflows/ci.yml).
GitHub tests the proposed merge by default. A push to `main` checks the merged code.
For a manual run on a selected ref, the Actions UI needs the workflow on the
default branch. See [GitHub's workflow events](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#workflow_dispatch).

**Merge policy.** [CI success](../../.github/workflows/ci.yml) depends on the
.NET foundation job. A failed or cancelled foundation job blocks the required
check without changing branch rules.
Keep the PR trigger unfiltered if required. GitHub leaves [checks pending](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/collaborating-on-repositories-with-code-quality-features/troubleshooting-required-status-checks#handling-skipped-but-required-checks)
when path filters skip a workflow.

**Runner.** GitHub's [Ubuntu image](https://github.com/actions/runner-images/blob/main/images/ubuntu/Ubuntu2404-Readme.md)
includes Docker Engine and Compose. The hosted Linux job can run Release tests,
check EF migrations, start the Compose stack and probe `/config` on localhost.

**Cost.** Each PR update and push to `main` starts a separate job with a
15-minute timeout. [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions)
is free for standard hosted runners in public repositories. Private repositories
use the owner's monthly allowance, then incur charges if spending is enabled.

## Repository checks on 2026-12-16

[Run 6164](https://github.com/Arutemu64/fanapp/actions/runs/49706050706) passed
on `main` at `a71d395`. The .NET workflow existed only in the working tree.
The [active rules for main](https://api.github.com/repos/Arutemu64/fanapp/rules/branches/main)
required `CI success` and `Validate PR title`, with zero required approvals.
The [Batch 1 plan](../../backend-dotnet/PLAN.md#9-implementation-batches)
separately requires an independent model review.

Checkout disables credential persistence to address the
[zizmor finding](https://docs.zizmor.sh/audits/#artipacked).
Verify the frontend separately. The workflow calls the API directly with curl.
