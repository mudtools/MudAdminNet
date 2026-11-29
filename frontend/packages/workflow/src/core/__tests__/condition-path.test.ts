import { describe, expect, it } from 'vitest';

import {
  getConditionPathValue,
  hasConditionPath,
  parseConditionPath,
  validateConditionPath,
} from '../condition-path.js';

describe('条件路径', () => {
  it('支持系统变量、formData 对象成员与数组下标', () => {
    expect(parseConditionPath('businessId')).toMatchObject({
      root: 'variable',
      variable: 'businessId',
    });
    expect(parseConditionPath('formData.items[0].amount')).toEqual({
      root: 'formData',
      segments: [
        { key: 'items', kind: 'key' },
        { index: 0, kind: 'index' },
        { key: 'amount', kind: 'key' },
      ],
      variable: 'formData',
    });
    expect(validateConditionPath('formData.items[2].amount')).toBeNull();
  });

  it.each([
    '',
    'formData',
    'formData.',
    'formData..amount',
    'formData.items[-1]',
    'formData.items[9007199254740992]',
    'formData.items[0',
    'formData.__proto__.value',
    '__proto__.value',
    'constructor.value',
    'formData.amount;alert(1)',
    ' formData.amount',
  ])('拒绝非法路径 %s', (path) => {
    expect(parseConditionPath(path)).toBeNull();
    expect(validateConditionPath(path)).not.toBeNull();
  });

  it('读取时区分缺失与 false、0、null', () => {
    const data = {
      businessId: 'B1',
      formData: { details: { amount: 0, flag: false, value: null } },
    };
    expect(hasConditionPath(data, 'businessId')).toBe(true);
    expect(getConditionPathValue(data, 'businessId')).toBe('B1');
    expect(hasConditionPath(data, 'formData.details.flag')).toBe(true);
    expect(getConditionPathValue(data, 'formData.details.flag')).toBe(false);
    expect(getConditionPathValue(data, 'formData.details.amount')).toBe(0);
    expect(getConditionPathValue(data, 'formData.details.value')).toBeNull();
    expect(hasConditionPath(data, 'formData.details.missing')).toBe(false);
    expect(
      getConditionPathValue(data, 'formData.details.missing'),
    ).toBeUndefined();
  });

  it('不读取对象原型上的根属性或成员', () => {
    expect(hasConditionPath({}, 'toString.name')).toBe(false);
    expect(getConditionPathValue({}, '__proto__.toString')).toBeUndefined();
  });
});
