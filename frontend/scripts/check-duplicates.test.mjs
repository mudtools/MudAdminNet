import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import { checkDuplicates } from './check-duplicates.mjs';

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-duplicates-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  writeFixture(root, 'admin/src/index.ts', 'export {};\n');
  return root;
}

test('barrel 按真实再导出目标检测重复并忽略顺序和格式', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/first/index.ts',
    `export { default as Button } from '../shared/button.ts';
export type { ButtonProps } from '../shared/types';
`,
  );
  writeFixture(
    root,
    'admin/src/second/index.ts',
    `// 兼容导出顺序不同
export { type ButtonProps } from '../shared/types.ts'
export { default as Button } from '../shared/button'
`,
  );

  const result = checkDuplicates(root);

  assert.equal(result.barrelCount, 3);
  const details = result.errors.join('\n').replaceAll('\\', '/');
  assert.ok(
    details.includes('重复 barrel 导出') &&
      details.includes('admin/src/first/index.ts') &&
      details.includes('admin/src/second/index.ts'),
  );
});

test('barrel 再导出不同目标时不得误报重复', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/first/index.ts',
    "export { default as Button } from '../shared/button';\n",
  );
  writeFixture(
    root,
    'admin/src/second/index.ts',
    "export { default as Button } from '../shared/other-button';\n",
  );

  assert.deepEqual(checkDuplicates(root).errors, []);
});

test('非 barrel 源码仍按归一化哈希检测重复实现', (t) => {
  const root = createFixture(t);
  const body =
    "export const duplicatedValue = 'this-body-is-long-enough-to-cross-the-duplicate-source-threshold-with-another-long-segment';\n";
  writeFixture(root, 'admin/src/first.ts', body);
  writeFixture(
    root,
    'admin/src/second.ts',
    `/* 格式差异不应绕过检测 */\n${body.replaceAll(' ', '\n')}\n`,
  );

  const result = checkDuplicates(root);

  const details = result.errors.join('\n').replaceAll('\\', '/');
  assert.ok(
    details.includes('重复源码') &&
      details.includes('admin/src/first.ts') &&
      details.includes('admin/src/second.ts'),
  );
});

test('同名组件仍被重复门禁拦截', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/first.vue',
    '<script setup lang="ts">\ndefineOptions({ name: \'DuplicateWidget\' });\n</script>\n',
  );
  writeFixture(
    root,
    'admin/src/second.vue',
    '<script setup lang="ts">\ndefineOptions({ name: \'DuplicateWidget\' });\n</script>\n',
  );

  const result = checkDuplicates(root);

  assert.ok(
    result.errors.some((error) => error.includes('重复组件名 DuplicateWidget')),
  );
});
