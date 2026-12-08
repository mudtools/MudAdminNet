import { describe, expect, it } from 'vitest';

import { canDeleteBusinessApp } from '../data';

describe('业务应用删除启用条件', () => {
  it('草稿与下架且无关联菜单时可删除', () => {
    expect(canDeleteBusinessApp({ menuIds: [], status: 'draft' })).toBe(true);
    expect(canDeleteBusinessApp({ menuIds: [], status: 'offline' })).toBe(true);
  });

  it('已发布或仍有关联菜单时不可删除', () => {
    expect(canDeleteBusinessApp({ menuIds: [], status: 'published' })).toBe(
      false,
    );
    expect(canDeleteBusinessApp({ menuIds: ['1'], status: 'draft' })).toBe(
      false,
    );
    expect(canDeleteBusinessApp({ menuIds: ['1'], status: 'offline' })).toBe(
      false,
    );
  });
});
