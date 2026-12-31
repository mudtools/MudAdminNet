import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const sourceExtensions = new Set(['.ts', '.tsx', '.vue']);
const cjkPattern = /[\u3400-\u4dbf\u4e00-\u9fff]/;

/**
 * 去掉源码中的注释，只保留真正的代码与文案。
 *
 * 项目约定注释必须使用中文，因此中文注释不能算硬编码；这里用最小状态机识别
 * `//`、`/* *\/`、`<!-- -->` 与字符串边界，避免把字符串里的 `//` 误判为注释。
 * @param {string} source 源码
 * @returns {string} 注释被替换为等长空白后的源码（保留行号）
 */
export function stripComments(source) {
  // 先移除 Vue 模板的 HTML 注释，避免模板属性中的引号干扰后续 JS 状态机。
  const withoutHtmlComments = source.replaceAll(/<!--[\s\S]*?-->/g, (match) =>
    match.replaceAll(/[^\n]/g, ' '),
  );
  const chars = [...withoutHtmlComments];
  let state = 'code';
  let lastMeaningful = '';
  let inCharClass = false;

  /** 判断 `/` 是否可能开始一个正则字面量（而非除号或 JSX 闭合标签）。 */
  const canStartRegex = (previous) =>
    previous === '' || '=(,:;[!&|?{};+-*%^~'.includes(previous);

  for (let index = 0; index < chars.length; index += 1) {
    const current = chars[index];
    const next = chars[index + 1];

    if (state === 'code') {
      if (current === '/' && next === '/') {
        state = 'line-comment';
        chars[index] = ' ';
        chars[index + 1] = ' ';
        index += 1;
      } else if (current === '/' && next === '*') {
        state = 'block-comment';
        chars[index] = ' ';
        chars[index + 1] = ' ';
        index += 1;
      } else if (current === '<' && next === '!') {
        state = 'html-comment';
        chars[index] = ' ';
        chars[index + 1] = ' ';
        index += 1;
      } else if (current === '/' && canStartRegex(lastMeaningful)) {
        state = 'regex';
        inCharClass = false;
      } else if (current === "'") {
        state = 'single-quote';
      } else if (current === '"') {
        state = 'double-quote';
      } else if (current === '`') {
        state = 'template';
      }
      if (!/\s/.test(current)) {
        lastMeaningful = current;
      }
      continue;
    }

    if (state === 'regex') {
      // 正则字面量不允许跨行，遇到换行说明是误判（如 JSX 自闭合标签），立即回到代码态。
      if (current === '\n') {
        state = 'code';
        continue;
      }
      if (current === '\\') {
        index += 1;
      } else if (current === '[') {
        inCharClass = true;
      } else if (current === ']') {
        inCharClass = false;
      } else if (current === '/' && !inCharClass) {
        state = 'code';
        lastMeaningful = '/';
      }
      continue;
    }

    if (state === 'line-comment') {
      if (current === '\n') {
        state = 'code';
      } else {
        chars[index] = ' ';
      }
      continue;
    }

    if (state === 'block-comment') {
      if (current === '*' && next === '/') {
        chars[index] = ' ';
        chars[index + 1] = ' ';
        index += 1;
        state = 'code';
      } else if (current !== '\n') {
        chars[index] = ' ';
      }
      continue;
    }

    if (state === 'html-comment') {
      if (current === '-' && next === '-' && chars[index + 2] === '>') {
        chars[index] = ' ';
        chars[index + 1] = ' ';
        chars[index + 2] = ' ';
        index += 2;
        state = 'code';
      } else if (current !== '\n') {
        chars[index] = ' ';
      }
      continue;
    }

    // 字符串状态：中文仍然要检测，只处理转义与结束符。
    if (current === '\\') {
      index += 1;
      continue;
    }
    // 单双引号字符串在 JS 中不允许跨行，遇到换行说明状态机误判，及时回到代码态。
    if (current === '\n' && state !== 'template') {
      state = 'code';
      continue;
    }
    if (
      (state === 'single-quote' && current === "'") ||
      (state === 'double-quote' && current === '"') ||
      (state === 'template' && current === '`')
    ) {
      state = 'code';
    }
  }

  return chars.join('');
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
    if (!sourceExtensions.has(extname(entry.name))) {
      continue;
    }
    if (/\.(test|spec)\.[^.]+$/.test(entry.name)) {
      continue;
    }
    result.push(path);
  }
}

