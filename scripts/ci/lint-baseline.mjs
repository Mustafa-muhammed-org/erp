#!/usr/bin/env node
// Runs oxlint on web-dashboard and fails if errors or warnings are above the baseline.
// Usage: node scripts/ci/lint-baseline.mjs   (from the repository root, after `npm ci` in web-dashboard)
import { spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const baselines = JSON.parse(readFileSync(join(repoRoot, 'scripts/ci/baselines.json'), 'utf8'));
const dashboard = join(repoRoot, 'web-dashboard');

// oxlint exits non-zero when there are errors; the JSON on stdout is what we read.
const run = spawnSync('npx', ['--no-install', 'oxlint', '-f', 'json'], {
  cwd: dashboard,
  encoding: 'utf8',
  maxBuffer: 64 * 1024 * 1024,
});

let report;
try {
  report = JSON.parse(run.stdout);
} catch {
  console.error(run.stdout?.slice(0, 2000));
  console.error(run.stderr?.slice(0, 2000));
  console.error('::error::Could not parse oxlint JSON output. Is oxlint installed (npm ci in web-dashboard)?');
  process.exit(1);
}

const diagnostics = report.diagnostics ?? [];
const errors = diagnostics.filter(d => d.severity === 'error').length;
const warnings = diagnostics.filter(d => d.severity === 'warning').length;

console.log(`Dashboard lint: ${errors} errors (baseline ${baselines.dashboardLintErrors}), ${warnings} warnings (baseline ${baselines.dashboardLintWarnings})`);

let failed = false;
if (errors > baselines.dashboardLintErrors) {
  console.log(`::error::Dashboard lint errors rose from ${baselines.dashboardLintErrors} to ${errors}. Fix them; do not disable rules.`);
  failed = true;
}
if (warnings > baselines.dashboardLintWarnings) {
  console.log(`::error::Dashboard lint warnings rose from ${baselines.dashboardLintWarnings} to ${warnings}. Fix them; do not disable rules.`);
  failed = true;
}
if (failed) {
  // Show the errors so the author can find new ones quickly.
  for (const d of diagnostics.filter(x => x.severity === 'error').slice(0, 50)) {
    const line = d.labels?.[0]?.span?.line ?? 1;
    console.log(`  ${d.filename}:${line} ${d.code} ${d.message}`);
  }
  process.exit(1);
}
if (errors < baselines.dashboardLintErrors || warnings < baselines.dashboardLintWarnings) {
  console.log(`::notice::Lint improved. Lower the dashboard baselines in scripts/ci/baselines.json to ${errors} errors / ${warnings} warnings in this PR.`);
}
