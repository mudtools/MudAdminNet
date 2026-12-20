import type { AiModelOption } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import { buildModelOptions } from './model-options';

function model(
  modelKey: string,
  displayName: string,
  overrides: Partial<AiModelOption> = {},
): AiModelOption {
  return {
    displayName,
    isDefault: false,
    modelKey,
    supportsTools: true,
    supportsVision: false,
    ...overrides,
  };
}

/**
 * PC 端只验证 label 文案组装；来源优先级、置顶与护栏口径由
 * `@mud/core/ai` 的 `model-choices.test.ts` 统一守护。
 */
describe('buildModelOptions label 组装', () => {
  it('按来源拼接标注并追加视觉后缀', () => {
    const options = buildModelOptions({
      agentBoundModelKey: 'bound',
      models: [
        model('sys', '系统模型', { isDefault: true }),
        model('bound', '智能体模型'),
        model('mine', '我的模型', { supportsVision: true }),
      ],
      toolRequired: false,
      userDefaultModelKey: 'mine',
    });
    expect(options.map((item) => item.value)).toEqual(['bound', 'sys', 'mine']);
    expect(options[0]?.label).toBe('智能体模型（智能体默认）');
    expect(options.find((item) => item.value === 'mine')?.label).toBe(
      '我的模型（我的默认） · 视觉',
    );
    expect(options.find((item) => item.value === 'sys')?.label).toBe(
      '系统模型',
    );
  });

  it('禁用项追加「不支持工具」且顺序在视觉之后', () => {
    const options = buildModelOptions({
      models: [
        model('plain', '纯文本模型', {
          supportsTools: false,
          supportsVision: true,
        }),
      ],
      toolRequired: true,
    });
    expect(options[0]).toMatchObject({
      disabled: true,
      label: '纯文本模型 · 视觉 · 不支持工具',
    });
  });
});