/**
 * 扫描中文硬编码。
 *
 * 白名单按“目录前缀”配置：模块迁移完成后从白名单删除对应前缀，该模块立即转为强制门禁，
 * 避免在存量 395 处未迁移时一次性开启导致必红。
 * @param {string} [root] 工作区根（frontend）
 * @param {{ allowedPrefixes?: string[], strict?: boolean }} [options]
 * @returns {{ errors: string[], warnings: string[], scanned: number }}
 */
export function checkHardcodedCjk(root = defaultRoot, options = {}) {
  const allowedPrefixes = options.allowedPrefixes ?? [];
  const strict = options.strict ?? false;
  const files = [];
  for (const directory of [
    'admin/src/views',
    'home/src',
    'app/src',
    'packages/shell/src',
    'packages/ui/src',
  ]) {
    collectFiles(resolve(root, directory), files);
  }

  const errors = [];
  const warnings = [];
  for (const file of files) {
    const relativePath = file.slice(root.length + 1).replaceAll('\\', '/');
    const allowed = allowedPrefixes.some(
      (prefix) => relativePath === prefix || relativePath.startsWith(prefix),
    );
    const rawLines = readFileSync(file, 'utf8').split('\n');
    const source = stripComments(rawLines.join('\n'));
    source.split('\n').forEach((line, index) => {
      // 中文作为对象键（如后端枚举值 `用户: {...}`）不是用户可见文案，先剔除再检测。
      const withoutChineseKeys = line.replaceAll(
        /[\u4e00-\u9fa5]+(?=\s*:)/g,
        '',
      );
      if (!cjkPattern.test(withoutChineseKeys)) {
        return;
      }
      // 精确豁免：日志、依赖后端中文错误串等无法词条化的场景，用 `i18n-ignore` 标注。
      // 允许标注在多行表达式起始行（如跨行 console.error），因此回看最近 5 行。
      if (
        rawLines
          .slice(Math.max(0, index - 4), index + 1)
          .some((rawLine) => rawLine.includes('i18n-ignore'))
      ) {
        return;
      }
      const message = `${relativePath}:${index + 1} 中文硬编码：${line.trim()}`;
      if (allowed && !strict) {
        warnings.push(message);
      } else {
        errors.push(message);
      }
    });
  }

  return { errors, warnings, scanned: files.length };
}

/**
 * 读取白名单配置，文件不存在时视为空白名单（全部强制）。
 * @param {string} root 工作区根
 * @returns {{ allowedPrefixes: string[], strict: boolean }}
 */
function loadWhitelist(root) {
  const path = resolve(root, 'scripts/i18n-hardcode-whitelist.json');
  if (!existsSync(path)) {
    return { allowedPrefixes: [], strict: true };
  }
  const config = JSON.parse(readFileSync(path, 'utf8'));
  return {
    allowedPrefixes: config.allowedPrefixes ?? [],
    strict: config.strict ?? false,
  };
}

function main() {
  const whitelist = loadWhitelist(defaultRoot);
  const result = checkHardcodedCjk(defaultRoot, whitelist);

  if (result.warnings.length > 0) {
    console.warn(
      `[i18n] 白名单内仍有 ${result.warnings.length} 处中文待迁移（前 10 条）：`,
    );
    for (const warning of result.warnings.slice(0, 10)) {
      console.warn(`  ${warning}`);
    }
  }

  if (result.scanned === 0) {
    console.error('[i18n] 未扫描到任何源码文件，检查范围配置可能失效。');
    process.exitCode = 1;
    return;
  }

  if (result.errors.length > 0) {
    console.error(
      `[i18n] 发现 ${result.errors.length} 处中文硬编码（已迁移模块不得再写中文）：`,
    );
    for (const error of result.errors) {
      console.error(`  ${error}`);
    }
    process.exitCode = 1;
    return;
  }

  console.log(`[i18n] 中文硬编码检查通过（扫描 ${result.scanned} 个文件）`);
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
