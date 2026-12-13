import assert from 'node:assert/strict';
import { test } from 'node:test';

import {
  checkPermissionSources,
  collectPermissionReferences,
} from './check-permissions.mjs';

const codes = new Set([
  'monitor:logininfo:export',
  'system:role:add',
  'system:role:edit',
]);

/**
 * 构造源码夹具。
 * @param {string} file 路径
 * @param {string} text 内容
 * @returns {{ file: string, text: string }} 源码
 */
function source(file, text) {
  return { file, text };
}

test('模板 v-access 与 :permission 两种形态都能提取', () => {
  const references = collectPermissionReferences([
    source(
      'admin/src/views/demo.vue',
      [
        '<template>',
        '  <a-button v-access:code="[\'system:role:add\']" />',
        '  <ExportButton :permission="[\'monitor:logininfo:export\']" />',
        '</template>',
      ].join('\n'),
    ),
  ]);

  assert.deepEqual(
    references.map((item) => item.code),
    ['system:role:add', 'monitor:logininfo:export'],
  );
  assert.deepEqual(
    references.map((item) => item.line),
    [2, 3],
  );
});

test('金丝雀：:permission 形态的坏码会被门禁捕获', () => {
  const result = checkPermissionSources({
    codes,
    sources: [
      source(
        'admin/src/views/demo.vue',
        [
          '<template>',
          '  <ExportButton :permission="[\'monitor:logininfor:export\']" />',
          '</template>',
        ].join('\n'),
      ),
    ],
  });

  assert.equal(result.references.length, 1);
  assert.deepEqual(
    result.unknown.map((item) => item.code),
    ['monitor:logininfor:export'],
  );
});

test('不存在的权限码计入 unknown', () => {
  const result = checkPermissionSources({
    codes,
    sources: [
      source(
        'admin/src/views/demo.vue',
        '<ExportButton :permission="[\'monitor:logininfor:remove\']" />',
      ),
    ],
  });

  assert.equal(result.unknown.length, 1);
  assert.equal(result.unknown[0].code, 'monitor:logininfor:remove');
});

test('通配符、变量与动态模板串不参与校验', () => {
  const references = collectPermissionReferences([
    source(
      'admin/src/views/demo.vue',
      [
        '<template>',
        '  <a-button v-access:code="[ALL_PERMISSION_CODE]" />',
        '  <a-button v-access:code="[`${dynamic}:edit`]" />',
        '  <a-button v-access:code="[\'*:*:*\']" />',
        '</template>',
      ].join('\n'),
    ),
    source(
      'admin/src/views/demo.ts',
      [
        "export const canEdit = hasAccessByCodes(['system:role:edit']);",
        'export const canDynamic = hasAccessByCodes([dynamicCode]);',
      ].join('\n'),
    ),
  ]);

  assert.deepEqual(
    references.map((item) => item.code),
    ['system:role:edit'],
  );
});

test('脚本里的 hasAccessByCodes 与 permission 字段都能提取', () => {
  const references = collectPermissionReferences([
    source(
      'app/src/router/index.ts',
      [
        'const canEdit = useAccess().hasAccessByCodes([',
        "  'system:role:edit',",
        "  'system:role:add',",
        ']);',
        "const meta = { permission: 'monitor:logininfo:export', title: 'x' };",
      ].join('\n'),
    ),
  ]);

  assert.deepEqual(
    references.map((item) => item.code),
    ['system:role:edit', 'system:role:add', 'monitor:logininfo:export'],
  );
  assert.deepEqual(
    references.map((item) => item.line),
    [1, 1, 5],
  );
});

test('vue script 块的行号按模板偏移', () => {
  const references = collectPermissionReferences([
    source(
      'admin/src/views/demo.vue',
      [
        '<template>',
        '  <div />',
        '</template>',
        '<script setup lang="ts">',
        "const canEdit = hasAccessByCodes(['system:role:edit']);",
        '</script>',
      ].join('\n'),
    ),
  ]);

  assert.deepEqual(references, [
    { code: 'system:role:edit', file: 'admin/src/views/demo.vue', line: 5 },
  ]);
});

test('生成物与磁盘不一致计入漂移', () => {
  const result = checkPermissionSources({
    codes,
    expectedFiles: [
      { content: 'export type PermissionCode = never;\n', file: 'codes.ts' },
    ],
    readFile: () => 'stale\n',
    sources: [],
  });

  assert.deepEqual(result.drift, ['codes.ts']);
});

test('生成物一致时无漂移', () => {
  const result = checkPermissionSources({
    codes,
    expectedFiles: [{ content: 'ok\n', file: 'codes.ts' }],
    readFile: () => 'ok\n',
    sources: [],
  });

  assert.deepEqual(result.drift, []);
});
