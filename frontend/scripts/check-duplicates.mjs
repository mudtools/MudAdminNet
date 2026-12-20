import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const extensions = new Set(['.js', '.mjs', '.ts', '.tsx', '.vue']);
/** 跨应用目录，用于「同名文件语义重复」检查。 */
const applicationDirectories = ['admin', 'home', 'app'];
/** 精确重复的最小归一化长度，低于该长度不做任何重复判定。 */
const duplicateMinLength = 120;
/** 近似重复阈值：token 归一后 shingle 集合的 Jaccard 相似度。 */
const nearDuplicateThreshold = 0.98;
/** shingle 窗口长度（token 数）。 */
const shingleSize = 8;
/** 候选对至少共享的 shingle 数量，用于剪枝。 */
const minSharedShingles = 4;
/** 出现频率高于该比例的 shingle 视为模板代码，不参与候选生成。 */
const commonShingleRatio = 0.02;

/** 保留关键字，其余标识符统一归一为 $IDENT。 */
const reservedTokens = new Set(
  `as async await break case catch class const continue debugger declare default delete do else
  enum export extends false finally for from function get if implements import in infer instanceof
  interface is keyof let namespace new null of private protected public readonly return satisfies
  set static super switch this throw true try type typeof undefined var void while with yield`
    .split(/\s+/)
    .filter(Boolean),
);

/** 词法切分：标识符 / 数字 / 字符串 / 运算符 / 标点，空白被丢弃。 */
const lexicalTokenPattern =
  /[A-Za-z_$][\w$]*|\d+(?:\.\d+)?|'(?:[^'\\\n]|\\.)*'|"(?:[^"\\\n]|\\.)*"|`(?:[^`\\]|\\.)*`|=>|\.\.\.|===|!==|[^\s\w]/g;

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (entry.name === 'vitest.config.ts') return [];
    // 测试装配（如 src/test/vitest-setup.ts）是配置性代码，两端各自维护 i18n 挂载，
    // 不属于需要抽取的跨应用业务实现。
    if (entry.name === 'test' && directory.endsWith(`${sep}src`)) return [];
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

function countNewlines(text) {
  let total = 0;
  for (
    let index = text.indexOf('\n');
    index !== -1;
    index = text.indexOf('\n', index + 1)
  )
    total++;
  return total;
}

/** 去注释但保留行号（用等量换行填充），供 token 位置回溯使用。 */
function stripCommentsKeepingLines(text) {
  return text
    .replaceAll(/\/\*[\s\S]*?\*\//g, (match) =>
      '\n'.repeat(countNewlines(match)),
    )
    .replaceAll(/^\s*\/\/.*$/gm, '')
    .replaceAll(/<!--[\s\S]*?-->/g, (match) =>
      '\n'.repeat(countNewlines(match)),
    );
}

/** 标识符归一的 token 序列，同时记录每个 token 的起始行号。 */
function tokenizeSource(text) {
  const code = stripCommentsKeepingLines(text);
  const tokens = [];
  const lines = [];
  let cursor = 0;
  let line = 1;
  for (const match of code.matchAll(lexicalTokenPattern)) {
    for (
      let index = code.indexOf('\n', cursor);
      index !== -1 && index < match.index;
      index = code.indexOf('\n', index + 1)
    ) {
      line++;
    }
    cursor = match.index;
    const value = match[0];
    const head = value[0];
    if (head === "'" || head === '"' || head === '`') tokens.push(value);
    else if (head >= '0' && head <= '9') tokens.push('$NUMBER');
    else if (/^[A-Za-z_$]/.test(head))
      tokens.push(reservedTokens.has(value) ? value : '$IDENT');
    else tokens.push(value);
    lines.push(line);
  }
  return { lines, tokens };
}

const tokenIds = new Map();

function internToken(token) {
  let id = tokenIds.get(token);
  if (id === undefined) {
    id = tokenIds.size + 1;
    tokenIds.set(token, id);
  }
  return id;
}

