import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = resolve(frontendRoot, '..');
const dictEnumFile = resolve(
  frontendRoot,
  'packages/foundation/src/core/constants/dict-enum.ts',
);

/** 与 check-dict-hardcode.mjs 同口径的括号配对提取。 */
function extractBalancedBlock(text, openIndex, openChar, closeChar) {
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

/**
 * 收集后端安装种子声明的字典类型（含 Demo 标记）。
 * 返回 [{ demo, file, name, type }]。
 */
export function collectSeedDictTypes(repo = repoRoot) {
  const files = [
    resolve(repo, 'backend/framework/MudAdmin.Seeding/InstallSeedData.cs'),
  ];
  const modulesDir = resolve(repo, 'backend/modules');
  if (existsSync(modulesDir)) {
    for (const module of readdirSync(modulesDir)) {
      const installDir = resolve(modulesDir, module, 'Core/Install');
      if (!existsSync(installDir)) continue;
      for (const entry of readdirSync(installDir)) {
        if (/InstallSeedContributor\.cs$/.test(entry)) {
          files.push(resolve(installDir, entry));
        }
      }
    }
  }

  const rows = [];
  const rowPattern =
    /new\(\s*(?:\d+L?|InstallSeedIdRanges\.[\w+\s+L]+)\s*,\s*"([^"]+)"\s*,\s*"([a-z][a-z0-9_]*)"(?:,\s*Demo:\s*(true|false))?/g;

  for (const file of files) {
    if (!existsSync(file)) continue;
    const text = readFileSync(file, 'utf8');
    const marker = text.match(/DictTypes(?:[^=\n])*=>\s*\[/);
    if (!marker) continue;
    const startIndex = text.indexOf('[', marker.index + marker[0].length - 1);
    const block = extractBalancedBlock(text, startIndex, '[', ']');
    let match;
    rowPattern.lastIndex = 0;
    while ((match = rowPattern.exec(block))) {
      rows.push({
        demo: match[3] === 'true',
        file: relative(repo, file).split(sep).join('/'),
        name: match[1],
        type: match[2],
      });
    }
  }
  return rows;
}

/** 解析前端 DictEnum 的 code 集合。 */
export function loadDictEnumCodes(file = dictEnumFile) {
  const text = readFileSync(file, 'utf8');
  return new Set(
    [...text.matchAll(/^\s*[A-Z0-9_]+:\s*'([a-z][a-z0-9_]*)'/gm)].map(
      (match) => match[1],
    ),
  );
}

/**
 * 校验字典登记一致性：种子中的非演示类型必须在 DictEnum 登记，反之亦然。
 * 返回 { errors, seedTypes, unregistered, unused }，供 CLI 与单测共用。
 */
export function checkDictRegistry(
  repo = repoRoot,
  dictEnumPath = dictEnumFile,
) {
  const seeds = collectSeedDictTypes(repo);
  const enumCodes = existsSync(dictEnumPath)
    ? loadDictEnumCodes(dictEnumPath)
    : new Set();
  const seedCodes = new Set(seeds.map((row) => row.type));

  const unregistered = seeds.filter(
    (row) => !row.demo && !enumCodes.has(row.type),
  );
  const unused = [...enumCodes].filter((code) => !seedCodes.has(code));

  const errors = [
    ...unregistered.map(
      (row) =>
        `${row.file} 声明的字典类型 ${row.type}（${row.name}）未在 packages/foundation/src/core/constants/dict-enum.ts 登记。` +
        '新增业务字典请同步登记 DictEnum 映射；纯演示数据请标记 Demo: true。',
    ),
    ...unused.map(
      (code) =>
        `DictEnum 登记的 ${code} 在 backend 安装种子中不存在，属于失效映射，请删除或补种子。`,
    ),
  ];

  return { errors, seedTypes: seeds, unregistered, unused };
}

function main() {
  if (!existsSync(dictEnumFile)) {
    console.error('缺少 packages/foundation/src/core/constants/dict-enum.ts。');
    process.exit(1);
  }

  if (process.argv.includes('--report')) {
    const { seedTypes, unregistered, unused } = checkDictRegistry();
    console.log(
      `种子字典类型 ${seedTypes.length} 个，DictEnum 登记 ${loadDictEnumCodes().size} 个`,
    );
    console.log(`未登记 ${unregistered.length} 个：`);
    console.log(
      unregistered.map((row) => `  ${row.type} (${row.file})`).join('\n'),
    );
    console.log(`失效映射 ${unused.length} 个：`);
    console.log(unused.map((code) => `  ${code}`).join('\n'));
    return;
  }

  const { errors } = checkDictRegistry();
  if (errors.length > 0) {
    console.error(['字典登记一致性检查失败：', ...errors].join('\n'));
    process.exit(1);
  }
  console.log('字典登记一致性检查通过。');
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
