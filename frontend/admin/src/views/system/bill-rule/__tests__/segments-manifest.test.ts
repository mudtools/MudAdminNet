import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import manifest from '../bill-code-segments.json';

describe('编号分段契约', () => {
  it('前端副本与 docs 共享契约一致', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(process.cwd(), '../../docs/contracts/bill-code-segments.json'),
        'utf8',
      ),
    );
    expect(manifest).toEqual(shared);
  });

  it('分段类型与后端白名单同序', () => {
    expect(manifest.kinds.map((kind) => kind.kind)).toEqual([
      'literal',
      'date',
      'field',
      'serial',
      'random',
      'uuid',
    ]);
    expect(manifest.enums.dateFormats).toContain('yyyyMMdd');
    expect(manifest.enums.resetPeriods).toContain('none');
  });
});
