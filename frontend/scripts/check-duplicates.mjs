import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const extensions = new Set(['.js', '.mjs', '.ts', '.tsx', '.vue']);

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (entry.name === 'vitest.config.ts') return [];
    if (['.git', '__tests__', 'dist', 'node_modules'].includes(entry.name))
      return [];
    if (entry.name.endsWith('.test.ts') || entry.name.endsWith('.spec.ts'))
      return [];
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function normalize(text) {
  return text
    .replaceAll(/\/\*[\s\S]*?\*\//g, '')
    .replaceAll(/^\s*\/\/.*$/gm, '')
    .replaceAll(/<!--[\s\S]*?-->/g, '')
    .replaceAll(/\s+/g, '')
    .trim();
}

const files = [
  ...walk(resolve(root, 'admin/src')),
  ...walk(resolve(root, 'home/src')),
  ...walk(resolve(root, 'app/src')),
  ...walk(resolve(root, 'packages')),
].filter(
  (file) =>
    extensions.has(extname(file)) &&
    !file.endsWith('.d.ts') &&
    !file.endsWith(`${sep}index.ts`),
);

const bodies = new Map();
const componentNames = new Map();
const errors = [];
for (const file of files) {
  const text = readFileSync(file, 'utf8');
  const normalized = normalize(text);
  if (normalized.length >= 120) {
    const hash = createHash('sha256').update(normalized).digest('hex');
    const group = bodies.get(hash) ?? [];
    group.push(file);
    bodies.set(hash, group);
  }
  const name =
    text.match(/defineOptions\s*\(\s*\{\s*name\s*:\s*['"]([^'"]+)['"]/)?.[1] ??
    text.match(
      /<script[^>]*>\s*export\s+default\s+\{\s*name\s*:\s*['"]([^'"]+)['"]/,
    )?.[1];
  if (name) {
    const group = componentNames.get(name) ?? [];
    group.push(file);
    componentNames.set(name, group);
  }
}

for (const group of bodies.values()) {
  if (group.length < 2) continue;
  errors.push(
    `重复源码：\n${group.map((file) => `  ${relative(root, file)}`).join('\n')}`,
  );
}
for (const [name, group] of componentNames) {
  if (group.length < 2) continue;
  errors.push(
    `重复组件名 ${name}：\n${group.map((file) => `  ${relative(root, file)}`).join('\n')}`,
  );
}

if (errors.length > 0) {
  console.error(errors.join('\n'));
  process.exit(1);
}
console.log(`重复检查通过：${files.length} 个源码文件，无重复实现或组件名。`);
