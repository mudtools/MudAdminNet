import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const sourceExtensions = new Set(['.js', '.mjs', '.ts', '.tsx', '.vue']);
const mobileAppName = '@mud/mobile-app';
const pcPackages = new Set([
  '@antdv-next/icons',
  '@antdv-next/x-markdown',
  '@mud/ai',
  '@mud/ai/views',
  '@mud/shell',
  '@mud/ui',
  '@mud/workflow/views',
  'antdv-next',
]);

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (['.git', 'dist', 'node_modules'].includes(entry.name)) return [];
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function readJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'));
}

function importsOf(text) {
  const withoutComments = text
    .replaceAll(/\/\*[\s\S]*?\*\//g, '')
    .replaceAll(/^\s*\/\/.*$/gm, '');
  const imports = [];
  const patterns = [
    /(?:import|export)\s+(?:type\s+)?(?:[^'";]*?\s+from\s+)?['"]([^'"]+)['"]/g,
    /\bimport\s*\(\s*['"]([^'"]+)['"]\s*\)/g,
  ];
  for (const pattern of patterns) {
    for (const match of withoutComments.matchAll(pattern)) {
      imports.push({
        line: text.slice(0, match.index).split('\n').length,
        spec: match[1],
      });
    }
  }
  return imports;
}

export function checkBoundaries(root = defaultRoot) {
  const packageDirectories = walk(resolve(root, 'packages'))
    .filter((file) => file.endsWith(`${sep}package.json`))
    .map((file) =>
      resolve(
        root,
        'packages',
        relative(resolve(root, 'packages'), dirname(file)).split(sep)[0],
      ),
    );
  const appDirectories = ['admin', 'home', 'app']
    .map((name) => resolve(root, name))
    .filter((directory) => existsSync(resolve(directory, 'package.json')));
  const owners = [...packageDirectories, ...appDirectories].map((directory) => {
    const manifest = readJson(resolve(directory, 'package.json'));
    return {
      directory,
      manifest,
      name: manifest.name,
      package: directory.startsWith(resolve(root, 'packages') + sep),
    };
  });
  const ownerByName = new Map(owners.map((owner) => [owner.name, owner]));
  const errors = [];
  const graph = new Map(owners.map((owner) => [owner.name, new Set()]));

  function fail(owner, file, line, message) {
    errors.push(`${relative(root, file)}:${line} ${message}`);
  }

  for (const owner of owners) {
    const sourceRoot = resolve(owner.directory, 'src');
    for (const file of walk(sourceRoot).filter((candidate) =>
      sourceExtensions.has(extname(candidate)),
    )) {
      const text = readFileSync(file, 'utf8');
      if (owner.package && text.includes('import.meta.env')) {
        fail(owner, file, 1, '共享包禁止读取 import.meta.env');
      }
      if (owner.package && /from\s+['"]@\//.test(text)) {
        fail(owner, file, 1, '共享包禁止依赖应用别名 @/');
      }
      for (const entry of importsOf(text)) {
        const { line, spec } = entry;
        if (spec.startsWith('.')) {
          const target = resolve(dirname(file), spec);
          const outsideOwner =
            target !== owner.directory &&
            !target.startsWith(owner.directory + sep);
          if (outsideOwner)
            fail(owner, file, line, `禁止跨Owner相对引用：${spec}`);
          continue;
        }
        if (spec.startsWith('@/') || spec.startsWith('~/')) continue;
        const match = spec.match(/^(@mud\/[^/]+)(?:\/([^?]+))?$/);
        if (!match) {
          if (spec.startsWith('@mud/'))
            fail(owner, file, line, `非法共享包引用：${spec}`);
          continue;
        }
        const [, name, subpath] = match;
        const targetOwner = ownerByName.get(name);
        if (!targetOwner) {
          fail(owner, file, line, `目标共享包不存在：${spec}`);
          continue;
        }
        if (owner.package && !targetOwner.package) {
          fail(owner, file, line, `共享包禁止引用应用：${spec}`);
        }
        if (
          !owner.package &&
          !targetOwner.package &&
          owner.name !== targetOwner.name
        ) {
          fail(owner, file, line, `应用之间禁止引用：${spec}`);
        }
        const exportKey = subpath ? `./${subpath}` : '.';
        if (
          targetOwner.package &&
          !(exportKey in (targetOwner.manifest.exports ?? {}))
        ) {
          fail(owner, file, line, `共享包出口不存在：${spec}`);
        }
        const declared =
          owner.manifest.dependencies?.[name] ||
          owner.manifest.devDependencies?.[name];
        if (targetOwner.package && owner.name !== name && !declared) {
          fail(owner, file, line, `共享包依赖未声明：${name}`);
        }
        if (owner.name !== name) graph.get(owner.name)?.add(targetOwner.name);
        if (
          owner.name === mobileAppName &&
          (pcPackages.has(name) || pcPackages.has(spec))
        ) {
          fail(owner, file, line, `APP 禁止依赖 PC 包：${spec}`);
        }
        if (
          owner.name === '@mud/mobile-ui' &&
          (pcPackages.has(name) || pcPackages.has(spec))
        ) {
          fail(owner, file, line, `mobile-ui 禁止依赖 PC 包：${spec}`);
        }
      }
    }
  }

  const pureRoot = resolve(root, 'packages/workflow/src/core');
  for (const file of walk(pureRoot).filter((candidate) =>
    sourceExtensions.has(extname(candidate)),
  )) {
    const text = readFileSync(file, 'utf8');
    for (const entry of importsOf(text)) {
      if (
        /^(vue|pinia|vant|@vant\/|antdv-next|@antdv-next\/|@capacitor\/)/.test(
          entry.spec,
        )
      ) {
        fail(
          ownerByName.get('@mud/workflow'),
          file,
          entry.line,
          `workflow/core 禁止依赖 UI 运行时：${entry.spec}`,
        );
      }
      if (
        entry.spec.startsWith('@mud/') &&
        !/^@mud\/(?:contracts|foundation)(?:\/|$)/.test(entry.spec)
      ) {
        fail(
          ownerByName.get('@mud/workflow'),
          file,
          entry.line,
          `workflow/core 仅允许 contracts/foundation：${entry.spec}`,
        );
      }
    }
  }

  for (const name of ['@mud/foundation', '@mud/contracts']) {
    const owner = ownerByName.get(name);
    if (!owner) continue;
    for (const file of walk(resolve(owner.directory, 'src')).filter(
      (candidate) => sourceExtensions.has(extname(candidate)),
    )) {
      for (const entry of importsOf(readFileSync(file, 'utf8'))) {
        if (
          /^(vue|pinia|vant|@vant\/|antdv-next|@antdv-next\/|@capacitor\/)/.test(
            entry.spec,
          )
        ) {
          fail(
            owner,
            file,
            entry.line,
            `${name} 禁止依赖 UI 运行时：${entry.spec}`,
          );
        }
      }
    }
  }

  const visiting = new Set();
  const visited = new Set();
  function visit(name, stack) {
    if (visiting.has(name)) {
      errors.push(`Owner 依赖成环：${[...stack, name].join(' -> ')}`);
      return;
    }
    if (visited.has(name)) return;
    visiting.add(name);
    for (const dependency of graph.get(name) ?? [])
      visit(dependency, [...stack, name]);
    visiting.delete(name);
    visited.add(name);
  }
  for (const owner of owners) visit(owner.name, []);

  const fileCount = owners.reduce(
    (sum, owner) =>
      sum +
      walk(resolve(owner.directory, 'src')).filter((file) =>
        sourceExtensions.has(extname(file)),
      ).length,
    0,
  );
  return { errors, fileCount, ownerCount: owners.length };
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { errors, fileCount, ownerCount } = checkBoundaries();
  if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(
      `边界检查通过：${ownerCount} 个 Owner，${fileCount} 个源码文件。`,
    );
  }
}
