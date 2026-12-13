import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import { checkBoundaries } from './check-boundaries.mjs';

const applications = [
  ['admin', '@mud/admin-web'],
  ['home', '@mud/biz-web'],
  ['app', '@mud/mobile-app'],
];

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-boundaries-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  for (const [directory, name] of applications) {
    writeFixture(
      root,
      `${directory}/package.json`,
      JSON.stringify({ name, private: true, type: 'module' }),
    );
    writeFixture(root, `${directory}/src/index.ts`, 'export {};\n');
  }
  return root;
}

test('三个应用互不引用时边界检查通过', (t) => {
  const result = checkBoundaries(createFixture(t));

  assert.deepEqual(result.errors, []);
  assert.equal(result.ownerCount, 3);
  assert.equal(result.fileCount, 3);
});

for (const [source] of applications) {
  for (const [target, targetName] of applications) {
    if (source === target) continue;
    test(`${source} 禁止通过 workspace 包名引用 ${target}`, (t) => {
      const root = createFixture(t);
      writeFixture(
        root,
        `${source}/src/index.ts`,
        `import { value } from '${targetName}';\nexport { value };\n`,
      );

      const result = checkBoundaries(root);

      assert.ok(
        result.errors.some(
          (error) =>
            error.includes('应用之间禁止引用') && error.includes(targetName),
        ),
      );
    });
  }
}

test('应用禁止通过相对路径跨到另一个应用', (t) => {
  const root = createFixture(t);
  writeFixture(root, 'home/src/value.ts', 'export const value = 1;\n');
  writeFixture(
    root,
    'admin/src/index.ts',
    "import { value } from '../../home/src/value';\nexport { value };\n",
  );

  const result = checkBoundaries(root);

  assert.ok(
    result.errors.some((error) => error.includes('禁止跨Owner相对引用')),
  );
});

test('共享包禁止引用应用', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'packages/core/package.json',
    JSON.stringify({ name: '@mud/core', private: true, type: 'module' }),
  );
  writeFixture(
    root,
    'packages/core/src/index.ts',
    "import { value } from '@mud/admin-web';\nexport { value };\n",
  );

  const result = checkBoundaries(root);

  assert.ok(
    result.errors.some((error) => error.includes('共享包禁止引用应用')),
  );
});

test('app 端 Tailwind 原子类必须被捕获', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'app/src/views/DocumentsView.vue',
    `<template>
  <div class="doc-page px-4 flex">
    <span class="shortcut-grid text-sm">ok</span>
    <span :class="{ selected: isActive }">选中</span>
  </div>
</template>

<style scoped>
.doc-page {
  display: block;
}
.px-4 {
  padding: 0 1rem;
}
</style>
`,
  );

  const result = checkBoundaries(root);
  const details = result.errors.join('\n').replaceAll('\\', '/');

  assert.ok(details.includes('app 端禁止 Tailwind 原子类'), details);
  for (const name of ['px-4', 'flex', 'text-sm']) {
    assert.ok(details.includes(`：${name}`), `${name} 未被捕获\n${details}`);
  }
  // 语义类（含原子类子串）不得误报。
  for (const name of ['doc-page', 'shortcut-grid', 'selected']) {
    assert.ok(!details.includes(`：${name}`), `${name} 被误报\n${details}`);
  }
});

test('共享包角色码与业务路由字面量必须被捕获', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'packages/core/package.json',
    JSON.stringify({ name: '@mud/core', private: true, type: 'module' }),
  );
  writeFixture(
    root,
    'packages/core/src/access-guard.ts',
    `export function isSuperAdmin(user) {
  return user.roles.includes('superadmin');
}

export function isPlainAdmin(user) {
  return user.roleKey === 'admin';
}

export const ALL_PERMISSION = '*:*:*';

export function openUserList(router) {
  return router.push('/system/user');
}

export function openLeaveDetail(router) {
  return router.push('/workflow/leave/detail');
}
`,
  );

  const result = checkBoundaries(root);
  const details = result.errors.join('\n').replaceAll('\\', '/');

  for (const label of [
    '角色码 superadmin',
    '角色码 admin',
    '权限码 *:*:*',
    '业务路由字面量',
  ]) {
    assert.ok(details.includes(label), `${label} 未捕获\n${details}`);
  }
  assert.ok(
    details.includes('/system/user') &&
      details.includes('/workflow/leave/detail'),
  );
  assert.ok(details.includes('packages/core/src/access-guard.ts:'), details);
});

test('共享包常量定义与端点模块不误报', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'packages/foundation/package.json',
    JSON.stringify({ name: '@mud/foundation', private: true, type: 'module' }),
  );
  writeFixture(
    root,
    'packages/foundation/src/core/constants/core.ts',
    `export const SUPERADMIN_ROLE_KEY = 'superadmin';
export const ALL_PERMISSION_CODE = '*:*:*';
export const DEFAULT_CLIENT_ID = 'mud-admin-2026';
export const MENU_DOMAINS = { admin: 'admin', biz: 'biz' };
`,
  );
  writeFixture(
    root,
    'packages/core/package.json',
    JSON.stringify({ name: '@mud/core', private: true, type: 'module' }),
  );
  writeFixture(
    root,
    'packages/core/src/branding/runtime.ts',
    `export type BrandPlatform = 'admin' | 'app' | 'biz';

export const brandSettings = { platform: '' };
`,
  );
  writeFixture(
    root,
    'packages/documents/package.json',
    JSON.stringify({ name: '@mud/documents', private: true, type: 'module' }),
  );
  writeFixture(
    root,
    'packages/documents/src/api/index.ts',
    `export enum Api {
  root = '/document',
  publicShare = '/document/public/share',
}
`,
  );

  assert.deepEqual(checkBoundaries(root).errors, []);
});

test('共享包单端独占导出只告警，--strict-exports 才失败', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'packages/core/package.json',
    JSON.stringify({
      name: '@mud/core',
      private: true,
      type: 'module',
      exports: { '.': './src/index.ts' },
    }),
  );
  writeFixture(
    root,
    'packages/core/src/index.ts',
    "export { useMobileOnly } from './use-mobile-only.ts';\n",
  );
  writeFixture(
    root,
    'packages/core/src/use-mobile-only.ts',
    `export function useMobileOnly(): string {
  return 'mobile';
}
`,
  );
  writeFixture(
    root,
    'app/package.json',
    JSON.stringify({
      name: '@mud/mobile-app',
      private: true,
      type: 'module',
      dependencies: { '@mud/core': 'workspace:*' },
    }),
  );
  writeFixture(
    root,
    'app/src/index.ts',
    "import { useMobileOnly } from '@mud/core';\n\nexport const value = useMobileOnly();\n",
  );

  const relaxed = checkBoundaries(root);
  assert.deepEqual(relaxed.errors, []);
  assert.ok(
    relaxed.warnings.some(
      (warning) =>
        warning.includes('共享包导出仅被 app 引用') &&
        warning.includes('useMobileOnly'),
    ),
    relaxed.warnings.join('\n'),
  );

  const strict = checkBoundaries(root, { strictExports: true });
  assert.ok(
    strict.errors.some((error) => error.includes('共享包导出仅被 app 引用')),
  );
});
