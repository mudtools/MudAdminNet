import type { AgentDraftContextValue } from '../../../composables/agent-draft-context';
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import { AGENT_DRAFT_CONTEXT_KEY } from '../../../composables/agent-draft-context';
import ParamToolSelect from '../params/param-tool-select.vue';

vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const state = vi.hoisted(() => ({
  tools: [
    {
      name: 'search',
      displayName: '检索',
      description: '',
      source: '',
      requiresGrant: false,
      writesData: false,
    },
  ],
  loadFailed: false,
  optionsReady: true,
}));

vi.mock('../params/use-tool-options', async () => {
  const { ref } = await import('vue');
  return {
    useToolOptions: () => ({
      tools: ref(state.tools),
      loading: ref(false),
      loadFailed: ref(state.loadFailed),
      optionsReady: ref(state.optionsReady),
      reload: vi.fn(),
    }),
  };
});

const context = {
  t: (key: string) => key,
} as unknown as AgentDraftContextValue;

const meta = {
  key: 'toolNames',
  kind: 'array',
  required: false,
  enumOptions: [],
  itemEnumOptions: [],
  multiline: false,
  widget: 'tool-select',
  raw: {},
} satisfies WorkflowParamMeta;

describe('param-tool-select 失效引用清理', () => {
  it('仅清理不在候选列表中的已选工具，保留仍有效的选项', async () => {
    const wrapper = mount(ParamToolSelect, {
      props: { meta, params: { toolNames: ['ghost', 'search'] } },
      global: {
        provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
      },
    });
    const clear = wrapper
      .findAll('a-button')
      .find((item) => item.text().includes('pages.ai.agent.paramClearInvalid'));
    expect(clear).toBeTruthy();
    await clear?.trigger('click');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([['search']]);
  });
});
