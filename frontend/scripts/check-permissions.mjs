import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

import { buildPermissionFiles } from './gen-permissions.mjs';

const workspaceRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');

/** 权限码形态：至少两段、冒号分隔、字母开头（用于过滤路由 meta 里的普通字符串；通配符 *:*:* 因此不匹配） */
const permissionCodePattern = /^[A-Za-z][\w-]*(?::[A-Za-z][\w-]*)+$/;

/** 扫描根：三端 + 共享包 */
const sourceRoots = ['admin/src', 'home/src', 'app/src', 'packages'];

/** 只扫描这些扩展名（.js 无权限字面量，避免把构建脚本算进来） */
const sourceExtensions = new Set(['.ts', '.tsx', '.vue']);

/** 扫描结果低于该数量视为门禁失效（防止路径写错后空扫描通过） */
const minimumReferences = 100;

/**
 * 递归收集待扫描文件。
 * @param {string} directory 绝对目录
 * @param {string[]} result 结果数组
 */
function walk(directory, result) {
  if (!existsSync(directory)) {
    return;
  }
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    if (['dist', 'node_modules'].includes(entry.name)) {
      continue;
    }
    const full = resolve(directory, entry.name);
    if (entry.isDirectory()) {
      if (entry.name !== '__tests__') {
        walk(full, result);
      }
      continue;
    }
    if (!sourceExtensions.has(extname(entry.name))) {
      continue;
    }
    if (/\.(test|spec)\.[^.]+$/.test(entry.name)) {
      continue;
    }
    result.push(full);
  }
}

/**
 * 计算下标所在行号（1 起）。
 * @param {string} text 源码
 * @param {number} index 下标
 * @returns {number} 行号
 */
function lineOf(text, index) {
  let line = 1;
  for (let cursor = 0; cursor < index; cursor += 1) {
    if (text[cursor] === '\n') {
      line += 1;
    }
  }
  return line;
}

/**
 * 从模板属性表达式中提取静态权限码；变量与模板字符串动态段自动忽略。
 * @param {string} expression 属性值，如 `['system:role:add']`
 * @returns {string[]} 权限码
 */
function staticCodesOf(expression) {
  const codes = [];
  const literals = /'([^'\\\n]*)'|"([^"\\\n]*)"/g;
  for (const match of expression.matchAll(literals)) {
    const value = match[1] ?? match[2] ?? '';
    // 通配符不匹配 permissionCodePattern（数字/符号开头），天然被忽略
    if (permissionCodePattern.test(value)) {
      codes.push(value);
    }
  }
  return codes;
}

/**
 * 解析 .vue 的 script 块（含 `<script setup>`）。
 * @param {string} text 源码
 * @returns {{ content: string, baseLine: number }[]} script 块
 */
function scriptBlocks(text) {
  const blocks = [];
  for (const match of text.matchAll(/<script\b[^>]*>([\s\S]*?)<\/script>/g)) {
    const start = (match.index ?? 0) + match[0].indexOf('>') + 1;
    blocks.push({ baseLine: lineOf(text, start), content: match[1] ?? '' });
  }
  return blocks;
}

/**
 * 从 TS/TSX 源码中收集 hasAccessByCodes 与 permission 字段的静态权限码。
 * @param {string} file 文件名（用于错误定位）
 * @param {string} content 源码
 * @param {number} baseLine 代码块起始行（.vue script 块偏移）
 * @returns {{ file: string, line: number, code: string }[]} 引用
 */
function collectFromScript(file, content, baseLine) {
  const references = [];
  const source = ts.createSourceFile(
    file.endsWith('.tsx') ? `${file}.tsx` : `${file}.ts`,
    content,
    ts.ScriptTarget.Latest,
    true,
    file.endsWith('.tsx') ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
  );

  /** @param {import('typescript').Node} node */
  function visit(node) {
    if (ts.isCallExpression(node) && node.arguments.length > 0) {
      const callee = ts.isPropertyAccessExpression(node.expression)
        ? node.expression.name.text
        : ts.isIdentifier(node.expression)
          ? node.expression.text
          : '';
      if (callee === 'hasAccessByCodes') {
        collectStringLiterals(node.arguments[0]).forEach((code) =>
          references.push({ code, line: lineOfNode(node) }),
        );
      }
    }
    if (ts.isPropertyAssignment(node) && node.name) {
      const name = ts.isIdentifier(node.name)
        ? node.name.text
        : ts.isStringLiteral(node.name)
          ? node.name.text
          : '';
      if (name === 'permission') {
        collectStringLiterals(node.initializer).forEach((code) =>
          references.push({ code, line: lineOfNode(node) }),
        );
      }
    }
    ts.forEachChild(node, visit);
  }

  /**
   * @param {import('typescript').Node} node 节点
   * @returns {number} 行号
   */
  function lineOfNode(node) {
    return (
      source.getLineAndCharacterOfPosition(node.getStart(source)).line +
      baseLine
    );
  }

  /**
   * 收集数组/字符串字面量中的静态码。
   * @param {import('typescript').Node | undefined} node 表达式
   * @returns {string[]} 权限码
   */
  function collectStringLiterals(node) {
    if (!node) {
      return [];
    }
    let value = node;
    while (
      ts.isParenthesizedExpression(value) ||
      ts.isAsExpression(value) ||
      ts.isSatisfiesExpression(value)
    ) {
      value = value.expression;
    }
    if (
      ts.isStringLiteral(value) ||
      ts.isNoSubstitutionTemplateLiteral(value)
    ) {
      return permissionCodePattern.test(value.text) ? [value.text] : [];
    }
    if (ts.isArrayLiteralExpression(value)) {
      return value.elements.flatMap((element) =>
        ts.isStringLiteral(element) ||
        ts.isNoSubstitutionTemplateLiteral(element)
          ? permissionCodePattern.test(element.text)
            ? [element.text]
            : []
          : [],
      );
    }
    return [];
  }

  visit(source);
  return references.map((reference) => ({ ...reference, file }));
}

