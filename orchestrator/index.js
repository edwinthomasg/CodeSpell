'use strict';

const { spawnSync } = require('child_process');
const fs   = require('fs');
const path = require('path');

// ── 1. Validate CLI argument ──────────────────────────────────────────────────
const projectFolder = process.argv[2];
if (!projectFolder) {
    console.error('[ERROR] Usage: node index.js <path-to-vb-project-folder>');
    process.exit(1);
}

const resolvedFolder = path.resolve(projectFolder);
if (!fs.existsSync(resolvedFolder)) {
    console.error(`[ERROR] Folder not found: ${resolvedFolder}`);
    process.exit(1);
}

// ── 2. Locate .vbproj ─────────────────────────────────────────────────────────
function findVbProj(folder) {
    return fs.readdirSync(folder).find(f => f.endsWith('.vbproj'))
        ? path.join(folder, fs.readdirSync(folder).find(f => f.endsWith('.vbproj')))
        : null;
}

const vbprojPath = findVbProj(resolvedFolder);
if (!vbprojPath) {
    console.error(`[ERROR] No .vbproj found in: ${resolvedFolder}`);
    process.exit(1);
}
console.log(`[INFO] Project : ${vbprojPath}`);

// ── 3. List .vb files (logging only) ─────────────────────────────────────────
function collectVbFiles(dir, out = []) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory() && !['bin','obj','.git'].includes(entry.name))
            collectVbFiles(full, out);
        else if (entry.isFile() && entry.name.endsWith('.vb'))
            out.push(full);
    }
    return out;
}
const vbFiles = collectVbFiles(resolvedFolder);
console.log(`[INFO] VB files: ${vbFiles.length}`);

// ── 4. Locate analyzer ────────────────────────────────────────────────────────
const analyzerDir = path.resolve(__dirname, '..', 'analyzer');
if (!fs.existsSync(analyzerDir)) {
    console.error(`[ERROR] Analyzer not found at: ${analyzerDir}`);
    process.exit(1);
}

// ── 5. Run .NET analyzer ──────────────────────────────────────────────────────
console.log('\n[INFO] Running Roslyn analyzer...\n');

const result = spawnSync(
    'dotnet',
    ['run', '--project', analyzerDir, '--', vbprojPath],
    {
        encoding  : 'utf8',
        maxBuffer : 100 * 1024 * 1024,  // 100 MB
        timeout   : 10 * 60 * 1000,     // 10 min
    }
);

if (result.error) {
    console.error('[ERROR] Failed to spawn dotnet:', result.error.message);
    process.exit(1);
}

// Print stderr diagnostics (prefixed so they're clearly not the JSON output)
if (result.stderr) {
    result.stderr.split('\n')
        .filter(l => l.trim())
        .forEach(l => console.error(l));
}

if (result.status !== 0) {
    console.error(`[ERROR] Analyzer exited with code ${result.status}`);
    process.exit(1);
}

// ── 6. Parse JSON ─────────────────────────────────────────────────────────────
let report;
try {
    report = JSON.parse(result.stdout);
} catch (err) {
    console.error('[ERROR] Could not parse analyzer JSON:', err.message);
    console.error('First 500 chars of output:', result.stdout.slice(0, 500));
    process.exit(1);
}

// ── 7. Format and save ────────────────────────────────────────────────────────
const { formatReport } = require('./formatter');
const text = formatReport(report);

const outputPath = path.join(resolvedFolder, 'dead_code_report.txt');
fs.writeFileSync(outputPath, text, 'utf8');

console.log('\n' + text);
console.log(`\n[INFO] Report saved → ${outputPath}`);
