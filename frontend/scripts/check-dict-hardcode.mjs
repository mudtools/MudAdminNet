import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const configFile = resolve(root, 'scripts/dict-hardcode-allowlist.json');

const OPTION_PATTERN =
  /(?:const|let|var)\s+([A-Za-z0-9_$]+)\s*(?::\s*[^=\n]+)?=\s*\[/g;
const RECORD_PATTERN =
  /(?:const|let|var)\s+([A-Za-z0-9_$]+)\s*:\s*Record<[^>\n]+,\s*string>\s*=/g;

/**
 * 从 openIndex 的括号开始，提取配对块内容（含首尾括号），忽略字符串与注释里的括号。
 */
export function extractBalancedBlock(text, openIndex, openChar, closeChar) {
  let depth = 0;
  let quote = null;
  for (let index = openIndex; index < text.length; index += 1) {
    const char = text[index];
    if (quote) {
      if (char === '\\') {
        index += 1;
      } else if (char === quote) {
        quote = null;
      }
      continue;
    }
    if (char === "'" || char === '"' || char === '`') {
      quote = char;
      continue;
    }
    if (char === '/' && text[index + 1] === '/') {
      const newline = text.indexOf('\n', index);
      index = newline === -1 ? text.length : newline;
      continue;
    }
    if (char === '/' && text[index + 1] === '*') {
      const end = text.indexOf('*/', index);
      index = end === -1 ? text.length : end + 1;
      continue;
    }
    if (char === openChar) {
      depth += 1;
    } else if (char === closeChar) {
      depth -= 1;
      if (depth === 0) {
        return text.slice(openIndex, index + 1);
      }
    }
  }
  return text.slice(openIndex);
}

/** 统计字符偏移对应的行号（1 起）。 */
export function lineNumberAt(text, index) {
  return text.slice(0, index).split('\n').length;
}

function walk(directory) {
  if (!existsSync(directory)) {
    return [];
  }
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = resolve(directory, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === '__tests__' || entry.name === 'node_modules') {
        return [];
      }
      return walk(full);
    }
    return ['.ts', '.vue'].includes(extname(entry.name)) ? [full] : [];
  });
}

export function collectFiles(config, rootDir = root) {
  return config.watchedRoots.flatMap((watched) => {
    const directory = resolve(rootDir, watched);
    if (!existsSync(directory)) {
      return [];
    }
    return walk(directory).map((file) => ({
      file,
      path: relative(rootDir, file).split(sep).join('/'),
    }));
  });
}

/**
 * 扫描硬编码枚举：`*Options = [{ label, value }]` 选项数组与 `*Keys: Record<..., string>` 标签映射。
 * 返回候选列表 { path, line, symbol, kind }。
 */
export function scanCandidates(files) {
  const candidates = [];
  for (const { file, path } of files) {
    const text = readFileSync(file, 'utf8');
    let match;

    OPTION_PATTERN.lastIndex = 0;
    while ((match = OPTION_PATTERN.exec(text))) {
      const [, symbol] = match;
      if (!symbol.endsWith('Options')) continue;
      const openIndex = match.index + match[0].length - 1;
      const body = extractBalancedBlock(text, openIndex, '[', ']');
      if (/label\s*:/.test(body)) {
        candidates.push({
          kind: 'options',
          line: lineNumberAt(text, match.index),
          path,
          symbol,
        });
      }
    }

    RECORD_PATTERN.lastIndex = 0;
    while ((match = RECORD_PATTERN.exec(text))) {
      const [, symbol] = match;
      if (!/keys$/i.test(symbol)) continue;
      const openIndex = match.index + match[0].length;
      const braceIndex = text.indexOf('{', openIndex);
      if (braceIndex === -1) continue;
      const body = extractBalancedBlock(text, braceIndex, '{', '}');
      if (/:\s*(['"])/.test(body)) {
        candidates.push({
          kind: 'record',
          line: lineNumberAt(text, match.index),
          path,
          symbol,
        });
      }
    }
  }
  return candidates;
}

/**
 * 校验硬编码枚举门禁：未登记的一律失败，已登记豁免只报告。
 * 返回 { errors, candidates, exempted }，供 CLI 与单测共用。
 */
export function checkDictHardcode(rootDir = root, config = loadConfig()) {
  const entries = config.entries ?? {};
  const candidates = scanCandidates(collectFiles(config, rootDir));
  const errors = [];
  const exempted = [];

  for (const candidate of candidates) {
    const key = `${candidate.path}:${candidate.symbol}`;
    if (entries[key]) {
      exempted.push({ ...candidate, reason: entries[key].reason });
      continue;
    }
    const kindText =
      candidate.kind === 'options' ? '选项数组' : '枚举到文案键映射';
    errors.push(
      `${candidate.path}:${candidate.line} ${candidate.symbol} 是硬编码${kindText}（${key}）。` +
        '新业务枚举请改用字典渲染；如属 UI 偏好或协议常量等无需字典的场景，' +
        '在 scripts/dict-hardcode-allowlist.json 登记并写明原因。',
    );
  }

  return { candidates, errors, exempted };
}

export function loadConfig() {
  return JSON.parse(readFileSync(configFile, 'utf8'));
}

function main() {
  if (!existsSync(configFile)) {
    console.error(
      '缺少 scripts/dict-hardcode-allowlist.json，无法执行硬编码枚举检查。',
    );
    process.exit(1);
  }

  if (collectFiles(loadConfig()).length === 0) {
    console.error(
      '硬编码枚举检查失败：未扫描到任何受控文件，请检查 watchedRoots 配置。',
    );
    process.exit(1);
  }

  if (process.argv.includes('--report')) {
    const { candidates, exempted } = checkDictHardcode();
    const keys = new Set(exempted.map((item) => `${item.path}:${item.symbol}`));
    console.log(
      candidates
        .map((item) => {
          const key = `${item.path}:${item.symbol}`;
          const mark = keys.has(key) ? '[豁免]' : '[未登记]';
          return `${mark} ${key} (${item.line})`;
        })
        .join('\n'),
    );
    return;
  }

  const { errors, exempted } = checkDictHardcode();
  if (errors.length > 0) {
    console.error(['硬编码枚举检查失败：', ...errors].join('\n'));
    process.exit(1);
  }
  console.log(
    `硬编码枚举检查通过（${exempted.length} 个已登记豁免，0 个未登记）。`,
  );
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
