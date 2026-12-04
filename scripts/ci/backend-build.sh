#!/usr/bin/env bash
# Builds the backend and fails if the build fails or if the warning count is above the baseline.
set -euo pipefail

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
baseline="$(node -p "require('$repo_root/scripts/ci/baselines.json').backendBuildWarnings")"

log="$(mktemp)"
if ! dotnet build "$repo_root/backend/ERP.Warehouse.Api.csproj" --no-incremental -nologo -clp:Summary 2>&1 | tee "$log"; then
  echo "::error::Backend build failed."
  exit 1
fi

# The summary line looks like "    5 Warning(s)".
warnings="$(grep -E '^[[:space:]]*[0-9]+ Warning\(s\)' "$log" | tail -1 | awk '{print $1}')"
if [[ -z "$warnings" ]]; then
  echo "::error::Could not read the warning count from the build output."
  exit 1
fi

echo "Backend build warnings: $warnings (baseline $baseline)"
if (( warnings > baseline )); then
  echo "::error::Backend build warnings rose from $baseline to $warnings. Fix the new warnings; do not suppress them."
  exit 1
fi
if (( warnings < baseline )); then
  echo "::notice::Backend build warnings dropped to $warnings. Lower backendBuildWarnings in scripts/ci/baselines.json to $warnings in this PR."
fi
