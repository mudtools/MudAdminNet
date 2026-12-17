import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import {
  checkDictRegistry,
  collectSeedDictTypes,
  loadDictEnumCodes,
} from './check-dict-registry.mjs';

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-dict-registry-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
  return target;
}

const CORE_SEED = `
public static IReadOnlyList<DictTypeSeed> DictTypes =>
[
    new(1761600000000000001L, "系统开关", "sys_normal_disable"),
    new(1761600000000000002L, "请假类型", "leave_type", Demo: true),
];
`;

const MODULE_SEED = `
private static List<DictTypeSeed> BuildDictTypes() =>
[
    new(InstallSeedIdRanges.ModuleDictStart + 2000L, "文档状态", "document_status")
];
`;

const DICT_ENUM = `
export const DictEnum = {
  SYS_NORMAL_DISABLE: 'sys_normal_disable',
  DOCUMENT_STATUS: 'document_status',
} as const;
`;

test('解析种子字典类型与 DictEnum', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'backend/framework/MudAdmin.Seeding/InstallSeedData.cs',
    CORE_SEED,
  );
  writeFixture(
    root,

    'backend/modules/DocumentLibrary/Core/Install/DocumentLibraryInstallSeedContributor.cs',
    MODULE_SEED,
  );
  const enumFile = writeFixture(
    root,
    'frontend/packages/foundation/src/core/constants/dict-enum.ts',
    DICT_ENUM,
  );

  const seeds = collectSeedDictTypes(root);
  assert.deepEqual(seeds.map((row) => `${row.type}:${row.demo}`).sort(), [
    'document_status:false',
    'leave_type:true',
    'sys_normal_disable:false',
  ]);
  assert.deepEqual([...loadDictEnumCodes(enumFile)].sort(), [
    'document_status',
    'sys_normal_disable',
  ]);
});

test('非演示种子未登记或登记失效都会失败', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'backend/framework/MudAdmin.Seeding/InstallSeedData.cs',
    CORE_SEED,
  );

  const missingEnum = writeFixture(
    root,
    'dict-enum.ts',
    "export const DictEnum = {\n  DOCUMENT_STATUS: 'document_status',\n} as const;\n",
  );
  const missing = checkDictRegistry(root, missingEnum);
  assert.equal(missing.errors.length, 2);
  assert.ok(
    missing.errors.some((item) =>
      /sys_normal_disable.*未在 .*dict-enum\.ts 登记/.test(item),
    ),
  );

  const unusedEnum = writeFixture(
    root,
    'dict-enum-full.ts',
    [
      'export const DictEnum = {',
      "  SYS_NORMAL_DISABLE: 'sys_normal_disable',",
      "  STALE_TYPE: 'stale_type',",
      '} as const;',
    ].join('\n'),
  );
  const unused = checkDictRegistry(root, unusedEnum);
  assert.ok(unused.errors.some((item) => /stale_type.*不存在/.test(item)));

  const okEnum = writeFixture(
    root,
    'dict-enum-ok.ts',
    "export const DictEnum = {\n  SYS_NORMAL_DISABLE: 'sys_normal_disable',\n} as const;\n",
  );
  assert.deepEqual(checkDictRegistry(root, okEnum).errors, []);
});
