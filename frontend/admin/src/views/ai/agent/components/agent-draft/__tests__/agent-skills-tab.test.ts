import type { AgentDraftContextValue } from '../../../composables/agent-draft-context';

import { mount } from '@vue/test-utils';
import { computed, reactive, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getDefaultValues } from '../../../composables/agent-draft-config';
import { AGENT_DRAFT_CONTEXT_KEY } from '../../../composables/agent-draft-context';
import AgentSkillsTab from '../AgentSkillsTab.vue';

function createContext(
  overrides: {
    invalidReferenceCount?: number;
  } = {},
) {
  const form = reactive(getDefaultValues());
  const invalidReferenceCount = overrides.invalidReferenceCount ?? 3;

  const draft = {
    contextRules: computed(() => []),
    formRules: {
      mcpServerIds: [],
      skillVersionIds: [],
      subAgentIds: [],
      toolNames: [],
    },
    numericRules: { maxMessages: [], maxReferenceDepth: [] },
    orchestrationAdvancedOpen: ref<string[]>(['budget']),
    skillSubTab: ref<'mcp' | 'skills' | 'tools'>('tools'),
  };
  const options = {
    clearInvalidReferences: vi.fn(),
    filteredMcpCards: computed(() => []),
    filteredSkillCards: computed(() => []),
    filteredToolCards: computed(() => []),
    invalidMcpIds: computed(() => ['9002']),
    invalidReferenceCount: computed(() => invalidReferenceCount),
    invalidSkillVersionIds: computed(() => ['v1']),
    invalidSubAgentIds: computed(() => ['agent-x']),
    maxContextExtra: computed(() => ''),
    mcpKeyword: ref(''),
    mcpMax: computed(() => 100),
    schemaLimit: vi.fn(() => 8),
    skillKeyword: ref(''),
    skillKeys: computed<string[]>({
      get: () => [],
      set: () => undefined,
    }),
    skillMax: computed(() => 50),
    skillSubTabOptions: computed(() => [
      { label: '工具', value: 'tools' },
      { label: '技能', value: 'skills' },
      { label: 'MCP', value: 'mcp' },
    ]),
    subAgentOptions: computed(() => [{ label: '子智能体', value: 'agent-2' }]),
    toolKeyword: ref(''),
    toolMax: computed(() => 100),
    upgradeSkill: vi.fn(),
  };

  return {
    context: {
      createPrompt: vi.fn(),
      draft,
      form,
      options,
      t: (key: string) => key,
    } as unknown as AgentDraftContextValue,
    form,
    options,
  };
}

function mountTab(context: AgentDraftContextValue) {
  return mount(AgentSkillsTab, {
    global: {
      provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
      stubs: {
        'a-button': { template: '<button><slot /></button>' },
        AgentSkillPicker: true,
        Alert: {
          props: ['type'],
          setup(_: unknown, { slots }: any) {
            return () => slots.default?.();
          },
        },
        Col: true,
        Collapse: {
          setup(_: unknown, { slots }: any) {
            return () => slots.default?.();
          },
        },
        CollapsePanel: {
          setup(_: unknown, { slots }: any) {
            return () => slots.default?.();
          },
        },
        FormInputNumber: true,
        FormItem: {
          props: ['class', 'label', 'name', 'rules', 'tooltip'],
          setup(_: unknown, { slots }: any) {
            return () => slots.default?.();
          },
        },
        FormSelect: true,
        Row: true,
        Segmented: {
          props: ['options', 'value'],
          template: '<div />',
        },
      },
    },
  });
}

describe('AgentSkillsTab', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('渲染三个技能子页说明与编排区，并在存在无效引用时给出一键清理入口', async () => {
    const { context, options } = createContext();
    const wrapper = mountTab(context);

    const text = wrapper.text();
    expect(text).toContain('pages.ai.agent.toolNamesExtra');
    expect(text).toContain('pages.ai.agent.skillsExtra');
    expect(text).toContain('pages.ai.agent.mcpServersExtra');
    expect(text).toContain('pages.ai.agent.groupOrchestration');
    expect(text).toContain('pages.ai.agent.invalidReferencesTip');

    const clearButton = wrapper
      .findAll('button')
      .find((item) =>
        item.text().includes('pages.ai.agent.clearInvalidReferences'),
      );
    expect(clearButton).toBeTruthy();
    if (!clearButton) {
      throw new Error('缺少无效引用清理按钮');
    }
    await clearButton.trigger('click');

    expect(options.clearInvalidReferences).toHaveBeenCalledTimes(1);
  });

  it('没有无效引用时不展示清理告警', () => {
    const { context } = createContext({ invalidReferenceCount: 0 });
    const wrapper = mountTab(context);

    expect(wrapper.text()).not.toContain('pages.ai.agent.invalidReferencesTip');
  });
});
