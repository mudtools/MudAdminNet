import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import {
  collectExampleFields,
  collectManifestFields,
  run,
} from './check-business-form-manifest.mjs';

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');

test('manifest 字段解析：route 与字段声明齐全', () => {
  const rows = collectManifestFields(
    readFileSync(
      resolve(
        frontendRoot,
        'packages/workflow/src/core/business-form-manifest.ts',
      ),
      'utf8',
    ),
  );
  const leave = rows.find((row) => row.route === '/workflow/leave');
  assert.ok(leave);
  assert.deepEqual(
    leave.fields.map((row) => row.field),
    ['leaveType', 'startDate', 'endDate', 'leaveDays', 'remark'],
  );
});

test('示例描述符解析：字段与控件类型可读', () => {
  const rows = collectExampleFields(
    readFileSync(
      resolve(
        frontendRoot,
        'packages/workflow/src/core/business-descriptor-examples.ts',
      ),
      'utf8',
    ),
  );
  assert.equal(rows.length, 5);
  assert.equal(rows.find((row) => row.field === 'leaveType').type, 'select');
});

test('当前仓库清单与示例零漂移', () => {
  const lines = [];
  const code = run({ log: (line) => lines.push(line) });
  assert.equal(code, 0, lines.join('\n'));
});
