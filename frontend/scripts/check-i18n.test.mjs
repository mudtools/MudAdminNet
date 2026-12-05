import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import { checkHardcodedCjk, stripComments } from './check-i18n.mjs';

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-i18n-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

test('中文注释不算硬编码', () => {
  const source = `// 中文行注释
const a = 1; /* 中文块注释 */
<!-- 中文模板注释 -->
export default a;
`;
  assert.equal(stripComments(source).includes('中文'), false);
});

test('字符串中的 // 不被当作注释', () => {
  const source = `const url = 'https://example.com/中文';\n`;
  const stripped = stripComments(source);
  assert.ok(stripped.includes('中文'));
});

test('已迁移模块出现中文时失败', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/views/system/dept/index.vue',
    `<template><span>部门管理</span></template>\n`,
  );

  const result = checkHardcodedCjk(root, { allowedPrefixes: [] });

  assert.equal(result.errors.length, 1);
  assert.ok(
    result.errors[0].includes('admin/src/views/system/dept/index.vue:1'),
  );
});

test('白名单目录内的中文只告警', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/views/workflow/task/index.vue',
    `<template><span>待办任务</span></template>\n`,
  );

  const result = checkHardcodedCjk(root, {
    allowedPrefixes: ['admin/src/views/workflow/'],
  });

  assert.equal(result.errors.length, 0);
  assert.equal(result.warnings.length, 1);
});

test('测试文件与 __tests__ 目录不参与扫描', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/views/system/dept/data.test.ts',
    `export const title = '中文';\n`,
  );
  writeFixture(
    root,
    'admin/src/views/system/dept/__tests__/helper.ts',
    `export const title = '中文';\n`,
  );

  const result = checkHardcodedCjk(root, { allowedPrefixes: [] });

  assert.equal(result.errors.length, 0);
  assert.equal(result.scanned, 0);
});
