import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const sourceExtensions = new Set(['.js', '.mjs', '.ts', '.tsx', '.vue']);
const mobileAppName = '@mud/mobile-app';
const mobileAppDirectory = 'app';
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

/** 方案 D3：app 端禁用 Tailwind 原子类，改语义类 + `--mud-*` token。 */
const atomicUtilityNames = new Set([
  'absolute',
  'antialiased',
  'block',
  'capitalize',
  'contents',
  'fixed',
  'flex',
  'grid',
  'hidden',
  'inline',
  'inline-block',
  'inline-flex',
  'italic',
  'lowercase',
  'relative',
  'static',
  'sticky',
  'truncate',
  'underline',
  'uppercase',
]);
const atomicUtilityPatterns = [
  /^(?:p|px|py|pt|pb|pl|pr|m|mx|my|mt|mb|ml|mr|gap|gap-x|gap-y|space-x|space-y)-(?:\d+(?:\.\d+)?|px|auto|full|screen)$/,
  /^(?:w|h|min-w|max-w|min-h|max-h)-(?:\d+(?:\.\d+)?|px|full|screen|auto|fit|min|max)$/,
  /^text-(?:xs|sm|base|lg|\dxl)$/,
  /^font-(?:thin|light|normal|medium|semibold|bold|extrabold|black)$/,
  /^rounded(?:-(?:none|sm|md|lg|xl|\dxl|full))?$/,
  /^border(?:-(?:\d+|t|b|l|r|x|y|white|black|transparent))?$/,
  /^bg-(?:white|black|transparent|current|(?:gray|slate|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose)-\d{2,3})$/,
  /^(?:items|justify|self|content|place-items|place-content)-(?:start|end|center|between|around|evenly|stretch|baseline)$/,
  /^(?:flex|grid)-(?:row|col|wrap|nowrap|reverse)$/,
  /^z-(?:\d+|auto)$/,
  /^opacity-(?:\d+|50)$/,
  /^(?:overflow|whitespace|break)-(?:hidden|auto|scroll|visible|nowrap|pre|normal|words|all)$/,
  /^cursor-(?:pointer|default|not-allowed|wait|text|move)$/,
  /^(?:top|right|bottom|left|inset)-(?:\d+|full|auto)$/,
  /^(?:col|row)-(?:span-)?\d+$/,
  /^shadow(?:-(?:sm|md|lg|xl|\dxl|none|inner))?$/,
  /^leading-(?:\d+|none|tight|snug|normal|relaxed|loose)$/,
];

