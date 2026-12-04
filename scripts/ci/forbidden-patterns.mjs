#!/usr/bin/env node
// Checks only the lines a change ADDS for patterns that AGENTS.md forbids.
// Existing legacy code is not flagged; new code must not repeat it.
//
// Usage: node scripts/ci/forbidden-patterns.mjs <base-ref> [head-ref]
//   e.g. node scripts/ci/forbidden-patterns.mjs origin/main HEAD
//
// "error" rules fail the check. "warning" rules are reported as annotations for the reviewer.
import { execFileSync } from 'node:child_process';

const [base, head = 'HEAD'] = process.argv.slice(2);
if (!base) {
  console.error('Usage: node scripts/ci/forbidden-patterns.mjs <base-ref> [head-ref]');
  process.exit(2);
}

// Only application source is checked. Docs and skills contain these patterns as examples.
const SOURCE_PREFIXES = ['backend/', 'web-dashboard/src/', 'mobile-app/lib/', 'desktop-host/', 'desktop-electron/main.js'];
const IGNORED = [/\/node_modules\//, /\/(bin|obj|dist|app-dist)\//, /\.min\.js$/];

const isTs = f => /\.(ts|tsx|js|jsx|mjs)$/.test(f);
const isTsx = f => /\.(tsx|jsx)$/.test(f);
const isCs = f => /\.cs$/.test(f);
const isDart = f => /\.dart$/.test(f);
const isCode = f => isTs(f) || isCs(f) || isDart(f);

const RULES = [
  // Hidden failures
  { id: 'empty-catch', level: 'error', applies: isCode,
    re: /\bcatch\s*(\([^)]*\))?\s*\{\s*\}/,
    msg: 'Empty catch block. Handle the error (show it, translate it to an error code) or let it propagate. See root-cause-debugging.' },
  { id: 'noop-promise-catch', level: 'error', applies: isTs,
    re: /\.catch\(\s*(\(\s*\w*\s*\)|\w+)\s*=>\s*(\{\s*\}|null|undefined|void 0)\s*\)/,
    msg: 'Promise error swallowed with a no-op .catch(). Show the error to the user. (`res.json().catch(() => null)` on a response you then check is the only accepted form.)',
    allow: /\.json\(\)\.catch\(\s*\(\s*\)\s*=>\s*null\s*\)/ },
  { id: 'clamp-hides-shortage', level: 'error', applies: isCs,
    re: /Math\.Max\(\s*0(\.0)?m?\s*,/,
    msg: 'Math.Max(0, …) hides negative stock or balances. Reject the operation instead. See inventory-warehouse.' },
  // Type and lint suppression
  { id: 'ts-suppression', level: 'error', applies: isTs,
    re: /@ts-(ignore|nocheck)\b/,
    msg: 'TypeScript suppression. Fix the type instead.' },
  { id: 'lint-suppression', level: 'error', applies: isTs,
    re: /(eslint|oxlint)-disable/,
    msg: 'Lint suppression. Fix the code instead.' },
  { id: 'cs-suppression', level: 'error', applies: isCs,
    re: /#pragma\s+warning\s+disable/,
    msg: 'Warning suppression. Fix the warning instead.' },
  // Security
  { id: 'identity-header', level: 'error', applies: f => isTs(f) || isDart(f),
    re: /X-(Platform-SuperAdmin|Tenant-Id|Tenant-Slug)/,
    msg: 'Identity headers must not be sent by clients. Tenant and role come from the JWT only (finding S2). See tenancy-auth-security.' },
  { id: 'private-key', level: 'error', applies: () => true,
    re: /-----BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY-----/,
    msg: 'Private key in the repository. Remove it and rotate the key.' },
  { id: 'google-api-key', level: 'error', applies: () => true,
    re: /AIza[0-9A-Za-z_\-]{35}/,
    msg: 'Google API key in the repository. Remove it and rotate the key.' },
  { id: 'hardcoded-credential', level: 'error', applies: isCode,
    re: /\b(password|passwd|secret|api[_-]?key|signing[_-]?key|jwt[_-]?secret)\b\s*[:=]\s*["'`][^"'`\s]{3,}["'`]/i,
    msg: 'Hardcoded credential or secret. Use configuration / environment variables. See tenancy-auth-security.' },
  { id: 'credential-comparison', level: 'error', applies: isCode,
    re: /\b(password|passwd|pwd|pin|passcode)\w*\s*[!=]==?\s*["'`][^"'`]+["'`]|["'`][^"'`]+["'`]\s*[!=]==?\s*\b(password|passwd|pwd|pin|passcode)\w*/i,
    msg: 'Password or PIN compared with a fixed value (a built-in bypass, like commit 07a4f2f "always allow password 123"). Verify against the stored hash on the server.' },
  { id: 'client-ai-key', level: 'error', applies: isTs,
    re: /VITE_[A-Z_]*(KEY|SECRET|TOKEN)/,
    msg: 'VITE_* values are embedded in the public bundle. Keep keys on the server. See ai-features.' },
  { id: 'allow-anonymous', level: 'warning', applies: isCs,
    re: /\[AllowAnonymous\]/,
    msg: 'New anonymous endpoint. It must be intentional, rate-limited and named in the PR description.' },
  { id: 'exception-message', level: 'warning', applies: f => isCs(f) && f.includes('/Controllers/'),
    re: /\bex\.Message\b/,
    msg: 'Do not return exception messages to clients. Log the exception and return an ERR_ code.' },
  // Data
  { id: 'local-business-data', level: 'warning', applies: f => isTs(f) && f.startsWith('web-dashboard/'),
    re: /localStorage\.setItem\(/,
    msg: 'New localStorage write. Only auth token and UI preferences are allowed; business data belongs on the server. See web-dashboard.' },
  { id: 'random-document-number', level: 'warning', applies: isCs,
    re: /Random\.Shared\.Next\(/,
    msg: 'Random numbers for document numbering collide. Use a per-tenant counter under lock.' },
  // Design and text
  { id: 'hardcoded-hex-color', level: 'warning', applies: isTsx,
    re: /\b(bg|text|border|from|via|to|ring|fill|stroke|shadow)-\[#[0-9a-fA-F]{3,8}\]/,
    msg: 'Hardcoded hex color. Use design tokens (bg-primary, indigo-* brand scale). See design-system.' },
  { id: 'inline-language-ternary', level: 'warning', applies: isTsx,
    re: /\bisAr\s*\?\s*['"`]/,
    allow: /\bisAr\s*\?\s*['"`](ar|en|rtl|ltr|right|left|start|end)['"`]\s*:\s*['"`](ar|en|rtl|ltr|right|left|start|end)['"`]/,
    msg: 'Inline isAr ? "…" : "…" text. Use translation keys in ar and en. See i18n-errors.' },
  { id: 'any-type', level: 'warning', applies: isTs,
    re: /:\s*any\b|\bas any\b/,
    msg: 'New `any`. Type the value.' },
];

function git(args) {
  return execFileSync('git', args, { encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 });
}

const files = git(['diff', '--name-only', '--diff-filter=AM', `${base}...${head}`])
  .split('\n')
  .filter(Boolean)
  .filter(f => SOURCE_PREFIXES.some(p => f.startsWith(p)))
  .filter(f => !IGNORED.some(re => re.test(f)));

const findings = [];
for (const file of files) {
  const diff = git(['diff', '-U0', '--no-color', `${base}...${head}`, '--', file]);
  let lineNo = 0;
  let previousAdded = null; // { text, line } of the previous added line in this hunk
  for (const raw of diff.split('\n')) {
    const hunk = raw.match(/^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/);
    if (hunk) {
      lineNo = Number(hunk[1]);
      previousAdded = null;
      continue;
    }
    if (raw.startsWith('+++') || raw.startsWith('---')) continue;
    if (!raw.startsWith('+')) {
      previousAdded = null;
      continue;
    }
    const text = raw.slice(1);
    for (const rule of RULES) {
      if (!rule.applies(file)) continue;
      if (rule.allow && rule.allow.test(text)) continue;
      if (rule.re.test(text)) findings.push({ file, line: lineNo, rule, text: text.trim() });
    }
    // Empty catch split over two added lines: `catch (…) {` then `}`
    if (isCode(file) && previousAdded && /\bcatch\s*(\([^)]*\))?\s*\{\s*$/.test(previousAdded.text) && /^\s*\}/.test(text)) {
      findings.push({ file, line: previousAdded.line, rule: RULES[0], text: `${previousAdded.text.trim()} … }` });
    }
    previousAdded = { text, line: lineNo };
    lineNo += 1;
  }
}

const errors = findings.filter(f => f.rule.level === 'error');
const warnings = findings.filter(f => f.rule.level === 'warning');

for (const f of findings) {
  // GitHub annotation; also readable in a local terminal.
  console.log(`::${f.rule.level} file=${f.file},line=${f.line},title=${f.rule.id}::${f.rule.msg}`);
  console.log(`    ${f.file}:${f.line}  ${f.text.slice(0, 160)}`);
}

console.log(`Checked ${files.length} changed source file(s): ${errors.length} error(s), ${warnings.length} warning(s).`);
if (errors.length > 0) {
  console.log('::error::Forbidden patterns found in added lines. See AGENTS.md.');
  process.exit(1);
}
