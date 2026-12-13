import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import { format, resolveConfig } from 'prettier';

const workspaceRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const baselineDirectory = resolve(
  workspaceRoot,
  '../backend/tests/MudAdmin.ContractTests/Baselines',
);
const constantsDirectory = resolve(
  workspaceRoot,
  'packages/foundation/src/core/constants',
);

/** 超管通配符：后端语义允许，不属于可授权按钮码，不进入基线 */
const ALL_PERMISSION = '*:*:*';

/**
 * 生成物路径（相对 frontend 根）。
 */
export const permissionGeneratedFiles = {
  codes: resolve(constantsDirectory, 'permission-codes.ts'),
  dependencies: resolve(constantsDirectory, 'permission-dependencies.ts'),
};

/**
 * 读取后端权限基线（ContractTests 从控制器元数据导出）。
 * @param {string} directory 基线目录
 * @returns {string[]} 权限码
 */
export function readBaselineCodes(directory = baselineDirectory) {
  const file = resolve(directory, 'permissions.baseline.json');
  if (!existsSync(file)) {
    throw new Error(`缺少权限基线：${file}`);
  }
  const baseline = JSON.parse(readFileSync(file, 'utf8'));
  const codes = baseline.codes ?? [];
  if (codes.length === 0) {
    throw new Error(`权限基线为空：${file}`);
  }
  return codes;
}

/**
 * 读取依赖基线（PermissionDependencyCatalogTests 生成）；缺失时按空对象处理并告警。
 * @param {string} directory 基线目录
 * @returns {Record<string, string[]>} 父码 → 只读依赖码
 */
export function readDependencyBaseline(directory = baselineDirectory) {
  const file = resolve(directory, 'permission-dependencies.json');
  if (!existsSync(file)) {
    console.warn(
      `[gen:permissions] 缺少依赖基线 ${relative(workspaceRoot, file)}，按空依赖生成；` +
        '请先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests',
    );
    return {};
  }
  return JSON.parse(readFileSync(file, 'utf8'));
}

/**
 * 生成两份 TS 源码（未格式化）。
 * @param {string[]} codes 权限码
 * @param {Record<string, string[]>} dependencies 依赖映射
 * @returns {{ file: string, content: string }[]}
 */
export function buildPermissionSources(codes, dependencies) {
  const sortedCodes = [...new Set([ALL_PERMISSION, ...codes])].sort(
    (left, right) => (left < right ? -1 : left > right ? 1 : 0),
  );
  const codesContent = [
    '// 由 scripts/gen-permissions.mjs 从 permissions.baseline.json 生成，禁止手改',
    'export type PermissionCode =',
    ...sortedCodes.map((code) => `  | ${quote(code)}`),
    '',
  ].join('\n');

  const dependencyEntries = Object.entries(dependencies).sort(
    ([left], [right]) => (left < right ? -1 : left > right ? 1 : 0),
  );
  const dependenciesContent = [
    '// 由 scripts/gen-permissions.mjs 从 permission-dependencies.json 生成，禁止手改',
    "import type { PermissionCode } from './permission-codes';",
    '',
    'export const PERMISSION_DEPENDENCIES: Readonly<',
    '  Partial<Record<PermissionCode, readonly PermissionCode[]>>',
    '> = {',
    ...dependencyEntries.map(
      ([code, targets]) =>
        `  ${quote(code)}: [${targets.map((target) => quote(target)).join(', ')}],`,
    ),
    '};',
    '',
  ].join('\n');

  return [
    { content: codesContent, file: permissionGeneratedFiles.codes },
    {
      content: dependenciesContent,
      file: permissionGeneratedFiles.dependencies,
    },
  ];
}

/**
 * 用仓库 prettier 配置格式化，保证生成物与 lint 门禁逐字一致。
 * @param {{ file: string, content: string }[]} sources 未格式化源码
 * @returns {Promise<{ file: string, content: string }[]>}
 */
export async function formatPermissionSources(sources) {
  return Promise.all(
    sources.map(async (source) => {
      const options = (await resolveConfig(source.file)) ?? {};
      return {
        content: await format(source.content, {
          ...options,
          filepath: source.file,
        }),
        file: source.file,
      };
    }),
  );
}

/**
 * 构建生成物内容（不写盘），供门禁比对与单测使用。
 * @param {{ directory?: string }} [options] 基线目录
 * @returns {Promise<{ file: string, content: string }[]>}
 */
export async function buildPermissionFiles(options = {}) {
  const directory = options.directory ?? baselineDirectory;
  const sources = buildPermissionSources(
    readBaselineCodes(directory),
    readDependencyBaseline(directory),
  );
  return formatPermissionSources(sources);
}

async function main() {
  const files = await buildPermissionFiles();
  mkdirSync(constantsDirectory, { recursive: true });
  for (const { file, content } of files) {
    writeFileSync(file, content, 'utf8');
    console.log(
      `已生成 ${relative(workspaceRoot, file)}（${content.split('\n').length - 1} 行）`,
    );
  }
}

function quote(value) {
  return `'${value}'`;
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  await main();
}