/** 滚动哈希所有 shingle，保留有序哈希与命中行号。 */
function buildShingles(tokens, lines) {
  const ids = tokens.map(internToken);
  const hashes = [];
  const shingleLines = [];
  for (let start = 0; start + shingleSize <= ids.length; start++) {
    let hash = 2166136261;
    for (let offset = 0; offset < shingleSize; offset++)
      hash = Math.imul(hash ^ ids[start + offset], 16777619) >>> 0;
    hashes.push(hash);
    shingleLines.push(lines[start]);
  }
  return { hashes, set: new Set(hashes), shingleLines };
}

function jaccardSimilarity(left, right) {
  if (left.set.size === 0 || right.set.size === 0) return 0;
  const [small, large] =
    left.set.size <= right.set.size ? [left, right] : [right, left];
  let intersection = 0;
  for (const hash of small.set) if (large.set.has(hash)) intersection++;
  return intersection / (left.set.size + right.set.size - intersection);
}

/** 取首个共同 shingle 在两文件中的行号，用于定位报错位置。 */
function sharedLocation(left, right) {
  for (let index = 0; index < left.hashes.length; index++) {
    const hash = left.hashes[index];
    if (!right.set.has(hash)) continue;
    const counterpart = right.hashes.indexOf(hash);
    return {
      leftLine: left.shingleLines[index],
      rightLine: right.shingleLines[counterpart] ?? 1,
    };
  }
  return { leftLine: 1, rightLine: 1 };
}

/**
 * 用倒排索引生成候选对，再精确计算 Jaccard 相似度。
 * 用法：entries 为 buildShingles 的结果 + file 字段。
 */
function nearDuplicatePairs(entries) {
  const index = new Map();
  entries.forEach((entry, position) => {
    for (const hash of entry.set) {
      const group = index.get(hash);
      if (group) group.push(position);
      else index.set(hash, [position]);
    }
  });
  const commonShingleCap = Math.max(
    shingleSize,
    Math.floor(entries.length * commonShingleRatio),
  );
  const sharedCounts = new Map();
  for (const group of index.values()) {
    if (group.length < 2 || group.length > commonShingleCap) continue;
    for (let left = 0; left < group.length; left++) {
      for (let right = left + 1; right < group.length; right++) {
        const key = group[left] * 1_000_000 + group[right];
        sharedCounts.set(key, (sharedCounts.get(key) ?? 0) + 1);
      }
    }
  }
  const pairs = [];
  for (const [key, shared] of sharedCounts) {
    if (shared < minSharedShingles) continue;
    const left = entries[Math.floor(key / 1_000_000)];
    const right = entries[key % 1_000_000];
    const similarity = jaccardSimilarity(left, right);
    if (similarity < nearDuplicateThreshold) continue;
    pairs.push({ left, right, similarity });
  }
  return pairs;
}

