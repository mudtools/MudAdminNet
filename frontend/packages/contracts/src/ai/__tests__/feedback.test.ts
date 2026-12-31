import { describe, expect, it } from 'vitest';

import {
  AI_FEEDBACK_MAX_COMMENT_LENGTH,
  AI_FEEDBACK_MAX_REASON_TAGS,
  AI_FEEDBACK_REASON_CODES,
  AI_FEEDBACK_REASONS,
  aiFeedbackReasonLabel,
  isAiFeedbackRating,
  isAiFeedbackReasonCode,
} from '../feedback';

describe('AI 反馈契约守卫', () => {
  it('评级守卫只接受 good / bad，空白与未知值均拒绝', () => {
    expect(isAiFeedbackRating('good')).toBe(true);
    expect(isAiFeedbackRating('bad')).toBe(true);
    expect(isAiFeedbackRating('')).toBe(false);
    expect(isAiFeedbackRating('neutral')).toBe(false);
    expect(isAiFeedbackRating(null)).toBe(false);
    expect(isAiFeedbackRating(undefined)).toBe(false);
  });

  it('原因码守卫与清单一一对应，未知码与 undefined 拒绝', () => {
    for (const code of AI_FEEDBACK_REASON_CODES) {
      expect(isAiFeedbackReasonCode(code)).toBe(true);
    }
    expect(isAiFeedbackReasonCode('free-text')).toBe(false);
    expect(isAiFeedbackReasonCode('')).toBe(false);
    expect(isAiFeedbackReasonCode(undefined)).toBe(false);
  });

  it('原因标签与清单同步且上限与服务端口径一致', () => {
    expect(AI_FEEDBACK_REASONS.map((item) => item.code)).toEqual([
      ...AI_FEEDBACK_REASON_CODES,
    ]);
    expect(AI_FEEDBACK_MAX_REASON_TAGS).toBe(3);
    expect(AI_FEEDBACK_MAX_COMMENT_LENGTH).toBe(200);
  });

  it('原因码文案：已知码返回中文、未知码原样返回', () => {
    expect(aiFeedbackReasonLabel('incorrect')).toBe('内容错误');
    expect(aiFeedbackReasonLabel('unknown-code')).toBe('unknown-code');
    expect(aiFeedbackReasonLabel('')).toBe('');
  });
});
