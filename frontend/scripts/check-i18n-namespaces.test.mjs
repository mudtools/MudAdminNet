import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import { checkI18nNamespaces } from './check-i18n-namespaces.mjs';

const GROUPS = {
  admin: ['pages/system'],
  app: ['pages/app'],
  core: ['ui', 'pages/common'],
  home: ['pages/home'],
};

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}

function createFixture(t, { groups = GROUPS, langs = [], sources = {} } = {}) {
  const root = mkdtempSync(join(tmpdir(), 'mud-i18n-ns-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  writeFixture(
    root,
    'packages/foundation/src/i18n/namespaces.json',
    JSON.stringify(groups),
  );
  for (const lang of langs) {
    writeFixture(
      root,
      `packages/foundation/src/i18n/langs/zh-CN/${lang}.json`,
      '{}\n',
    );
  }
  for (const [file, content] of Object.entries(sources)) {
    writeFixture(root, file, content);
  }
  return root;
}

test('合规的引用不报错', (t) => {
  const root = createFixture(t, {
    langs: ['ui', 'pages/common', 'pages/system', 'pages/home'],
    sources: {
      'admin/src/views/system/user/index.vue': `<template>{{ $t('pages.system.user.title') }}</template>\n`,
      'home/src/views/home/index.vue': `<template>{{ $t('pages.home.title') }} {{ $t('ui.ok') }}</template>\n`,
      'packages/shell/src/layouts/basic/layout.vue': `<template>{{ $t('ui.confirm') }}</template>\n`,
    },
  });

  const result = checkI18nNamespaces(root);

  assert.deepEqual(result.errors, []);
});

test('端引用其它端专属命名空间时报错', (t) => {
  const root = createFixture(t, {
    langs: ['ui', 'pages/system', 'pages/home'],
    sources: {
      'home/src/views/home/index.vue': `<template>{{ $t('pages.system.user.title') }}</template>\n`,
    },
  });

  const result = checkI18nNamespaces(root);

  assert.equal(result.errors.length, 1);
  assert.ok(result.errors[0].includes('home/src/views/home/index.vue:1'));
  assert.ok(result.errors[0].includes('admin 专属命名空间 pages/system'));
});

test('共享包引用端专属命名空间时报错', (t) => {
  const root = createFixture(t, {
    langs: ['ui', 'pages/system'],
    sources: {
      'packages/ui/src/ui/grid/index.ts': `const title = t('pages.system.user.name');\n`,
    },
  });

  const result = checkI18nNamespaces(root);

  assert.equal(result.errors.length, 1);
  assert.ok(result.errors[0].includes('packages/ui/src/ui/grid/index.ts:1'));
});

test('引用未登记的命名空间时报错', (t) => {
  const root = createFixture(t, {
    langs: ['ui'],
    sources: {
      'app/src/views/profile/ProfileView.vue': `<template>{{ $t('pages.stray.profile.title') }}</template>\n`,
    },
  });

  const result = checkI18nNamespaces(root);

  assert.equal(result.errors.length, 1);
  assert.ok(result.errors[0].includes('未登记的命名空间'));
});

test('未登记的语言包文件报错', (t) => {
  const root = createFixture(t, {
    langs: ['ui', 'pages/stray'],
    sources: {},
  });

  const result = checkI18nNamespaces(root);

  assert.equal(result.errors.length, 1);
  assert.ok(result.errors[0].includes('pages/stray.json 未在'));
});

test('分组互相包含时报错', (t) => {
  const root = createFixture(t, {
    groups: { admin: ['pages'], core: ['pages/common'] },
    langs: [],
    sources: {},
  });

  const result = checkI18nNamespaces(root);

  assert.ok(
    result.errors.some((error) => error.includes('存在包含关系')),
    result.errors.join('\n'),
  );
});

test('同一命名空间登记在两个分组时报错', (t) => {
  const root = createFixture(t, {
    groups: { admin: ['pages/system'], core: ['pages/system'] },
    langs: [],
    sources: {},
  });

  const result = checkI18nNamespaces(root);

  assert.equal(result.errors.length, 1);
  assert.ok(result.errors[0].includes('同时登记在'));
});

test('注释与测试文件不参与扫描', (t) => {
  const root = createFixture(t, {
    langs: ['ui', 'pages/system'],
    sources: {
      'home/src/views/home/index.vue': `<template>\n  <!-- {{ $t('pages.system.user.title') }} -->\n  <span>{{ $t('ui.ok') }}</span>\n</template>\n`,
      'home/src/views/home/index.test.ts': `const key = t('pages.system.user.title');\n`,
    },
  });

  const result = checkI18nNamespaces(root);

  assert.deepEqual(result.errors, []);
});
