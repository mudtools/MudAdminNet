import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

/**
 * 密钥扫描门禁（方案 P3-4）。
 *
 * 目标：阻止「前端私钥 / 客户端密钥随源码入库」再次发生（D1 的前提）。
 * 刻意只匹配高置信度特征，避免把 `password` 表单字段、测试固定值这类噪音变成告警，
 * 否则门禁很快会被绕过。
 */

const defaultRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');

/** 允许出现开发私钥的位置：后端开发配置里放的请求解密私钥是既有约定 */
const allowedPrivateKeyFiles = new Set([
  'backend/hosts/MudAdmin.Api/appsettings.Development.json',
  'backend/workers/MudAdmin.JobWorker/appsettings.Development.json',
]);

const skippedDirectories = new Set([
  '.git',
  '.turbo',
  'bin',
  'coverage',
  'dist',
  'node_modules',
  'obj',
  'playwright-report',
  'test-results',
]);

const scannedExtensions = new Set([
  '.cjs',
  '.js',
  '.json',
  '.jsx',
  '.mjs',
  '.ts',
  '.tsx',
  '.vue',
]);

/** PEM 私钥块（RSA / EC / OPENSSH / PKCS8 均覆盖） */
const privateKeyBlockPattern = /-----BEGIN (?:[A-Z]+ )?PRIVATE KEY-----/;

/** 形如 `VITE_XXX_PRIVATE_KEY = <非空>` 的前端环境变量 */
const frontendPrivateKeyEnvPattern =
  /^\s*VITE_[A-Z0-9_]*PRIVATE[_A-Z0-9]*KEY\s*=\s*\S+/m;

/** 源码里直接写私钥字面量：privateKey: '...' / apiDecryptPrivateKey = "..." */
const privateKeyLiteralPattern =
  /private[_-]?key\s*[:=]\s*['"`]([^'"`\n]{64,})['"`]/i;

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (skippedDirectories.has(entry.name)) return [];
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function toPosix(path) {
  return path.split(sep).join('/');
}

function shouldScan(file) {
  const name = file.split(sep).pop() ?? '';
  if (name.startsWith('.env')) return true;
  return scannedExtensions.has(extname(name));
}

export function checkSecrets(root = defaultRoot) {
  const files = walk(root).filter(shouldScan);
  const errors = [];

  for (const file of files) {
    const relativePath = toPosix(relative(root, file));
    const isAllowed = allowedPrivateKeyFiles.has(relativePath);
    const text = readFileSync(file, 'utf8');

    if (!isAllowed) {
      const keyMatch = text.match(privateKeyBlockPattern);
      if (keyMatch) {
        errors.push(
          `私钥入库：${relativePath} 含 "${keyMatch[0]}"，前端不得持有私钥（只放公钥/开发环境注入）。`,
        );
        continue;
      }
    }

    if (relativePath.startsWith('frontend/') && /\.env/.test(relativePath)) {
      if (frontendPrivateKeyEnvPattern.test(text)) {
        errors.push(
          `前端环境变量含私钥：${relativePath}，应改为部署期由后端下发公钥或使用开发私钥文件。`,
        );
        continue;
      }
    }

    if (relativePath.startsWith('frontend/')) {
      const literal = text.match(privateKeyLiteralPattern);
      if (literal) {
        errors.push(
          `前端源码内联私钥：${relativePath} 出现 64 字节以上的 privateKey 字面量。`,
        );
      }
    }
  }

  return { errors, fileCount: files.length };
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { errors, fileCount } = checkSecrets();
  if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(`密钥扫描通过：${fileCount} 个文件未发现私钥材料。`);
  }
}
