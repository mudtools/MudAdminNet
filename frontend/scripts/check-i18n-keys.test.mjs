import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';

import {
  collectDottedKeys,
  extractLiteralKeys,
  findMissingI18nKeys,
  loadKnownKeys,
  parseAddedLines,
} from './check-i18n-keys.mjs';

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-i18n-keys-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

test('递归收集点号词条路径', () => {
  const keys = collectDottedKeys({
    proofread: { saveDraft: '保存草稿', sync: { failed: '失败' } },
  });
  assert.ok(keys.has('proofread.saveDraft'));
  assert.ok(keys.has('proofread.sync.failed'));
});

test('解析 diff 新增行并跳过删除行', () => {
  const added = parseAddedLines(
    [
      '@@ -10,2 +10,3 @@',
      ' const keep = 1;',
      '+const added = 2;',
      '-const removed = 3;',
      '+const other = 4;',
    ].join('\n'),
  );
  assert.equal(added.get(11), 'const added = 2;');
  assert.equal(added.get(12), 'const other = 4;');
  assert.equal(added.size, 2);
});

test('只提取字面量 t() 调用，忽略动态 key', () => {
  const keys = extractLiteralKeys(
    `const a = t('pages.a.b'); const c = t("pages.c.d"); const e = t(key);`,
  );
  assert.deepEqual(keys, ['pages.a.b', 'pages.c.d']);
});

test('缺失词条被精确报告到行号', () => {
  const lines = new Map([
    [3, `const a = t('pages.known.key');`],
    [7, `const b = t('pages.missing.key');`],
  ]);
  const missing = findMissingI18nKeys(lines, new Set(['pages.known.key']));
  assert.deepEqual(missing, [{ key: 'pages.missing.key', line: 7 }]);
});

test('语言包目录被完整加载为已知词条', (t) => {
  const root = createFixture(t);
  const target = join(
    root,
    'packages/foundation/src/i18n/langs/zh-CN/pages/ai',
  );
  mkdirSync(target, { recursive: true });
  writeFileSync(
    join(target, 'knowledge.json'),
    JSON.stringify({ proofread: { saveDraft: '保存草稿' } }),
  );

  const known = loadKnownKeys(root);
  assert.ok(known.has('pages.ai.knowledge.proofread.saveDraft'));
  assert.equal(known.has('pages.ai.knowledge.proofread.absent'), false);
});
