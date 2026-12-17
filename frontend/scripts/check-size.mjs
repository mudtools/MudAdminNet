import { execSync } from 'node:child_process';
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const baselineFile = resolve(root, 'scripts/size-baseline.json');
const apps = [
  { name: 'admin', directory: resolve(root, 'admin/dist'), base: '/admin/' },
  { name: 'biz', directory: resolve(root, 'home/dist'), base: '/biz/' },
  {
    name: 'app',
    directory: resolve(root, 'app/dist'),
    base: '/m/',
    exclude: [resolve(root, 'app/dist/app')],
  },
  {
    name: 'app-native',
    directory: resolve(root, 'app/dist/app'),
    base: './',
  },
];

function walk(directory, excluded = []) {
  if (
    !existsSync(directory) ||
    excluded.some(
      (path) => path === directory || directory.startsWith(`${path}${sep}`),
    )
  ) {
    return [];
  }
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full, excluded) : [full];
  });
}

function gzipSize(buffer) {
  return gzipSync(buffer, { level: 9 }).length;
}

function measure(app) {
  const files = walk(app.directory, app.exclude);
  const assets = files.filter((file) =>
    ['.css', '.js'].includes(extname(file)),
  );
  const indexFile = resolve(app.directory, 'index.html');
  const index = existsSync(indexFile) ? readFileSync(indexFile, 'utf8') : '';
  const references = [...index.matchAll(/(?:src|href)=["']([^"']+)["']/g)]
    .map((match) => match[1])
    .filter((url) => ['.css', '.js'].includes(extname(url.split('?')[0])))
    .map((url) =>
      resolve(app.directory, url.replace(app.base, '').replace(/^\//, '')),
    )
    .filter((file) => existsSync(file));
  const uniqueReferences = [...new Set(references)];
  return {
    initialGzipBytes: uniqueReferences.reduce(
      (sum, file) => sum + gzipSize(readFileSync(file)),
      0,
    ),
    totalGzipBytes: assets.reduce(
      (sum, file) => sum + gzipSize(readFileSync(file)),
      0,
    ),
    totalRawBytes: assets.reduce(
      (sum, file) => sum + readFileSync(file).length,
      0,
    ),
  };
}

/**
 * 读取当前提交短哈希，便于识别体积基线的来源版本
 */
function currentSourceCommit() {
  try {
    return execSync('git rev-parse --short HEAD', {
      cwd: root,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim();
  } catch {
    return undefined;
  }
}

if (process.argv.includes('--update')) {
  const previous = existsSync(baselineFile)
    ? JSON.parse(readFileSync(baselineFile, 'utf8'))
    : {};
  const baseline = {
    maxRatio: previous.maxRatio ?? 1.05,
    sourceCommit: currentSourceCommit() ?? previous.sourceCommit,
    version: 1,
    apps: { ...previous.apps },
  };
  for (const app of apps) {
    if (!existsSync(resolve(app.directory, 'index.html'))) continue;
    baseline.apps[app.name] = measure(app);
  }
  writeFileSync(baselineFile, `${JSON.stringify(baseline, null, 2)}\n`);
  console.log(`体积基线已写入 ${relative(root, baselineFile)}。`);
  process.exit(0);
}

if (!existsSync(baselineFile)) {
  console.error(
    '缺少 scripts/size-baseline.json；首次建立基线后才可执行体积门禁。',
  );
  process.exit(1);
}
const baseline = JSON.parse(readFileSync(baselineFile, 'utf8'));
const maxRatio = baseline.maxRatio ?? 1.05;
const errors = [];
const rows = [];
for (const app of apps) {
  if (!existsSync(resolve(app.directory, 'index.html'))) {
    if (baseline.apps?.[app.name]) {
      errors.push(
        `${app.name} 缺少构建产物，已登记体积基线但未找到 index.html。`,
      );
    }
    continue;
  }
  const expected = baseline.apps?.[app.name];
  if (!expected) {
    errors.push(`${app.name} 缺少体积基线，拒绝无预算放行。`);
    continue;
  }
  const current = measure(app);
  for (const metric of ['initialGzipBytes', 'totalGzipBytes']) {
    const actualRatio = current[metric] / expected[metric];
    rows.push(
      `${app.name.padEnd(6)} ${metric.padEnd(18)} ${(current[metric] / 1024).toFixed(1).padStart(8)} KiB / ${(expected[metric] / 1024).toFixed(1).padStart(8)} KiB (${(actualRatio * 100).toFixed(1)}%)`,
    );
    if (actualRatio > maxRatio)
      errors.push(`${app.name} ${metric} 超过基线 ${maxRatio * 100}%。`);
  }
}
if (errors.length > 0) {
  console.error([...rows, ...errors].join('\n'));
  process.exit(1);
}
if (rows.length === 0) {
  console.error('未找到构建产物，请先构建 admin、biz、app H5 与 app native。');
  process.exit(1);
}
console.log(['体积检查通过：', ...rows].join('\n'));
