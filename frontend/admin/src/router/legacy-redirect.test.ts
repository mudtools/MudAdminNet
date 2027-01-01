import { describe, expect, it } from 'vitest';

import { resolveLegacyAiOpsRedirect } from './legacy-redirect';

describe('旧 AI 运营页地址重定向', () => {
  it.each([
    ['/ai/usage', '/ai-ops/usage'],
    ['/ai/quota', '/ai-ops/quota'],
    ['/ai/auto-task', '/ai-ops/auto-task'],
    ['/ai/agent-run', '/ai-ops/run-records'],
    ['/ai/eval', '/ai-ops/eval'],
  ])('旧地址 %s 重定向到 %s', (legacy, target) => {
    expect(resolveLegacyAiOpsRedirect(legacy)).toBe(target);
  });

  it('配置页、新运营页与其它路径不触发重定向', () => {
    for (const path of [
      '/ai/model',
      '/ai/agent',
      '/ai-ops/usage',
      '/ai-knowledge/library',
      '/dashboard',
    ]) {
      expect(resolveLegacyAiOpsRedirect(path)).toBeNull();
    }
  });
});
