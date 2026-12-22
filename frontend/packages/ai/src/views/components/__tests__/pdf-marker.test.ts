import { describe, expect, it } from 'vitest';

import { resolvePdfMarkerStyle } from '../pdf-marker';

describe('resolvePdfMarkerStyle', () => {
  it('无命中坐标时不画定位框', () => {
    expect(resolvePdfMarkerStyle(800, 1.5, null)).toBeNull();
  });

  it('把左上原点纵坐标翻转为 PDF 用户空间后换算像素', () => {
    // pageHeight=800、top=100（距页顶）→ PDF y=700；scale=2 → 1400px。
    const style = resolvePdfMarkerStyle(800, 2, { left: 50, top: 100 });

    expect(style).not.toBeNull();
    expect(style?.left).toBe('94px');
    expect(style?.top).toBe('1394px');
    expect(style?.width).toBe('12px');
    expect(style?.height).toBe('12px');
  });

  it('小缩放时定位框保持最小尺寸，且不出负坐标', () => {
    const style = resolvePdfMarkerStyle(800, 1, { left: 1, top: 800 });

    expect(style?.left).toBe('0px');
    expect(style?.top).toBe('0px');
    expect(style?.width).toBe('12px');
  });
});
