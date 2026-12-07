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

const models = [
  model('sys', '系统模型', { isDefault: true }),
  model('bound', '智能体模型'),
  model('mine', '我的模型'),
];

describe('buildModelOptions 来源标注与置顶', () => {
  it('智能体绑定模型置顶并标注「智能体默认」，用户偏好标注「我的默认」', () => {
    const options = buildModelOptions({
      agentBoundModelKey: 'bound',
      models,
      toolRequired: false,
      userDefaultModelKey: 'mine',
    });
    expect(options.map((item) => item.value)).toEqual(['bound', 'sys', 'mine']);
    expect(options[0]?.label).toBe('智能体模型（智能体默认）');
    expect(options.find((item) => item.value === 'mine')?.label).toBe(
      '我的模型（我的默认）',
    );
  });

  it('有智能体作用域时不展示「系统默认」，避免三级标签', () => {
    const options = buildModelOptions({
      agentBoundModelKey: 'bound',
      models,
      toolRequired: false,
    });
    expect(options.find((item) => item.value === 'sys')?.label).toBe(
      '系统模型',
    );
  });

  it('无智能体作用域时标注系统默认模型', () => {
    const options = buildModelOptions({
      models,
      toolRequired: false,
    });
    expect(options.find((item) => item.value === 'sys')?.label).toBe(
      '系统模型（系统默认）',
    );
  });
});

describe('buildModelOptions 能力护栏', () => {
  it('存在工具需求时禁用不支持工具的模型并给出原因', () => {
    const options = buildModelOptions({
      models: [
        model('tool', '工具模型'),
        model('plain', '纯文本模型', { supportsTools: false }),
      ],
      toolRequired: true,
    });
    expect(options.find((item) => item.value === 'plain')).toMatchObject({
      disabled: true,
      label: '纯文本模型 · 不支持工具',
    });
    expect(options.find((item) => item.value === 'tool')?.disabled).toBe(false);
  });

  it('无工具需求时不因模型能力禁用选项', () => {
    const options = buildModelOptions({
      models: [model('plain', '纯文本模型', { supportsTools: false })],
      toolRequired: false,
    });
    expect(options[0]?.disabled).toBe(false);
  });
});
