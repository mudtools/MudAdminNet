import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ModelSelect from '../model-select.vue';

const api = vi.hoisted(() => ({
  aiKnowledgeRerankModels: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeEmbeddingModels: vi.fn(),
  aiKnowledgeRerankModels: (...args: unknown[]) =>
    api.aiKnowledgeRerankModels(...args),
  aiKnowledgeVisionModels: vi.fn(),
}));

vi.mock('@/api/ai/model', () => ({ aiModelList: vi.fn() }));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) => {
      if (key === 'pages.ai.common.modelUnavailable') {
        return `模型 ${String(params?.key)}（不可用）`;
      }
      if (key === 'pages.ai.common.modelDisabled') {
        return '已停用';
      }
      if (key === 'pages.ai.common.modelDimension') {
        return `${String(params?.count)} 维`;
      }
      return key;
    },
  }),
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const Select = defineComponent({
    emits: ['change'],
    name: 'AntSelect',
    props: [
      'allowClear',
      'disabled',
      'loading',
      'optionFilterProp',
      'options',
      'placeholder',
      'showSearch',
      'size',
      'value',
    ],
    setup() {
      return () => h('div', { class: 'select-stub' });
    },
  });
  return { Select };
});

function mountSelect(props: Record<string, unknown>) {
  return mount(ModelSelect, { props: props as never });
}

async function flush() {
  await flushPromises();
}

function selectProps(wrapper: ReturnType<typeof mountSelect>) {
  return wrapper.findComponent({ name: 'AntSelect' });
}

describe('ModelSelect', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('受控 options 直接透传（含停用态）', async () => {
    const wrapper = mountSelect({
      options: [
        { disabled: true, label: 'BGE-R（bge-r） · 已停用', value: 'bge-r' },
      ],
      purpose: 'Rerank',
      value: null,
    });
    await flush();

    const options = selectProps(wrapper).props('options') as {
      disabled?: boolean;
      label: string;
    }[];
    expect(options).toHaveLength(1);
    expect(options[0]?.label).toContain('已停用');
    expect(options[0]?.disabled).toBe(true);
  });

  it('已选模型不在列表中时补「不可用」占位', async () => {
    api.aiKnowledgeRerankModels.mockResolvedValue([]);

    const wrapper = mountSelect({ purpose: 'Rerank', value: 'gone' });
    await flush();

    const options = selectProps(wrapper).props('options') as {
      disabled?: boolean;
      label: string;
      value: string;
    }[];
    const placeholder = options.find((item) => item.value === 'gone');
    expect(placeholder?.label).toBe('模型 gone（不可用）');
    expect(placeholder?.disabled).toBe(true);
  });

  it('keepUnavailable=false 时不补占位', async () => {
    api.aiKnowledgeRerankModels.mockResolvedValue([]);

    const wrapper = mountSelect({
      keepUnavailable: false,
      purpose: 'Rerank',
      value: 'gone',
    });
    await flush();

    const options = selectProps(wrapper).props('options') as {
      value: string;
    }[];
    expect(options).toHaveLength(0);
  });

  it('选择变更时向父级回传 value 与 change', async () => {
    api.aiKnowledgeRerankModels.mockResolvedValue([]);

    const wrapper = mountSelect({ purpose: 'Rerank', value: null });
    await flush();

    selectProps(wrapper).vm.$emit('change', 'bge-r');
    expect(wrapper.emitted('update:value')?.[0]).toEqual(['bge-r']);
    expect(wrapper.emitted('change')?.[0]).toEqual(['bge-r']);
  });
});
