import type { AiAgentOption, AiModelOption } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import {
  buildModelChoices,
  findAgentBoundModelKey,
  resolveEffectiveModelKey,
} from '../model-choices';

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

describe('buildModelChoices 来源标注与置顶', () => {
  it('智能体绑定置顶并标 agent，用户偏好标 user', () => {
    const items = buildModelChoices({
      agentBoundModelKey: 'bound',
      models,
      toolRequired: false,
      userDefaultModelKey: 'mine',
    });
    expect(items.map((item) => item.modelKey)).toEqual([
      'bound',
      'sys',
      'mine',
    ]);
    expect(items[0]).toMatchObject({
      modelKey: 'bound',
      source: 'agent',
      disabled: false,
    });
    expect(items.find((item) => item.modelKey === 'mine')?.source).toBe('user');
  });

  it('有智能体作用域时不标系统默认，避免三级标签', () => {
    const items = buildModelChoices({
      agentBoundModelKey: 'bound',
      models,
      toolRequired: false,
    });
    expect(items.find((item) => item.modelKey === 'sys')?.source).toBeNull();
  });

  it('无智能体作用域时标注系统默认模型', () => {
    const items = buildModelChoices({ models, toolRequired: false });
    expect(items.find((item) => item.modelKey === 'sys')?.source).toBe(
      'system',
    );
  });

  it('来源优先级为 agent > user > system', () => {
    const same = [model('dup', '同一模型', { isDefault: true })];
    const items = buildModelChoices({
      agentBoundModelKey: 'dup',
      models: same,
      toolRequired: false,
      userDefaultModelKey: 'dup',
    });
    expect(items[0]?.source).toBe('agent');
  });
});

describe('buildModelChoices 能力护栏', () => {
  it('存在工具需求时禁用不支持工具的模型并给出原因', () => {
    const items = buildModelChoices({
      models: [
        model('tool', '工具模型'),
        model('plain', '纯文本模型', { supportsTools: false }),
      ],
      toolRequired: true,
    });
    expect(items.find((item) => item.modelKey === 'plain')).toMatchObject({
      blockedReason: 'no-tools',
      disabled: true,
    });
    expect(items.find((item) => item.modelKey === 'tool')?.disabled).toBe(
      false,
    );
  });

  it('无工具需求时不因模型能力禁用选项', () => {
    const items = buildModelChoices({
      models: [model('plain', '纯文本模型', { supportsTools: false })],
      toolRequired: false,
    });
    expect(items[0]).toMatchObject({
      blockedReason: null,
      disabled: false,
      supportsTools: false,
    });
  });
});

describe('findAgentBoundModelKey', () => {
  const agents = [
    { agentId: 'a1', modelKey: 'm1' },
    { agentId: 'a2', modelKey: 'm2' },
  ] as unknown as AiAgentOption[];

  it('命中智能体返回绑定模型', () => {
    expect(findAgentBoundModelKey(agents, 'a2')).toBe('m2');
  });

  it('无智能体作用域返回 undefined', () => {
    expect(findAgentBoundModelKey(agents, null)).toBeUndefined();
  });

  it('未命中返回 undefined', () => {
    expect(findAgentBoundModelKey(agents, 'missing')).toBeUndefined();
  });
});

describe('resolveEffectiveModelKey', () => {
  it('按本地已选 > 智能体绑定 > 用户偏好 > 系统默认 > 首个解析', () => {
    const base = { models };
    expect(
      resolveEffectiveModelKey({
        ...base,
        agentBoundModelKey: 'bound',
        chatModelKey: 'chat',
        defaultModelKey: 'sys',
        userDefaultModelKey: 'mine',
      }),
    ).toBe('chat');
    expect(
      resolveEffectiveModelKey({
        ...base,
        agentBoundModelKey: 'bound',
        defaultModelKey: 'sys',
        userDefaultModelKey: 'mine',
      }),
    ).toBe('bound');
    expect(
      resolveEffectiveModelKey({
        ...base,
        defaultModelKey: 'sys',
        userDefaultModelKey: 'mine',
      }),
    ).toBe('mine');
    expect(resolveEffectiveModelKey({ ...base, defaultModelKey: 'sys' })).toBe(
      'sys',
    );
    expect(resolveEffectiveModelKey(base)).toBe('sys');
  });

  it('全部缺失时回退到列表首个', () => {
    expect(
      resolveEffectiveModelKey({ models: [model('only', '唯一模型')] }),
    ).toBe('only');
  });
});
