import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const appRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'app');
const violations = [];

function walk(dir) {
  const files = [];
  for (const entry of readdirSync(dir)) {
    const full = join(dir, entry);
    if (statSync(full).isDirectory()) {
      files.push(...walk(full));
    } else if (full.endsWith('.ts')) {
      files.push(full);
    }
  }
  return files;
}

function layerOf(rel) {
  if (rel.startsWith('core/')) return 'core';
  if (rel.startsWith('shared/')) return 'shared';
  if (rel.startsWith('features/')) return 'features';
  return 'app';
}

function featureOf(rel) {
  return rel.startsWith('features/') ? rel.split('/')[1] : null;
}

const staticImport = /(?:import|export)\s+(?:type\s+)?(?:[^'"]*?\s+from\s+)?['"]([^'"]+)['"]/g;
const dynamicImport = /import\(\s*['"]([^'"]+)['"]\s*\)/g;

for (const file of walk(appRoot)) {
  const rel = relative(appRoot, file).replace(/\\/g, '/');
  const source = readFileSync(file, 'utf8');
  const fromLayer = layerOf(rel);
  const fromFeature = featureOf(rel);

  for (const regex of [staticImport, dynamicImport]) {
    for (const match of source.matchAll(regex)) {
      const spec = match[1];
      if (!spec.startsWith('.')) continue;
      const targetRel = relative(appRoot, resolve(dirname(file), spec)).replace(/\\/g, '/');
      const toLayer = layerOf(targetRel);
      const toFeature = featureOf(targetRel);

      if (fromLayer === 'core' && (toLayer === 'features' || toLayer === 'shared')) {
        violations.push(`${rel}: core must not import ${toLayer} (${spec})`);
      }
      if (fromLayer === 'shared' && toLayer === 'features') {
        violations.push(`${rel}: shared must not import features (${spec})`);
      }
      if (fromLayer === 'features' && toLayer === 'features' && fromFeature !== toFeature) {
        violations.push(`${rel}: feature "${fromFeature}" must not import feature "${toFeature}" (${spec})`);
      }
    }
  }

  if (fromLayer !== 'core' && (/\binject\(HttpClient\)/.test(source) || /\bfetch\s*\(/.test(source))) {
    violations.push(`${rel}: HTTP calls must go through core/api.service.ts`);
  }
  if (rel !== 'core/auth.service.ts' && /\blocalStorage\b/.test(source)) {
    violations.push(`${rel}: localStorage session access must stay in core/auth.service.ts`);
  }
}

if (violations.length > 0) {
  console.error(`Architecture boundary violations (${violations.length}):`);
  for (const violation of violations) console.error(`  - ${violation}`);
  process.exit(1);
}

console.log('Frontend architecture boundaries OK: core/shared/features import rules, HTTP and session access are respected.');
