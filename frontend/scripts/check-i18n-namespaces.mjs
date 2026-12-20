import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import { stripComments } from './check-i18n.mjs';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const LANGS = ['en-US', 'zh-CN'];
const SOURCE_EXTENSIONS = new Set(['.ts', '.tsx', '.vue']);
const NAMESPACE_FILE = 'packages/foundation/src/i18n/namespaces.json';
const LANGS_DIR = 'packages/foundation/src/i18n/langs';

/** 各端源码目录：允许引用 core + 自身专属命名空间。 */
const END_SOURCES = {
  admin: ['admin/src'],
  app: ['app/src'],
  home: ['home/src'],
};

/** 共享包同时被多端使用，只能引用 core 命名空间。 */
const SHARED_SOURCES = 'packages';

/** 字面量键：`t('pages.home.x')`、`$t("ui.y")`、`i18n.t(\`menu.z\`)`。动态键无法静态判定，不在门禁范围。 */
const KEY_PATTERN = /(?<![\w$])\$?(?:t|tm)\(\s*['"`]([A-Za-z][\w.-]*)['"`]/g;

/**
 * 读取命名空间分组声明。
 * @param {string} root 工作区根（frontend）
 * @returns {Record<string, string[]>}
 */
export function loadNamespaceGroups(root = defaultRoot) {
  return JSON.parse(readFileSync(resolve(root, NAMESPACE_FILE), 'utf8'));
}

/**
 * 递归收集待扫描文件。
 * @param {string} directory 绝对目录
 * @param {string[]} result 结果数组
 */
function collectFiles(directory, result) {
  if (!existsSync(directory)) {
    return;
  }
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = resolve(directory, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === '__tests__' || entry.name === 'node_modules') {
        continue;
      }
      collectFiles(path, result);
      continue;
    }
    if (!SOURCE_EXTENSIONS.has(extname(entry.name))) {
      continue;
    }
    if (/\.(test|spec)\.[^.]+$/.test(entry.name)) {
      continue;
    }
    result.push(path);
  }
}

/**
 * 用键的各段去匹配登记项，取最长命中。
 * @param {string} key 形如 `pages.ai.agent.title`
 * @param {Map<string, string>} entryToGroup 命名空间 -> 分组
 * @returns {{ group: string, namespace: string } | undefined}
 */
function resolveNamespace(key, entryToGroup) {
  const segments = key.split('.');
  let matched;
  for (const [entry, group] of entryToGroup) {
    const entrySegments = entry.split('/');
    if (
      entrySegments.length > segments.length ||
      !entrySegments.every((segment, index) => segments[index] === segment)
    ) {
      continue;
    }
    if (
      !matched ||
      entrySegments.length > matched.namespace.split('/').length
    ) {
      matched = { group, namespace: entry };
    }
  }
  return matched;
}

/**
 * 收集语言包文件的命名空间。
 * @param {string} root 工作区根
 * @returns {{ lang: string, namespace: string }[]}
 */
function collectLangNamespaces(root) {
  const result = [];
  for (const lang of LANGS) {
    const langRoot = resolve(root, LANGS_DIR, lang);
    if (!existsSync(langRoot)) {
      continue;
    }
    const files = [];
    collectJsonFiles(langRoot, files);
    for (const file of files) {
      result.push({
        lang,
        namespace: relative(langRoot, file)
          .replaceAll('\\', '/')
          .replace(/\.json$/, ''),
      });
    }
  }
  return result;
}

function collectJsonFiles(directory, result) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = resolve(directory, entry.name);
    if (entry.isDirectory()) {
      collectJsonFiles(path, result);
      continue;
    }
    if (extname(entry.name) === '.json') {
      result.push(path);
    }
  }
}

