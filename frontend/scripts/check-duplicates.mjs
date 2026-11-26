import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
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

function stripComments(text) {
  return text
    .replaceAll(/\/\*[\s\S]*?\*\//g, '')
    .replaceAll(/^\s*\/\/.*$/gm, '')
    .replaceAll(/<!--[\s\S]*?-->/g, '');
}

function normalize(text) {
  return stripComments(text).replaceAll(/\s+/g, '').trim();
}

function canonicalTarget(root, file, spec) {
  let target = spec;
  if (spec.startsWith('.')) {
    target = resolve(dirname(file), spec);
  } else if (spec.startsWith('@/') || spec.startsWith('~/')) {
    const sourceRoot = ['admin', 'home', 'app']
      .map((app) => resolve(root, app, 'src'))
      .find((directory) => file.startsWith(`${directory}${sep}`));
    if (sourceRoot) target = resolve(sourceRoot, spec.slice(2));
  }
  return target
    .replaceAll('\\', '/')
    .replace(/\.(?:[cm]?[jt]sx?|vue)$/, '')
    .replace(/\/index$/, '');
}

function barrelSignature(root, file, text) {
  const source = ts.createSourceFile(
    file,
    text,
    ts.ScriptTarget.Latest,
    true,
    ts.ScriptKind.TS,
  );
  const entries = [];
  for (const statement of source.statements) {
    if (ts.isEmptyStatement(statement)) continue;
    // 只比较纯再导出文件；带本地状态或导入的包装器不是兼容 barrel。
    if (
      !ts.isExportDeclaration(statement) ||
      !statement.moduleSpecifier ||
      !ts.isStringLiteralLike(statement.moduleSpecifier)
    ) {
      return undefined;
    }
    const target = canonicalTarget(root, file, statement.moduleSpecifier.text);
    const exportType = statement.isTypeOnly ? 'type:' : '';
    if (!statement.exportClause) {
      entries.push(`${target}\0${exportType}*\0*`);
      continue;
    }
    if (ts.isNamespaceExport(statement.exportClause)) {
      entries.push(
        `${target}\0${exportType}namespace\0${statement.exportClause.name.text}`,
      );
      continue;
    }
    if (!ts.isNamedExports(statement.exportClause)) return undefined;
    for (const specifier of statement.exportClause.elements) {
      const imported = specifier.propertyName?.text ?? specifier.name.text;
      const type = `${exportType}${specifier.isTypeOnly ? 'type:' : ''}`;
      entries.push(`${target}\0${type}${imported}\0${specifier.name.text}`);
    }
  }
  if (entries.length === 0) return undefined;
  return entries.sort().join('\n');
}

export function checkDuplicates(root = defaultRoot) {
  const sourceFiles = [
    ...walk(resolve(root, 'admin/src')),
    ...walk(resolve(root, 'home/src')),
    ...walk(resolve(root, 'app/src')),
    ...walk(resolve(root, 'packages')),
  ].filter((file) => extensions.has(extname(file)) && !file.endsWith('.d.ts'));
  const files = sourceFiles.filter((file) => !file.endsWith(`${sep}index.ts`));
  const barrels = sourceFiles.filter((file) => file.endsWith(`${sep}index.ts`));

  const bodies = new Map();
  const barrelBodies = new Map();
  const componentNames = new Map();
  const errors = [];
  for (const file of barrels) {
    const signature = barrelSignature(root, file, readFileSync(file, 'utf8'));
    if (!signature) continue;
    const hash = createHash('sha256').update(signature).digest('hex');
    const group = barrelBodies.get(hash) ?? [];
    group.push(file);
    barrelBodies.set(hash, group);
  }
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
      text.match(
        /defineOptions\s*\(\s*\{\s*name\s*:\s*['"]([^'"]+)['"]/,
      )?.[1] ??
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
  for (const group of barrelBodies.values()) {
    if (group.length < 2) continue;
    errors.push(
      `重复 barrel 导出：\n${group.map((file) => `  ${relative(root, file)}`).join('\n')}`,
    );
  }

  return {
    barrelCount: barrels.length,
    errors,
    fileCount: sourceFiles.length,
  };
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { barrelCount, errors, fileCount } = checkDuplicates();
  if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(
      `重复检查通过：${fileCount} 个源码文件、${barrelCount} 个 barrel，无重复实现、barrel 导出或组件名。`,
    );
  }
}
