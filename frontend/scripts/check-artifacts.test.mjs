import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';

import { checkArtifacts } from './check-artifacts.mjs';

const targets = [
  ['admin', 'admin/dist', '/admin/'],
  ['biz', 'home/dist', '/biz/'],
  ['app', 'app/dist', '/m/'],
  ['app-native', 'app/dist/app', './'],
];

function createFixture(t, missing = []) {
  const root = mkdtempSync(join(tmpdir(), 'mud-artifacts-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));

  for (const [name, directory, base] of targets) {
    if (missing.includes(name)) continue;
    const output = join(root, directory);
    mkdirSync(join(output, 'assets'), { recursive: true });
    writeFileSync(
      join(output, 'index.html'),
      `<script type="module" src="${base}assets/app.js"></script>`,
    );
    writeFileSync(join(output, 'assets/app.js'), 'console.log("fixture");');
  }

  return root;
}

test('四个 SPA 产物齐全时 expected 与 checked 一致', (t) => {
  const result = checkArtifacts(createFixture(t));

  assert.deepEqual(result, { checked: 4, errors: [], expected: 4 });
});

for (const [name] of targets) {
  test(`${name} 缺少 index 时不得跳过检查`, (t) => {
    const result = checkArtifacts(createFixture(t, [name]));

    assert.equal(result.checked, 3);
    assert.equal(result.expected, 4);
    assert.ok(result.errors.includes(`${name} 缺少构建产物 index.html。`));
    assert.ok(
      result.errors.includes(
        '构建产物不完整：预期检查 4 个 SPA，实际检查 3 个。',
      ),
    );
  });
}

test('admin 允许 /biz/ 票据入口基址与显式设计器视图标记', (t) => {
  const root = createFixture(t);
  writeFileSync(
    join(root, 'admin/dist/assets/app.js'),
    'const entryBase = "/biz/"; const view = "workflow/processDefinition/design";',
  );

  assert.deepEqual(checkArtifacts(root).errors, []);
});

test('admin 不允许 /biz/ 之外的跨端路径字面量', (t) => {
  const root = createFixture(t);
  writeFileSync(
    join(root, 'admin/dist/assets/app.js'),
    'const entry = "/biz/auth/entry";',
  );

  const result = checkArtifacts(root);
  assert.equal(result.checked, 4);
  assert.ok(
    result.errors.some((error) =>
      error.includes('含跨端路径标记 /biz/auth/entry'),
    ),
  );
});

for (const marker of ['vxe-vendor', 'chart-vendor', 'form-create-designer']) {
  test(`biz 禁止 ${marker} chunk，admin 允许同名 chunk`, (t) => {
    const root = createFixture(t);
    const chunk = `${marker}.js`;
    for (const directory of ['admin/dist/assets', 'home/dist/assets']) {
      writeFileSync(join(root, directory, chunk), 'console.log("fixture");');
    }

    const result = checkArtifacts(root);
    assert.equal(result.checked, 4);
    assert.deepEqual(result.errors, [
      `${join('home', 'dist', 'assets', chunk)} 含跨端 chunk 标记 ${marker}。`,
    ]);
  });
}

test('biz 允许共享在线表单运行时 chunk', (t) => {
  const root = createFixture(t);
  for (const directory of ['admin/dist/assets', 'home/dist/assets']) {
    writeFileSync(
      join(root, directory, 'form-create-render.js'),
      'console.log("fixture");',
    );
  }

  assert.deepEqual(checkArtifacts(root).errors, []);
});

test('i18n 语言包清单落入普通 chunk 时按内容特征跳过跨端扫描', (t) => {
  const root = createFixture(t);
  writeFileSync(
    join(root, 'app/dist/assets/app.js'),
    'const map = { "./langs/zh-CN/pages/tool/gen.json": 1, "./langs/en-US/pages/tool/gen.json": 1 };',
  );

  assert.deepEqual(checkArtifacts(root).errors, []);
});

test('非 i18n 清单文件携带 tool/gen 仍按跨端内容拦截', (t) => {
  const root = createFixture(t);
  writeFileSync(
    join(root, 'app/dist/assets/app.js'),
    'const api = "/tool/gen/list";',
  );

  const result = checkArtifacts(root);
  assert.equal(result.checked, 4);
  assert.ok(
    result.errors.some((error) => error.includes('含跨端内容标记 tool/gen')),
  );
});