/**
 * 校验语言包命名空间分层：
 * 1. 分组之间不得互相包含（同一命名空间不能既公共又端专属）；
 * 2. 每个语言包文件都必须登记在某个分组里；
 * 3. 各端只能引用 core + 自身专属命名空间，共享包只能引用 core。
 * @param {string} [root] 工作区根（frontend）
 * @param {{ groups?: Record<string, string[]> }} [options]
 * @returns {{ errors: string[], scanned: number }}
 */
export function checkI18nNamespaces(root = defaultRoot, options = {}) {
  const groups = options.groups ?? loadNamespaceGroups(root);
  const errors = [];

  const entryToGroup = new Map();
  for (const [group, entries] of Object.entries(groups)) {
    for (const entry of entries) {
      const owner = entryToGroup.get(entry);
      if (owner) {
        errors.push(`命名空间 ${entry} 同时登记在 ${owner} 与 ${group} 分组`);
        continue;
      }
      entryToGroup.set(entry, group);
    }
  }

  const entries = [...entryToGroup.keys()];
  for (const [entry, group] of entryToGroup) {
    for (const other of entries) {
      if (other === entry) continue;
      if (other.startsWith(`${entry}/`)) {
        errors.push(
          `命名空间 ${entry}（${group}）与 ${other}（${entryToGroup.get(other)}）存在包含关系，分组必须互不重叠`,
        );
      }
    }
  }

  for (const { lang, namespace } of collectLangNamespaces(root)) {
    if (!resolveNamespace(namespace.split('/').join('.'), entryToGroup)) {
      errors.push(
        `${LANGS_DIR}/${lang}/${namespace}.json 未在 ${NAMESPACE_FILE} 中登记`,
      );
    }
  }

  const sources = [];
  for (const [end, directories] of Object.entries(END_SOURCES)) {
    for (const directory of directories) {
      sources.push({
        allowed: new Set(['core', end]),
        directory: resolve(root, directory),
        label: end,
      });
    }
  }
  const sharedRoot = resolve(root, SHARED_SOURCES);
  if (existsSync(sharedRoot)) {
    for (const entry of readdirSync(sharedRoot, { withFileTypes: true })) {
      if (!entry.isDirectory()) continue;
      sources.push({
        allowed: new Set(['core']),
        directory: resolve(sharedRoot, entry.name, 'src'),
        label: `packages/${entry.name}`,
      });
    }
  }

  let scanned = 0;
  for (const { allowed, directory, label } of sources) {
    const files = [];
    collectFiles(directory, files);
    for (const file of files) {
      scanned += 1;
      const relativePath = relative(root, file).replaceAll('\\', '/');
      const source = stripComments(readFileSync(file, 'utf8'));
      source.split('\n').forEach((line, index) => {
        for (const match of line.matchAll(KEY_PATTERN)) {
          const key = match[1];
          const resolved = resolveNamespace(key, entryToGroup);
          if (!resolved) {
            errors.push(
              `${relativePath}:${index + 1} 引用了未登记的命名空间（键 ${key}），请先在 ${NAMESPACE_FILE} 登记`,
            );
            continue;
          }
          if (!allowed.has(resolved.group)) {
            errors.push(
              `${relativePath}:${index + 1} ${label} 引用了 ${resolved.group} 专属命名空间 ${resolved.namespace}（键 ${key}）`,
            );
          }
        }
      });
    }
  }

  return { errors, scanned };
}

function main() {
  const result = checkI18nNamespaces(defaultRoot);

  if (result.scanned === 0) {
    console.error('[i18n] 未扫描到任何源码文件，检查范围配置可能失效。');
    process.exitCode = 1;
    return;
  }

  if (result.errors.length > 0) {
    console.error(`[i18n] 发现 ${result.errors.length} 处命名空间越界：`);
    for (const error of result.errors) {
      console.error(`  ${error}`);
    }
    process.exitCode = 1;
    return;
  }

  console.log(`[i18n] 命名空间分层检查通过（扫描 ${result.scanned} 个文件）`);
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
