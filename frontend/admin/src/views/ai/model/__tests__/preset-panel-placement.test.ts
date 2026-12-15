import { describe, expect, it } from 'vitest';

import {
  PRESET_PANEL_WIDTH,
  resolvePresetPanelPlacement,
} from '../preset-panel-placement';

describe('resolvePresetPanelPlacement', () => {
  it('空间充足时贴抽屉左缘，宽度取面板基础宽度', () => {
    // 视口 1920、抽屉左缘 682（与默认 520px 宽抽屉的常见落点相当）
    expect(resolvePresetPanelPlacement(1920, 682)).toEqual({
      right: `${1920 - 682 + 2}px`,
      width: '400px',
    });
  });

  it('左侧空间不足 320px 时降级为浮在抽屉之上', () => {
    const placement = resolvePresetPanelPlacement(1280, 200);

    expect(placement.right).toBe('12px');
    expect(placement.width).toBe(
      `${Math.min(PRESET_PANEL_WIDTH, 1280 - 96)}px`,
    );
  });

  it('极窄视口下仍保留可读宽度', () => {
    expect(resolvePresetPanelPlacement(360, 40).width).toBe('264px');
    expect(resolvePresetPanelPlacement(320, 40).width).toBe('240px');
  });

  it('空间临界值按「足够」处理，避免恰好卡在边界时抖动', () => {
    // drawerLeft=320：floor 后正好 320，走贴边分支，宽度为 318
    expect(resolvePresetPanelPlacement(1024, 320)).toEqual({
      right: `${1024 - 320 + 2}px`,
      width: '318px',
    });
    // 319.7 向下取整后不足 320，降级
    expect(resolvePresetPanelPlacement(1024, 319.7).right).toBe('12px');
  });

  it('抽屉贴左边缘（drawerLeft 为 0）时不会算出负宽度', () => {
    const placement = resolvePresetPanelPlacement(1920, 0);

    expect(placement.right).toBe('12px');
    expect(placement.width).toBe(`${PRESET_PANEL_WIDTH}px`);
  });
});
