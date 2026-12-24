import { describe, expect, it } from 'vitest';

import {
  boxToPercentStyle,
  defaultSupplementBox,
  joinLineText,
  mergeScore,
  pixelRectToBox,
  unionBox,
} from '../proofread-box-utils';

describe('proofread-box-utils', () => {
  it('pt 框转百分比样式并夹取越界值', () => {
    expect(
      boxToPercentStyle(
        { bottom: 421, left: 59.5, right: 535.5, top: 0 },
        595,
        842,
      ),
    ).toEqual({
      height: '50.0000%',
      left: '10.0000%',
      top: '0.0000%',
      width: '80.0000%',
    });
    expect(
      boxToPercentStyle(
        { bottom: 900, left: -10, right: 100, top: -5 },
        595,
        842,
      ).top,
    ).toBe('0.0000%');
  });

  it('像素拖拽矩形按渲染比例换算为显示 pt', () => {
    const box = pixelRectToBox(
      { height: 100, width: 200, x: 50, y: 25 },
      { height: 400, width: 800 },
      595,
      842,
    );
    expect(box).toEqual({
      bottom: 263.125,
      left: 37.1875,
      right: 185.9375,
      top: 52.625,
    });
  });

  it('像素矩形越界时收敛到页面范围内', () => {
    const box = pixelRectToBox(
      { height: 500, width: 900, x: -10, y: 400 },
      { height: 400, width: 800 },
      595,
      842,
    );
    expect(box.left).toBe(0);
    expect(box.top).toBe(842);
    expect(box.right).toBe(595);
    expect(box.bottom).toBe(842);
  });

  it('两框并集取最小左上与最大右下', () => {
    expect(
      unionBox(
        { bottom: 40, left: 10, right: 100, top: 20 },
        {
          bottom: 30,
          left: 5,
          right: 200,
          top: 60,
        },
      ),
    ).toEqual({ bottom: 40, left: 5, right: 200, top: 20 });
    expect(unionBox(null, undefined)).toBeNull();
  });

  it('合并文本按 ASCII 字母数字补空格，中文直连', () => {
    expect(joinLineText('inter ', 'national')).toBe('inter national');
    expect(joinLineText('A679', '5')).toBe('A679 5');
    expect(joinLineText('质量检验', '标准')).toBe('质量检验标准');
    expect(joinLineText('  前段  ', '  后段')).toBe('前段后段');
    expect(joinLineText('', '后段')).toBe('后段');
  });

  it('置信度按字符数加权平均且容忍缺失', () => {
    expect(mergeScore(0.8, 0.4, 8, 2)).toBeCloseTo(0.72, 5);
    expect(mergeScore(null, 0.4, 0, 2)).toBe(0.4);
    expect(mergeScore(undefined, undefined, 0, 0)).toBeNull();
  });

  it('默认补录框置于参考行下方并按页高贴底收敛', () => {
    const below = defaultSupplementBox({
      bottom: 800,
      left: 10,
      right: 100,
      top: 780,
    });
    expect(below).toEqual({ bottom: 832, left: 59.5, right: 535.5, top: 808 });

    const atEnd = defaultSupplementBox(null, 595, 842);
    expect(atEnd.top).toBe(794);
    expect(atEnd.bottom).toBe(818);

    const overflow = defaultSupplementBox({
      bottom: 830,
      left: 0,
      right: 10,
      top: 810,
    });
    expect(overflow.top).toBe(818);
    expect(overflow.bottom).toBe(842);
  });
});
