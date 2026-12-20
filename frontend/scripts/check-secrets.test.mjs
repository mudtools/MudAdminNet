import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import { checkSecrets } from './check-secrets.mjs';

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-secrets-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

test('普通源码与公钥不触发告警', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/crypto.ts',
    'export const publicKey = "-----BEGIN PUBLIC KEY-----";\n',
  );
  writeFixture(root, 'admin/.env', 'VITE_GLOB_RSA_PUBLIC_KEY=abc\n');

  assert.deepEqual(checkSecrets(root).errors, []);
});

test('前端源码出现 PEM 私钥块直接失败', (t) => {
  const root = createFixture(t);
  // 夹具里必须拼字符串，否则本文件自己就会被门禁命中
  const marker = `-----BEGIN ${'RSA'} ${'PRIVATE'} KEY-----`;
  writeFixture(
    root,
    'packages/foundation/src/keys.ts',
    `export const key = \`${marker}\\nabc\`;\n`,
  );

  const { errors } = checkSecrets(root);
  assert.equal(errors.length, 1);
  assert.match(errors[0], /私钥入库/);
});

test('前端 .env 里的 VITE_*_PRIVATE_KEY 直接失败', (t) => {
  const root = createFixture(t);
  // 夹具里必须拼字符串，否则本文件自己就会被门禁命中
  const envLine = `VITE_RSA_${'PRIVATE'}_KEY=deadbeef\n`;
  writeFixture(root, 'admin/.env.production', envLine);

  const { errors } = checkSecrets(root);
  assert.equal(errors.length, 1);
  assert.match(errors[0], /前端环境变量含私钥/);
});

test('前端源码内联长私钥字面量直接失败', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'home/src/key.ts',
    `export const config = { privateKey: '${'a'.repeat(64)}' };\n`,
  );

  const { errors } = checkSecrets(root);
  assert.equal(errors.length, 1);
  assert.match(errors[0], /内联私钥/);
});

test('后端开发配置里的请求解密私钥是允许的', (t) => {
  const root = createFixture(t);
  const marker = `-----BEGIN ${'PRIVATE'} KEY-----`;
  writeFixture(
    root,
    'backend/hosts/MudAdmin.Api/appsettings.Development.json',
    `{"ApiDecrypt":{"PrivateKey":"${marker}"}}`,
  );

  assert.deepEqual(checkSecrets(root).errors, []);
});
