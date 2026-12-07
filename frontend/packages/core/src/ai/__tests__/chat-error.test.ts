import { SseStreamError } from '@mud/core/sse';
import { describe, expect, it } from 'vitest';

import { resolveChatError, resolveTransportError } from '../chat-error';

describe('resolveChatError', () => {
  it('已知错误码使用固定文案，不拼接后端细节', () => {
    expect(resolveChatError({ code: 'rate_limited', message: 'x' })).toBe(
      '请求过于频繁，请稍后重试',
    );
    expect(resolveChatError({ code: 'quota_exceeded' })).toContain('上限');
  });

  it('智能体与模型问题使用不同文案，分别指向治理对象（PRD BUG-01）', () => {
    expect(resolveChatError({ code: 'model_unavailable' })).toContain(
      'AI 模型配置',
    );
    expect(resolveChatError({ code: 'agent_unavailable' })).toContain('智能体');
    expect(resolveChatError({ code: 'model_locked' })).toContain('锁定');
    // 不再复用模型文案描述智能体问题
    expect(resolveChatError({ code: 'agent_unavailable' })).not.toContain(
      '模型不可用',
    );
  });

  it('未知错误码回落后端脱敏文案', () => {
    expect(resolveChatError({ code: 'unknown', message: '上游超时' })).toBe(
      '上游超时',
    );
  });

  it('作用域错误按固定文案展示，不回显知识库名称', () => {
    expect(resolveChatError({ code: 'scope_conflict' })).toContain('作用域');
    expect(resolveChatError({ code: 'scope_unavailable' })).toBe(
      '知识库不可用',
    );
  });

  it('空载荷给出兜底文案', () => {
    expect(resolveChatError()).toBe('生成失败');
  });
});

describe('resolveTransportError', () => {
  it('HTTP 429 应提示稍后重试', () => {
    expect(resolveTransportError(new SseStreamError('Too Many', 429))).toBe(
      '请求过于频繁，请稍后重试',
    );
  });

  it('HTTP 403 应提示无权限', () => {
    expect(
      resolveTransportError(new SseStreamError('Forbidden', 403)),
    ).toContain('权限');
  });

  it('普通异常透出自身文案', () => {
    expect(resolveTransportError(new Error('网络中断'))).toBe('网络中断');
  });
});
