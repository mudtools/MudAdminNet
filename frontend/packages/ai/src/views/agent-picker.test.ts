import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import AgentPicker from './agent-picker.vue';

function agent(overrides: Record<string, unknown> = {}) {
  return {
    agentId: '1',
    agentKey: 'agent-1',
    name: '测试智能体',
    versionNo: 1,
    modelKey: 'chat-main',
    basic: { openQuestions: [] },
    ...overrides,
  } as never;
}

function mountPicker(agents: unknown[], props: Record<string, unknown> = {}) {
  return mount(AgentPicker, { props: { agents: agents as never, ...props } });
}

describe('AgentPicker 能力规模', () => {
  it('卡片应展示知识库、工具与 MCP 数量', () => {
    const wrapper = mountPicker([
      agent({ knowledgeCount: 2, mcpServerCount: 1, toolCount: 3 }),
    ]);

    const text = wrapper.text();
    expect(text).toContain('2 个知识库');
    expect(text).toContain('3 个工具');
    expect(text).toContain('1 个 MCP');
  });

  it('后端未下发计数时按 0 展示，且不渲染 MCP 标签', () => {
    const wrapper = mountPicker([agent({ name: '纯对话助手' })]);

    const text = wrapper.text();
    expect(text).toContain('0 个知识库');
    expect(text).toContain('0 个工具');
    expect(text).not.toContain('个 MCP');
  });

  it('有未发布改动仅对可管理智能体的用户展示', () => {
    const draftAgent = agent({ hasUnpublishedDraft: true });

    expect(mountPicker([draftAgent]).text()).not.toContain('有未发布改动');
    expect(
      mountPicker([draftAgent], { canManageAgents: true }).text(),
    ).toContain('有未发布改动');
  });
});
