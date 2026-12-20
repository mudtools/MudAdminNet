import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const configFile = resolve(root, 'scripts/component-budgets.json');

/** 去掉文件末尾换行造成的空行，与 Get-Content 行数口径一致 */
export function countLines(content) {
  const lines = content.split(/\r?\n/);
  if (lines.length > 1 && lines[lines.length - 1] === '') {
    lines.pop();
  }
  return lines.length;
}

/** 统计 <script setup> 标签之间的行数；没有 setup 脚本时返回 0 */
export function countScriptSetup(content) {
  const match = content.match(
    /<script\b[^>]*\bsetup\b[^>]*>([\s\S]*?)<\/script>/i,
  );
  if (!match) {
    return 0;
  }
  return countLines(match[1]);
}

export function isSubComponent(relativePath) {
  const segments = relativePath.split(/[\\/]/);
  return segments.includes('components') || segments.includes('steps');
}

export function measureFile(file) {
  const content = readFileSync(file, 'utf8');
  const total = countLines(content);
  const script = extname(file) === '.vue' ? countScriptSetup(content) : total;
  return { script, total };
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
 * 校验结构预算：切片硬上限、P2 基线只降不升、新结构文件默认预算。
 * 返回 { errors, rows }，供 CLI 与单测共用。
 */
export function checkBudgets(rootDir = root, config = loadConfig()) {
  const errors = [];
  const rows = [];

  for (const { file, path } of collectFiles(config, rootDir)) {
    const { script, total } = measureFile(file);
    const entry = config.entries?.[path];
    const baseline = config.baselines?.[path];
    const exemptLimit = config.exempt?.[path];
    const isExempt = exemptLimit !== undefined && total <= exemptLimit;

    if (entry) {
      if (total > entry.total) {
        errors.push(`${path} 总行数 ${total} 超过切片上限 ${entry.total}。`);
      }
      if (entry.script && script > entry.script) {
        errors.push(
          `${path} 脚本行数 ${script} 超过切片上限 ${entry.script}。`,
        );
      }
    }

    if (baseline !== undefined && total > baseline) {
      errors.push(`${path} 总行数 ${total} 超过已登记基线 ${baseline}。`);
    }

    if (!entry && !isExempt) {
      if (extname(file) === '.vue') {
        const limit = isSubComponent(path)
          ? (config.defaults?.subSfc ?? 500)
          : (config.defaults?.sfc ?? 600);
        if (total > limit) {
          errors.push(`${path} 总行数 ${total} 超过默认预算 ${limit}。`);
        }
        if (script > (config.defaults?.scriptSetup ?? 250)) {
          errors.push(
            `${path} 脚本行数 ${script} 超过默认预算 ${config.defaults?.scriptSetup ?? 250}。`,
          );
        }
      } else if (total > (config.defaults?.ts ?? 350)) {
        errors.push(
          `${path} 行数 ${total} 超过组合式函数预算 ${config.defaults?.ts ?? 350}。`,
        );
      }
    }

    rows.push(`${path} 总行数 ${total} / 脚本 ${script}`);
  }

  return { errors, rows };
}

export function loadConfig() {
  return JSON.parse(readFileSync(configFile, 'utf8'));
}

function main() {
  if (!existsSync(configFile)) {
    console.error(
      '缺少 scripts/component-budgets.json，无法执行结构预算检查。',
    );
    process.exit(1);
  }

  if (process.argv.includes('--report')) {
    const { rows } = checkBudgets();
    console.log(rows.join('\n'));
    return;
  }

  const { errors, rows } = checkBudgets();
  if (rows.length === 0) {
    console.error(
      '结构预算检查失败：未扫描到任何受控文件，请检查 watchedRoots 配置。',
    );
    process.exit(1);
  }
  if (errors.length > 0) {
    console.error(['结构预算检查失败：', ...errors].join('\n'));
    process.exit(1);
  }
  console.log([`结构预算检查通过（${rows.length} 个文件）。`].join('\n'));
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