/** 共享包禁止出现的业务硬编码：角色码与路由字面量。 */
const businessLiteralRules = [
  { label: '角色码 superadmin', pattern: /['"]superadmin['"]/g },
  { label: '权限码 *:*:*', pattern: /['"]\*:\*:\*['"]/g },
  {
    label: '角色码 admin',
    // 'admin' 同时也是平台标识，只在角色/权限语境下判定。
    pattern:
      /\b(?:role|roles|roleKey|hasRole|authority|authorities|permission|permissions|isAdmin|superAdmin)\b[^\n]*?['"]admin['"]|['"]admin['"][^\n]*?\b(?:role|roles|roleKey|hasRole|permission|permissions)\b/g,
  },
  {
    label: '业务路由字面量',
    pattern: /['"]\/(?:workflow|system|document)(?:\/[\w\-./[\]]*)?['"]/g,
  },
];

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

function isAtomicUtility(token) {
  return (
    atomicUtilityNames.has(token) ||
    atomicUtilityPatterns.some((pattern) => pattern.test(token))
  );
}

function lineAt(text, index) {
  return text.slice(0, index).split('\n').length;
}

/** 扫描 `<style>` 块里的类选择器；`.shortcut-grid` 这类语义类不命中。 */
function styleClassNames(text) {
  const results = [];
  for (const match of text.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/g)) {
    const body = match[1].replaceAll(/\/\*[\s\S]*?\*\//g, '');
    const offset = match.index + match[0].indexOf(body);
    for (const selector of body.matchAll(/\.([A-Za-z][\w-]*)/g)) {
      if (!isAtomicUtility(selector[1])) continue;
      results.push({ index: offset + selector.index, name: selector[1] });
    }
  }
  return results;
}

/** 扫描 class / :class 属性值里的类名。 */
function attributeClassNames(text) {
  const results = [];
  for (const match of text.matchAll(
    /(?:^|[\s>])(?::|v-bind:)?class\s*=\s*("([^"]*)"|'([^']*)')/g,
  )) {
    const bound = /^\s*(?::|v-bind:)/.test(match[0]);
    const quoted = match[2] ?? match[3] ?? '';
    const literals = bound
      ? [...quoted.matchAll(/'([^']*)'|"([^"]*)"|`([^`]*)`/g)].map(
          (literal) => literal[1] ?? literal[2] ?? literal[3] ?? '',
        )
      : [quoted];
    for (const literal of literals) {
      for (const token of literal.split(/\s+/)) {
        if (token && isAtomicUtility(token))
          results.push({ index: match.index, name: token });
      }
    }
  }
  return results;
}

function checkApplicationAtomicClasses(root, report) {
  const appSource = resolve(root, mobileAppDirectory, 'src');
  for (const file of walk(appSource).filter((entry) =>
    entry.endsWith('.vue'),
  )) {
    const text = readFileSync(file, 'utf8');
    const hits = [...attributeClassNames(text), ...styleClassNames(text)];
    for (const hit of hits) {
      report(
        file,
        lineAt(text, hit.index),
        `app 端禁止 Tailwind 原子类（D3），请改成语义类 + --mud-* token：${hit.name}`,
      );
    }
  }
}

function checkSharedBusinessLiterals(root, report) {
  for (const file of walk(resolve(root, 'packages')).filter((entry) =>
    sourceExtensions.has(extname(entry)),
  )) {
    if (file.endsWith('.d.ts') || file.includes(`${sep}__tests__${sep}`))
      continue;
    // 常量定义处与 HTTP 端点模块允许承载业务字面量。
    if (
      file.includes(`${sep}src${sep}api${sep}`) ||
      file.endsWith(`${sep}api.ts`)
    )
      continue;
    if (file.includes(`${sep}constants${sep}`)) continue;
    if (file.startsWith(`${resolve(root, 'packages/workflow/src/core')}${sep}`))
      continue;
    const text = readFileSync(file, 'utf8');
    for (const rule of businessLiteralRules) {
      for (const match of text.matchAll(rule.pattern)) {
        report(
          file,
          lineAt(text, match.index),
          `共享包禁止硬编码${rule.label}，请改用 @mud/foundation 常量或路由表：${match[0].trim()}`,
        );
      }
    }
  }
}

function ownerOfFile(root, file) {
  for (const name of ['admin', 'home', 'app'])
    if (file.startsWith(`${resolve(root, name)}${sep}`)) return name;
  return 'packages';
}

/** 收集共享包对外（barrel 可达）的值导出符号。 */
function sharedValueExports(root) {
  const barrelTextByPackage = new Map();
  const packageFiles = walk(resolve(root, 'packages'));
  for (const file of packageFiles) {
    if (!sourceExtensions.has(extname(file)) || file.endsWith('.d.ts'))
      continue;
    if (!file.includes(`${sep}src${sep}`) || !file.endsWith(`${sep}index.ts`))
      continue;
    const packageName = relative(resolve(root, 'packages'), file).split(sep)[0];
    barrelTextByPackage.set(
      packageName,
      (barrelTextByPackage.get(packageName) ?? '') + readFileSync(file, 'utf8'),
    );
  }
  const exports = [];
  for (const file of packageFiles) {
    if (!sourceExtensions.has(extname(file)) || file.endsWith('.d.ts'))
      continue;
    if (!file.includes(`${sep}src${sep}`)) continue;
    if (file.endsWith(`${sep}index.ts`)) continue;
    if (file.includes(`${sep}__tests__${sep}`)) continue;
    const packageName = relative(resolve(root, 'packages'), file).split(sep)[0];
    const barrelText = barrelTextByPackage.get(packageName) ?? '';
    const source = ts.createSourceFile(
      file,
      readFileSync(file, 'utf8'),
      ts.ScriptTarget.Latest,
      true,
    );
    for (const statement of source.statements) {
      const modifiers = ts.canHaveModifiers(statement)
        ? ts.getModifiers(statement)
        : undefined;
      if (!modifiers?.some((item) => item.kind === ts.SyntaxKind.ExportKeyword))
        continue;
      const names = [];
      if (ts.isVariableStatement(statement)) {
        for (const declaration of statement.declarationList.declarations)
          if (ts.isIdentifier(declaration.name))
            names.push(declaration.name.text);
      } else if (
        (ts.isFunctionDeclaration(statement) ||
          ts.isClassDeclaration(statement) ||
          ts.isEnumDeclaration(statement)) &&
        statement.name
      ) {
        names.push(statement.name.text);
      }
      for (const name of names)
        if (barrelText.includes(name)) exports.push({ file, name });
    }
  }
  return exports;
}

/** 共享包导出只在单端被引用：给出 warning（--strict-exports 才失败）。 */
function exclusiveExportWarnings(root) {
  const exports = sharedValueExports(root);
  if (exports.length === 0) return [];
  const interesting = new Set(exports.map((item) => item.name));
  const ownersByName = new Map();
  const corpusFiles = [
    ...walk(resolve(root, 'packages')),
    ...['admin', 'home', 'app'].flatMap((name) => walk(resolve(root, name))),
  ].filter(
    (file) =>
      sourceExtensions.has(extname(file)) &&
      !file.includes(`${sep}node_modules${sep}`) &&
      !file.includes(`${sep}__tests__${sep}`),
  );
  for (const file of corpusFiles) {
    const owner = ownerOfFile(root, file);
    for (const match of readFileSync(file, 'utf8').matchAll(
      /[A-Za-z_$][\w$]*/g,
    )) {
      if (!interesting.has(match[0])) continue;
      const owners = ownersByName.get(match[0]) ?? new Set();
      owners.add(owner);
      ownersByName.set(match[0], owners);
    }
  }
  const warnings = [];
  for (const { file, name } of exports) {
    const owners = [...(ownersByName.get(name) ?? [])].filter(
      (owner) => owner !== 'packages',
    );
    if (owners.length !== 1) continue;
    warnings.push(
      `共享包导出仅被 ${owners[0]} 引用：${relative(root, file)} ${name}`,
    );
  }
  return warnings;
}

export function checkBoundaries(root = defaultRoot, options = {}) {
  const { strictExports = false } = options;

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

  function report(file, line, message) {
    errors.push(`${relative(root, file)}:${line} ${message}`);
  }

  // Owner 只参与依赖图，报错文本始终以文件路径定位。
  function fail(_owner, file, line, message) {
    report(file, line, message);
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

  checkApplicationAtomicClasses(root, report);
  checkSharedBusinessLiterals(root, report);

  const warnings = exclusiveExportWarnings(root);
  if (strictExports) errors.push(...warnings);

  const fileCount = owners.reduce(
    (sum, owner) =>
      sum +
      walk(resolve(owner.directory, 'src')).filter((file) =>
        sourceExtensions.has(extname(file)),
      ).length,
    0,
  );
  return { errors, fileCount, ownerCount: owners.length, warnings };
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { errors, fileCount, ownerCount, warnings } = checkBoundaries(
    defaultRoot,
    { strictExports: process.argv.includes('--strict-exports') },
  );
  if (fileCount === 0) {
    console.error(
      '边界检查失败：未扫描到任何源码文件，请检查 Owner 目录配置。',
    );
    process.exitCode = 1;
  } else if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(
      `边界检查通过：${ownerCount} 个 Owner，${fileCount} 个源码文件。`,
    );
    if (warnings.length > 0) {
      console.warn(
        `共享包健康度告警 ${warnings.length} 条（pnpm check:exports 才会失败）：\n${warnings.join('\n')}`,
      );
    }
  }
}