/**
 * 收集源码中的全部权限码引用（四类写法）。
 * - `.vue` 模板：`v-access:code="['...']"`、`:permission="['...']"`；
 * - `.vue` / `.ts` / `.tsx` 脚本：`hasAccessByCodes([...])`、`permission: '...'`。
 * @param {{ file: string, text: string }[]} sources 源码
 * @returns {{ file: string, line: number, code: string }[]} 引用
 */
export function collectPermissionReferences(sources) {
  const references = [];
  for (const { file, text } of sources) {
    if (file.endsWith('.vue')) {
      const attributes = /\s(?:v-access:code|:permission)\s*=\s*"([^"]*)"/g;
      for (const match of text.matchAll(attributes)) {
        const line = lineOf(text, match.index ?? 0);
        staticCodesOf(match[1] ?? '').forEach((code) =>
          references.push({ code, file, line }),
        );
      }
      for (const block of scriptBlocks(text)) {
        references.push(
          ...collectFromScript(file, block.content, block.baseLine),
        );
      }
      continue;
    }
    references.push(...collectFromScript(file, text, 1));
  }
  return references;
}

/**
 * 校验权限码引用与生成物漂移。
 * @param {object} input 入参
 * @param {{ file: string, text: string }[]} input.sources 源码
 * @param {Set<string>} input.codes 权限基线
 * @param {{ file: string, content: string }[]} [input.expectedFiles] 期望生成物
 * @param {(file: string, encoding: string) => string} [input.readFile] 读文件（单测注入）
 * @returns {{ references: object[], unknown: object[], drift: string[] }} 结果
 */
export function checkPermissionSources(input) {
  const readFile = input.readFile ?? readFileSync;
  const references = collectPermissionReferences(input.sources);
  const unknown = references.filter(
    (reference) => !input.codes.has(reference.code),
  );
  const drift = (input.expectedFiles ?? [])
    .filter(({ file, content }) => {
      let actual = null;
      try {
        actual = readFile(file, 'utf8');
      } catch {
        actual = null;
      }
      return actual !== content;
    })
    .map(({ file }) => file);
  return { drift, references, unknown };
}

async function main() {
  const files = [];
  sourceRoots.forEach((root) => walk(resolve(workspaceRoot, root), files));
  const sources = files.map((file) => ({
    file,
    text: readFileSync(file, 'utf8'),
  }));

  const baseline = JSON.parse(
    readFileSync(
      resolve(
        workspaceRoot,
        '../backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json',
      ),
      'utf8',
    ),
  );
  const result = checkPermissionSources({
    codes: new Set(baseline.codes ?? []),
    expectedFiles: await buildPermissionFiles(),
    sources,
  });

  if (result.references.length < minimumReferences) {
    console.error(
      `权限码提取结果过少（${result.references.length}），拒绝以空扫描通过门禁。`,
    );
    process.exitCode = 1;
    return;
  }
  if (result.unknown.length > 0) {
    console.error(
      `前端使用了后端基线中不存在的权限码（${result.unknown.length} 处）：`,
    );
    for (const item of result.unknown.slice(0, 100)) {
      console.error(
        `  ${relative(workspaceRoot, item.file)}:${item.line} ${item.code}`,
      );
    }
    if (result.unknown.length > 100) {
      console.error(`  ……另有 ${result.unknown.length - 100} 处`);
    }
    process.exitCode = 1;
    return;
  }
  if (result.drift.length > 0) {
    console.error('权限码生成物与基线不一致，请执行 pnpm gen:permissions：');
    for (const file of result.drift) {
      console.error(`  ${relative(workspaceRoot, file)}`);
    }
    process.exitCode = 1;
    return;
  }

  console.log(
    `权限码门禁通过：${result.references.length} 处引用全部命中基线，生成物与基线一致。`,
  );
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  await main();
}
