import { readdir, readFile, writeFile } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import chalk from 'chalk';

const rootDir = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const ROOT_PACKAGE_FILE = join(rootDir, 'package.json');

// 命令行参数
const args = new Set(process.argv.slice(2));
const CHECK_ONLY = args.has('--check'); // 校验模式：只比对不写入，不一致时退出码 1

/**
 * 递归收集 workspace 内所有 package.json（排除 node_modules 与根包）
 * `internal/` 下的 @vben/* 工程配置包沿用上游 Vben 版本号，不参与同步
 * @param {string} dir
 * @param {string[]} acc
 * @returns {Promise<string[]>}
 */
async function collectPackageFiles(dir, acc = []) {
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    if (!entry.isDirectory() || entry.name === 'node_modules') continue;
    if (dir === rootDir && entry.name === 'internal') continue;
    const child = join(dir, entry.name);
    const manifest = join(child, 'package.json');
    try {
      await readFile(manifest, 'utf8');
      acc.push(manifest);
    } catch {
      // 目录下没有 package.json，继续向下找
    }
    await collectPackageFiles(child, acc);
  }
  return acc;
}

async function main() {
  const rootManifest = JSON.parse(await readFile(ROOT_PACKAGE_FILE, 'utf8'));
  const version = rootManifest.version;
  if (!version) {
    console.error(
      chalk.red('❌ 根 package.json 缺少 version 字段，无法作为版本源'),
    );
    process.exit(1);
  }

  const files = await collectPackageFiles(rootDir);
  const changed = [];

  for (const file of files) {
    const raw = await readFile(file, 'utf8');
    const manifest = JSON.parse(raw);
    if (manifest.version === version) continue;

    changed.push({
      file: file.slice(rootDir.length + 1),
      from: manifest.version,
      to: version,
    });
    if (CHECK_ONLY) continue;

    // 仅改写 version 字段，按 2 空格缩进保留其余内容
    const updated = `${JSON.stringify({ ...manifest, version }, null, 2)}\n`;
    await writeFile(file, updated, 'utf8');
  }

  if (CHECK_ONLY) {
    if (changed.length === 0) {
      console.log(
        chalk.green(`✅ 所有 workspace 包版本均与根包一致（${version}）`),
      );
      return;
    }
    for (const item of changed) {
      console.log(
        chalk.yellow(`  ${item.file}: ${item.from} → 应为 ${item.to}`),
      );
    }
    console.error(
      chalk.red(
        `❌ ${changed.length} 个包版本与根包 ${version} 不一致，请运行 pnpm set:version 同步`,
      ),
    );
    process.exit(1);
  }

  if (changed.length === 0) {
    console.log(
      chalk.green(`✅ 所有 workspace 包版本均已是 ${version}，无需更新`),
    );
    return;
  }
  for (const item of changed) {
    console.log(
      `  ${chalk.yellow(item.file)}: ${item.from} → ${chalk.green(item.to)}`,
    );
  }
  console.log(
    chalk.cyan(
      `📌 已将 ${changed.length} 个包版本同步为 ${version}（版本源：根 package.json）`,
    ),
  );
}

main().catch((error) => {
  console.error(chalk.red(`💥 执行出错: ${error.stack || error.message}`));
  process.exit(1);
});
