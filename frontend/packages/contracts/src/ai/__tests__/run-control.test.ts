import { describe, expect, it } from 'vitest';

import {
  AI_CHAT_RUN_ERROR_CODES,
  AI_CHAT_RUN_STATUSES,
  AI_CHAT_RUN_STOP_MODES,
  isAiChatRunErrorCode,
} from '../run-control';

describe('AI 交互运行控制契约守卫', () => {
  it('错误码守卫覆盖完整清单并拒绝未知值', () => {
    for (const code of AI_CHAT_RUN_ERROR_CODES) {
      expect(isAiChatRunErrorCode(code)).toBe(true);
    }
    expect(isAiChatRunErrorCode('timeout')).toBe(false);
    expect(isAiChatRunErrorCode('')).toBe(false);
    expect(isAiChatRunErrorCode(null)).toBe(false);
    expect(isAiChatRunErrorCode(undefined)).toBe(false);
  });

  it('状态与停止模式清单与后端固定枚举一致', () => {
    expect([...AI_CHAT_RUN_STATUSES]).toEqual([
      'running',
      'stopping',
      'stopped',
      'completed',
      'failed',
    ]);
    expect([...AI_CHAT_RUN_STOP_MODES]).toEqual(['graceful', 'immediate']);
  });
});
