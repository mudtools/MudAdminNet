import { execSync } from 'node:child_process';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const sourceExtensions = new Set(['.ts', '.tsx', '.vue']);

/**
 * 递归收集 JSON 的全部叶子路径（点号连接）。
 * @param {unknown} node JSON 值
 * @param {string} prefix 前缀路径
 * @param {Set<string>} out 结果集
 * @returns {Set<string>} 全部叶子路径
 */
export function collectDottedKeys(node, prefix = '', out = new Set()) {
  if (node && typeof node === 'object' && !Array.isArray(node)) {
    for (const [key, value] of Object.entries(node)) {
      const path = prefix ? `${prefix}.${key}` : key;
      collectDottedKeys(value, path, out);
    }
    return out;
  }
  if (prefix) {
    out.add(prefix);
  }
  return out;
}

/** 加载 zh-CN 全部语言包并合并出已知词条集合（文件名路径即命名空间前缀）。 */
export function loadKnownKeys(root = defaultRoot) {
  const langRoot = resolve(root, 'packages/foundation/src/i18n/langs/zh-CN');
  const known = new Set();
  if (!existsSync(langRoot)) {
    return known;
  }
  const walk = (directory, prefix) => {
    for (const entry of readdirSync(directory, { withFileTypes: true })) {
      const path = resolve(directory, entry.name);
      if (entry.isDirectory()) {
        walk(path, `${prefix}${entry.name}.`);
        continue;
      }
      if (extname(entry.name) !== '.json') {
        continue;
      }
      const namespace = prefix + entry.name.slice(0, -'.json'.length);
      collectDottedKeys(
        JSON.parse(readFileSync(path, 'utf8')),
        namespace,
        known,
      );
    }
  };
  walk(langRoot, '');
  return known;
}

/**
 * 从 git diff 文本解析新增行（新文件行号 -> 行内容）。
 * @param {string} diffText `git diff -U0` 输出
 * @returns {Map<number, string>} 新增行号与内容
 */
export function parseAddedLines(diffText) {
  const added = new Map();
  let newLine = 0;
  for (const raw of diffText.split('\n')) {
    const hunk = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(raw);
    if (hunk) {
      newLine = Number(hunk[1]);
      continue;
    }
    if (raw.startsWith('+++') || raw.startsWith('---')) {
      continue;
    }
    if (raw.startsWith('+')) {
      added.set(newLine, raw.slice(1));
      newLine += 1;
    } else if (raw.startsWith('-')) {
      // 删除行不占用新文件行号
    } else if (raw.startsWith('\\')) {
      // "\ No newline at end of file"
    } else {
      newLine += 1;
    }
  }
  return added;
}

/**
 * 提取源码里字面量 i18n key：t('a.b.c') / t("a.b.c")；模板串等动态 key 跳过。
 * @param {string} line 源码行
 * @returns {string[]} 该行出现的字面量 key
 */
export function extractLiteralKeys(line) {
  const keys = [];
  const pattern = /\bt\(\s*(?:'([^']+)'|"([^"]+)")/g;
  let match = pattern.exec(line);
  while (match) {
    keys.push(match[1] ?? match[2] ?? '');
    match = pattern.exec(line);
  }
  return keys.filter(Boolean);
}

/**
 * 校验给定行的字面量 key 是否都存在于已知词条。
 * @param {Map<number, string>} lines 行号 -> 内容
 * @param {Set<string>} knownKeys 已知词条
 * @returns {{line: number, key: string}[]} 缺失项
 */
export function findMissingI18nKeys(lines, knownKeys) {
  const missing = [];
  for (const [lineNumber, text] of [...lines].sort((a, b) => a[0] - b[0])) {
    for (const key of extractLiteralKeys(text)) {
      if (!knownKeys.has(key)) {
        missing.push({ line: lineNumber, key });
      }
    }
  }
  return missing;
}

/** 变更的受检源码文件（已跟踪 + 未跟踪），按前端相对路径过滤。 */
function changedSourceFiles(repoRoot) {
  const run = (command) => {
    try {
      return execSync(command, {
        cwd: repoRoot,
        encoding: 'utf8',
        stdio: ['ignore', 'pipe', 'ignore'],
      });
    } catch {
      return '';
    }
  };
  const tracked = run('git diff --name-only HEAD');
  const untracked = run('git ls-files --others --exclude-standard');
  const files = new Set(
    [...tracked.split('\n'), ...untracked.split('\n')]
      .map((item) => item.trim())
      .filter(Boolean),
  );
  return [...files].filter((relative) => {
    if (!relative.startsWith('frontend/')) {
      return false;
    }
    if (/\.(test|spec)\.[^.]+$/.test(relative)) {
      return false;
    }
    return sourceExtensions.has(extname(relative));
  });
}

function main() {
  const repoRoot = resolve(defaultRoot, '..');
  const files = changedSourceFiles(repoRoot);
  if (files.length === 0) {
    console.log('[i18n-keys] 无变更源码文件，跳过词条存在性校验');
    return;
  }

  const knownKeys = loadKnownKeys(defaultRoot);
  if (knownKeys.size === 0) {
    console.warn('[i18n-keys] 未能加载 zh-CN 语言包，跳过词条存在性校验');
    return;
  }

  const missing = [];
  for (const relative of files) {
    const absolute = resolve(repoRoot, relative);
    if (!existsSync(absolute)) {
      continue;
    }
    const full = readFileSync(absolute, 'utf8');
    let added = null;
    try {
      added = parseAddedLines(
        execSync(`git diff -U0 HEAD -- "${relative}"`, {
          cwd: repoRoot,
          encoding: 'utf8',
          stdio: ['ignore', 'pipe', 'ignore'],
        }),
      );
    } catch {
      added = null;
    }
    // 未跟踪或 diff 不可用时退化为全文扫描，保证新增文件仍被校验
    const lines =
      added && added.size > 0
        ? added
        : new Map(full.split('\n').map((text, index) => [index + 1, text]));
    for (const item of findMissingI18nKeys(lines, knownKeys)) {
      missing.push({
        ...item,
        file: relative.replaceAll('\\', '/'),
      });
    }
  }

  if (missing.length > 0) {
    console.error(
      `[i18n-keys] 新增代码引用了 ${missing.length} 个不存在的词条：`,
    );
    for (const item of missing) {
      console.error(`  ${item.file}:${item.line} ${item.key}`);
    }
    process.exitCode = 1;
    return;
  }
  console.log(
    `[i18n-keys] 词条存在性校验通过（检查 ${files.length} 个变更文件）`,
  );
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
