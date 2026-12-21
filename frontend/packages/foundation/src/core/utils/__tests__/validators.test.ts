import { describe, expect, it } from 'vitest';

import {
  CHINESE_MOBILE_PATTERN,
  EMAIL_PATTERN,
  isChineseMobile,
  isEmail,
} from '../validators';

describe('CHINESE_MOBILE_PATTERN', () => {
  it('放行全部合法号段（含 6/9 号段）', () => {
    for (const value of [
      '13000000000',
      '13800000000',
      '16600000000',
      '19900000000',
    ]) {
      expect(CHINESE_MOBILE_PATTERN.test(value)).toBe(true);
    }
  });

  it('拒绝含逗号的旧错误写法与非法格式', () => {
    for (const value of ['13,123456789', '12345678901', '12800000000']) {
      expect(CHINESE_MOBILE_PATTERN.test(value)).toBe(false);
    }
  });
});

describe('isChineseMobile', () => {
  it('空值不放行（必填由调用方控制）', () => {
    expect(isChineseMobile(undefined)).toBe(false);
    expect(isChineseMobile(null)).toBe(false);
    expect(isChineseMobile('')).toBe(false);
    expect(isChineseMobile('   ')).toBe(false);
  });

  it('两端空白不影响判断', () => {
    expect(isChineseMobile(' 13800000000 ')).toBe(true);
  });
});

describe('EMAIL_PATTERN / isEmail', () => {
  it('放行常规邮箱', () => {
    expect(EMAIL_PATTERN.test('a.b+c@sub.example.com')).toBe(true);
  });

  it('拒绝缺域名、缺顶级域与空格', () => {
    for (const value of ['a@b', 'a b@example.com', 'a@example']) {
      expect(EMAIL_PATTERN.test(value)).toBe(false);
      expect(isEmail(value)).toBe(false);
    }
  });

  it('空值不放行', () => {
    expect(isEmail(undefined)).toBe(false);
    expect(isEmail('')).toBe(false);
  });
});
