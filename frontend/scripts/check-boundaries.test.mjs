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
