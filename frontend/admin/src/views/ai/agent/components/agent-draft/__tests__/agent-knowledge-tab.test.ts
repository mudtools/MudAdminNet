import type { VueWrapper } from '@vue/test-utils';

import type { AgentDraftContextValue } from '../../../composables/agent-draft-context';

import { mount } from '@vue/test-utils';
import { computed, reactive } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getDefaultValues } from '../../../composables/agent-draft-config';
import { AGENT_DRAFT_CONTEXT_KEY } from '../../../composables/agent-draft-context';
import AgentKnowledgeTab from '../AgentKnowledgeTab.vue';

// 选择器数据源依赖 Shell 上下文（权限），单测只关心控件装配与联动
vi.mock('@/components/selectors', () => ({
  createKnowledgeSelectorSource: () => ({}),
  knowledgeSelectorColumns: () => [],
  knowledgeStatusOptions: () => [],
}));

function createContext() {
  const form = reactive(getDefaultValues());
  const draft = {
    handleRecallChange: vi.fn(),
    numericRules: { threshold: [], topK: [] },
    setKnowledgeIds: vi.fn(),
  };
  const options = {
    rerankOptions: computed(() => []),
    schemaLimit: vi.fn(() => 50),
  };

  return {
    context: {
      draft,
      form,
      options,
      t: (key: string) => key,
    } as unknown as AgentDraftContextValue,
    form,
  };
}

function mountTab(context: AgentDraftContextValue) {
  return mount(AgentKnowledgeTab, {
    global: {
      provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
      stubs: {
        Col: true,
        FormInputNumber: true,
        ModelSelect: true,
        Row: true,
        SelectorField: true,
        Switch: {
          props: ['checked', 'disabled'],
          template: '<div />',
        },
        TextArea: true,
      },
    },
  });
}

/** 两个 Segmented：检索模式、检索深度 */
function findSegments(
  wrapper: ReturnType<typeof mountTab>,
): [VueWrapper, VueWrapper] {
  const segments = wrapper.findAllComponents({ name: 'ASegmented' });
  expect(segments).toHaveLength(2);
  const [modeSeg, depthSeg] = segments;
  if (!modeSeg || !depthSeg) {
    throw new Error('缺少检索模式或检索深度控件');
  }
  return [modeSeg, depthSeg];
}

describe('AgentKnowledgeTab 检索模式与深度控件', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('渲染检索模式与深度两项控件并给出选项文案', () => {
    const { context } = createContext();
    const wrapper = mountTab(context);
    const text = wrapper.text();

    expect(text).toContain('pages.ai.agent.retrievalMode');
    expect(text).toContain('pages.ai.agent.agenticDepth');
    expect(text).toContain('pages.ai.agent.retrievalModePrefetch');
    expect(text).toContain('pages.ai.agent.retrievalModeAgentic');
    expect(text).toContain('pages.ai.agent.agenticDepthLow');
    expect(text).toContain('pages.ai.agent.agenticDepthMedium');
    expect(text).toContain('pages.ai.agent.agenticDepthHigh');
  });

  it('预注入模式下检索深度禁用，切换多步检索后启用', async () => {
    const { context, form } = createContext();
    const wrapper = mountTab(context);
    const [modeSeg, depthSeg] = findSegments(wrapper);

    expect(form.retrievalMode).toBe('prefetch');
    expect(modeSeg.classes()).not.toContain('ant-segmented-disabled');
    expect(depthSeg.classes()).toContain('ant-segmented-disabled');

    await modeSeg.vm.$emit('update:value', 'agentic');

    expect(form.retrievalMode).toBe('agentic');
    expect(depthSeg.classes()).not.toContain('ant-segmented-disabled');
  });

  it('关闭知识召回时两个控件同时禁用（与严格无命中口径一致）', async () => {
    const { context, form } = createContext();
    const wrapper = mountTab(context);

    form.recallEnabled = false;
    await wrapper.vm.$nextTick();

    const [modeSeg, depthSeg] = findSegments(wrapper);
    expect(modeSeg.classes()).toContain('ant-segmented-disabled');
    expect(depthSeg.classes()).toContain('ant-segmented-disabled');
  });

  it('选择检索深度写回表单', async () => {
    const { context, form } = createContext();
    const wrapper = mountTab(context);
    const [, depthSeg] = findSegments(wrapper);

    await depthSeg.vm.$emit('update:value', 'high');

    expect(form.agenticDepth).toBe('high');
  });
});
