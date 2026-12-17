import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';

import {
  checkDictHardcode,
  extractBalancedBlock,
  lineNumberAt,
  scanCandidates,
} from './check-dict-hardcode.mjs';

function createFixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'mud-dict-hardcode-'));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return root;
}

function writeFixture(root, file, content) {
  const target = join(root, file);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
  return target;
}

function baseConfig(overrides = {}) {
  return {
    entries: {},
    watchedRoots: ['admin/src/views/demo'],
    ...overrides,
  };
}

test('括号配对忽略字符串与注释', () => {
  const text = "const a = [1, ']']; // ]\nconst b = { x: '}' };";
  assert.equal(
    extractBalancedBlock(text, text.indexOf('['), '[', ']'),
    "[1, ']']",
  );
  assert.equal(
    extractBalancedBlock(text, text.indexOf('{'), '{', '}'),
    "{ x: '}' }",
  );
  assert.equal(lineNumberAt('a\nb\nc', 2), 2);
});

test('选项数组与 Keys 映射被识别，其余形态跳过', (t) => {
  const root = createFixture(t);
  const file = writeFixture(
    root,
    'admin/src/views/demo/index.ts',
    [
      'const statusOptions = [',
      '  { label: t("a"), value: 1 },',
      '];',
      'const WINDOW_KEYS: Record<number, string> = { 7: "days" };',
      'const colorMap: Record<string, string> = { info: "blue" };',
      'const plainList = [{ label: "x", value: 1 }];',
      'const keyed = { a: "b" };',
    ].join('\n'),
  );

  const candidates = scanCandidates(
    [{ file, path: 'admin/src/views/demo/index.ts' }],
    root,
  );
  assert.deepEqual(
    candidates.map((item) => `${item.symbol}:${item.kind}`).sort(),
    ['WINDOW_KEYS:record', 'statusOptions:options'],
  );
});

test('未登记即失败，登记后通过并统计豁免', (t) => {
  const root = createFixture(t);
  writeFixture(
    root,
    'admin/src/views/demo/index.ts',
    'const statusOptions = [{ label: t("a"), value: 1 }];\n',
  );
  const config = baseConfig();

  const missing = checkDictHardcode(root, config);
  assert.equal(missing.errors.length, 1);
  assert.match(missing.errors[0], /statusOptions 是硬编码选项数组/);
  assert.equal(missing.exempted.length, 0);

  const pass = checkDictHardcode(
    root,
    baseConfig({
      entries: {
        'admin/src/views/demo/index.ts:statusOptions': {
          reason: 'ui-preference',
          note: '测试',
        },
      },
    }),
  );
  assert.deepEqual(pass.errors, []);
  assert.equal(pass.exempted.length, 1);
  assert.equal(pass.exempted[0].reason, 'ui-preference');
});
