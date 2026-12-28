import type { InsertKind } from '@mud/workflow/core';

import { beforeEach, describe, expect, it } from 'vitest';

import {
  ADVANCED_GROUP_KEY,
  isAdvancedKind,
  PALETTE_GROUPS,
  paletteKinds,
  readAdvancedOpen,
  visiblePaletteGroups,
  writeAdvancedOpen,
} from '../node-palette-groups';

const EXPECTED_KINDS: readonly InsertKind[] = [
  'approval',
  'automation',
  'cc',
  'decision',
  'inclusive',
  'parallel',
  'recipient',
  'serial',
  'subProcess',
];

describe('node-palette-groups', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  it('分组覆盖 InsertKind 全部取值且无重复', () => {
    const kinds = paletteKinds();
    expect(kinds.length).toBe(EXPECTED_KINDS.length);
    expect([...kinds].sort()).toEqual([...EXPECTED_KINDS].sort());
  });

  it('默认组只含审批/抄送/条件分支三件套', () => {
    const common = PALETTE_GROUPS.find((group) => !group.advanced);
    expect(common?.items.map((entry) => entry.kind)).toEqual([
      'approval',
      'cc',
      'serial',
    ]);
  });

  it('高级分组标记正确', () => {
    const advanced = PALETTE_GROUPS.find(
      (group) => group.key === ADVANCED_GROUP_KEY,
    );
    expect(advanced?.advanced).toBe(true);
    expect(isAdvancedKind('parallel')).toBe(true);
    expect(isAdvancedKind('decision')).toBe(true);
    expect(isAdvancedKind('approval')).toBe(false);
    expect(isAdvancedKind('serial')).toBe(false);
  });

  it('搜索忽略折叠态，非搜索按展开状态过滤', () => {
    expect(visiblePaletteGroups('', false)).toHaveLength(1);
    expect(visiblePaletteGroups('', true)).toHaveLength(2);
    expect(visiblePaletteGroups('并行', false)).toHaveLength(2);
  });

  it('展开态写入并可读回本地存储', () => {
    expect(readAdvancedOpen()).toBe(false);
    writeAdvancedOpen(true);
    expect(readAdvancedOpen()).toBe(true);
    expect(localStorage.getItem('workflow-designer:palette-advanced')).toBe(
      '1',
    );
  });
});
