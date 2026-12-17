import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import {
  checkBudgets,
  countLines,
  countScriptSetup,
} from './check-component-budgets.mjs';

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-budgets-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function sfc(scriptLines, templateLines = 10) {
  const script = Array.from({ length: scriptLines }, () => '// 脚本行').join(
    '\n',
  );
  const template = Array.from({ length: templateLines }, () => '<div />').join(
    '\n',
  );
  return `<script setup>\n${script}\n</script>\n<template>\n${template}\n</template>\n`;
}

function baseConfig(overrides = {}) {
  return {
    defaults: { sfc: 600, scriptSetup: 250, subSfc: 500, ts: 350 },
    watchedRoots: ['admin/src/views/demo'],
    entries: {},
    baselines: {},
    exempt: {},
    ...overrides,
  };
}

test('行数与 script setup 统计口径', () => {
  assert.equal(countLines('a\nb\n'), 2);
  assert.equal(countLines('a\nb'), 2);
  assert.equal(countScriptSetup('<script setup>\nconst a = 1;\n</script>'), 2);
  assert.equal(
    countScriptSetup('<script lang="ts">\nconst a = 1;\n</script>'),
    0,
  );
});

test('合法文件不报错', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'admin/src/views/demo/index.vue', sfc(20));
  writeFixture(
    root,
    'admin/src/views/demo/composables/use-demo.ts',
    `${'// 逻辑\n'.repeat(10)}`,
  );

  const { errors } = checkBudgets(
    root,
    baseConfig({ watchedRoots: ['admin/src/views/demo'] }),
  );
  assert.deepEqual(errors, []);
});

test('入口 SFC 超过切片硬上限即失败（金丝雀）', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'admin/src/views/demo/index.vue', sfc(400));

  const { errors } = checkBudgets(
    root,
    baseConfig({
      entries: {
        'admin/src/views/demo/index.vue': { total: 350, script: 250 },
      },
    }),
  );
  assert.equal(errors.length, 2);
  assert.match(errors[0], /总行数 .* 超过切片上限 350/);
  assert.match(errors[1], /脚本行数 .* 超过切片上限 250/);
});

test('已登记基线只允许下调', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'admin/src/views/demo/big.vue', sfc(120));

  const pass = checkBudgets(
    root,
    baseConfig({ baselines: { 'admin/src/views/demo/big.vue': 140 } }),
  );
  assert.deepEqual(pass.errors, []);

  const fail = checkBudgets(
    root,
    baseConfig({ baselines: { 'admin/src/views/demo/big.vue': 100 } }),
  );
  assert.equal(fail.errors.length, 1);
  assert.match(fail.errors[0], /超过已登记基线 100/);
});

test('新增子组件与组合式函数套用默认预算', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'admin/src/views/demo/components/Big.vue', sfc(520));
  writeFixture(
    root,
    'admin/src/views/demo/composables/use-big.ts',
    `${'// 逻辑\n'.repeat(360)}`,
  );

  const { errors } = checkBudgets(root, baseConfig());
  assert.equal(errors.length, 3);
  assert.match(errors[0], /components\/Big.vue 总行数 .* 超过默认预算 500/);
  assert.match(errors[1], /components\/Big.vue 脚本行数 .* 超过默认预算 250/);
  assert.match(errors[2], /use-big\.ts 行数 .* 超过组合式函数预算 350/);
});

test('例外文件跳过默认预算但仍受基线约束', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'admin/src/views/demo/legacy.vue', sfc(700));

  const pass = checkBudgets(
    root,
    baseConfig({ exempt: { 'admin/src/views/demo/legacy.vue': 720 } }),
  );
  assert.deepEqual(pass.errors, []);

  const fail = checkBudgets(
    root,
    baseConfig({
      exempt: { 'admin/src/views/demo/legacy.vue': 720 },
      baselines: { 'admin/src/views/demo/legacy.vue': 600 },
    }),
  );
  assert.equal(fail.errors.length, 1);
  assert.match(fail.errors[0], /超过已登记基线 600/);
});