function pairKey(left, right) {
  return left < right ? `${left}\0${right}` : `${right}\0${left}`;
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
  const shingleEntries = new Map();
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
    if (normalized.length >= duplicateMinLength) {
      const hash = createHash('sha256').update(normalized).digest('hex');
      const group = bodies.get(hash) ?? [];
      group.push(file);
      bodies.set(hash, group);
      const { lines, tokens } = tokenizeSource(text);
      if (tokens.length >= shingleSize + 2) {
        shingleEntries.set(file, {
          file,
          ...buildShingles(tokens, lines),
        });
      }
    }
    const name =
      text.match(
        /defineOptions\s*\(\s*\{\s*name\s*:\s*['"]([^'"]+)['"]/,
      )?.[1] ??
      text.match(
        /<script[^>]*>\s*export\s+default\s*\{\s*name\s*:\s*['"]([^'"]+)['"]/,
      )?.[1];
    if (name) {
      const group = componentNames.get(name) ?? [];
      group.push(file);
      componentNames.set(name, group);
    }
  }

  // 跨应用同名文件：完全一致或近似一致都视为双实现回流。
  const crossAppErrors = [];
  const crossAppPairs = new Set();
  for (const group of samePathAcrossApplications(root, sourceFiles)) {
    for (let left = 0; left < group.length; left++) {
      for (let right = left + 1; right < group.length; right++) {
        const first = group[left];
        const second = group[right];
        const leftEntry = shingleEntries.get(first.file);
        const rightEntry = shingleEntries.get(second.file);
        if (!leftEntry || !rightEntry) continue;
        const similarity = jaccardSimilarity(leftEntry, rightEntry);
        if (similarity < nearDuplicateThreshold) continue;
        crossAppPairs.add(pairKey(first.file, second.file));
        const { leftLine, rightLine } = sharedLocation(leftEntry, rightEntry);
        const flavour =
          similarity === 1 ? '内容一致' : `相似度 ${similarity.toFixed(3)}`;
        crossAppErrors.push(
          `跨应用同名实现（${flavour}）：${first.app} ${relative(root, first.file)}:${leftLine} vs ${second.app} ${relative(root, second.file)}:${rightLine}`,
        );
      }
    }
  }

  const exactPairs = new Set();
  for (const group of bodies.values()) {
    if (group.length < 2) continue;
    for (let left = 0; left < group.length; left++) {
      for (let right = left + 1; right < group.length; right++)
        exactPairs.add(pairKey(group[left], group[right]));
    }
    // 同一相对路径的跨应用重复已由上面的专项检查报出，避免重复噪音。
    if (group.length === 2 && crossAppPairs.has(pairKey(group[0], group[1])))
      continue;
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
  errors.push(...crossAppErrors);

  // 近似重复：标识符归一后仍高度相似即视为复制粘贴实现。
  const nearPairs = nearDuplicatePairs([...shingleEntries.values()]).sort(
    (first, second) => second.similarity - first.similarity,
  );
  for (const { left, right, similarity } of nearPairs) {
    const key = pairKey(left.file, right.file);
    // 完全一致与跨应用同名重复已有专项报错，这里不重复输出。
    if (exactPairs.has(key) || crossAppPairs.has(key)) continue;
    const { leftLine, rightLine } = sharedLocation(left, right);
    errors.push(
      `近似重复源码（阈值 ${nearDuplicateThreshold}）：${relative(root, left.file)}:${leftLine} vs ${relative(root, right.file)}:${rightLine} 相似度 ${similarity.toFixed(3)}`,
    );
  }

  return {
    barrelCount: barrels.length,
    errors,
    fileCount: sourceFiles.length,
    nearDuplicateCount: nearPairs.length,
  };
}

/** 按「相对各应用 src 目录的路径」分组，仅返回跨应用重复出现的分组。 */
function samePathAcrossApplications(root, sourceFiles) {
  const groups = new Map();
  for (const file of sourceFiles) {
    if (file.endsWith(`${sep}index.ts`)) continue;
    const app = applicationDirectories.find((name) =>
      file.startsWith(`${resolve(root, name, 'src')}${sep}`),
    );
    if (!app) continue;
    const key = relative(resolve(root, app, 'src'), file)
      .split(sep)
      .join('/');
    const group = groups.get(key) ?? [];
    group.push({ app, file });
    groups.set(key, group);
  }
  return [...groups.values()].filter(
    (group) => new Set(group.map((entry) => entry.app)).size > 1,
  );
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { barrelCount, errors, fileCount, nearDuplicateCount } =
    checkDuplicates();
  if (fileCount === 0) {
    console.error('重复检查失败：未扫描到任何源码文件。');
    process.exitCode = 1;
  } else if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(
      `重复检查通过：${fileCount} 个源码文件、${barrelCount} 个 barrel，无重复实现、barrel 导出、组件名、近似重复（阈值 ${nearDuplicateThreshold}，命中 ${nearDuplicateCount} 组）或跨应用同名实现。`,
    );
  }
}
