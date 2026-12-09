import type { AiKnowledge } from '@/api/ai/knowledge/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeFormModal from '../knowledge-form-modal.vue';

const state = vi.hoisted(() => ({
  confirm: vi.fn(),
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
}));

const api = vi.hoisted(() => ({
  aiKnowledgeAdd: vi.fn(),
  aiKnowledgeEmbeddingModels: vi.fn(),
  aiKnowledgeRerankModels: vi.fn(),
  aiKnowledgeUpdate: vi.fn(),
  aiKnowledgeVisionModels: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/global/form', () => ({
  FormInputNumber: {
    name: 'FormInputNumber',
    props: ['value'],
    emits: ['update:value'],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });

  const Input = {
    name: 'Input',
    props: ['allowClear', 'maxlength', 'placeholder', 'value'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('input', {
          onInput: (event: any) => emit('update:value', event.target.value),
          value: props.value ?? '',
        });
    },
  };
  const TextArea = {
    name: 'TextArea',
    props: ['allowClear', 'maxlength', 'placeholder', 'rows', 'value'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('textarea', {
          onInput: (event: any) => emit('update:value', event.target.value),
          value: props.value ?? '',
        });
    },
  };
  const Select = {
    name: 'Select',
    props: [
      'allowClear',
      'loading',
      'optionFilterProp',
      'options',
      'placeholder',
      'showSearch',
      'value',
    ],
    emits: ['change', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'select',
          {
            class: 'select',
            onChange: (event: any) => {
              const value = event.target.value || undefined;
              emit('update:value', value);
              emit('change', value);
            },
            value: props.value ?? '',
          },
          [
            h('option', { value: '' }, props.placeholder ?? ''),
            ...(props.options ?? []).map((option: any) =>
              h('option', { value: option.value }, option.label),
            ),
          ],
        );
    },
  };
  const Form = {
    name: 'Form',
    props: ['labelCol', 'model', 'rules'],
    setup(_: unknown, { expose, slots }: any) {
      expose({ validate: async () => true });
      return () => h('form', slots.default?.());
    },
  };
  const FormItem = {
    name: 'FormItem',
    props: ['label', 'name', 'tooltip'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: 'form-item' }, slots.default?.());
    },
  };
  const ModalBase = {
    name: 'Modal',
    props: ['confirmLoading', 'open', 'title', 'width'],
    emits: ['cancel', 'ok'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        props.open
          ? h('div', { class: 'modal' }, [
              slots.default?.(),
              h(
                'button',
                {
                  class: 'modal-ok',
                  onClick: () => emit('ok'),
                },
                'ok',
              ),
            ])
          : null;
    },
  };
  const Modal = Object.assign(ModalBase, { confirm: state.confirm });
  const Spin = {
    name: 'Spin',
    props: ['spinning'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  };
  const Switch = {
    name: 'Switch',
    props: ['checked'],
    emits: ['update:checked'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'button',
          {
            class: 'switch',
            onClick: () => emit('update:checked', !props.checked),
          },
          String(Boolean(props.checked)),
        );
    },
  };

  return {
    Empty: passthrough('Empty', ['description']),
    Form,
    FormItem,
    Input,
    message: state.message,
    Modal,
    Select,
    Spin,
    Switch,
    TextArea,
  };
});

const embeddingOption = {
  modelKey: 'embedding',
  displayName: '向量模型',
  dimension: 1024,
  enabled: true,
};
const rerankOption = {
  modelKey: 'rerank-bge',
  displayName: 'BGE 重排',
  enabled: true,
};
const visionOption = {
  modelKey: 'qwen-vl',
  displayName: '通义视觉',
  enabled: true,
};

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgeEmbeddingModels.mockResolvedValue([embeddingOption]);
  api.aiKnowledgeRerankModels.mockResolvedValue([rerankOption]);
  api.aiKnowledgeVisionModels.mockResolvedValue([visionOption]);
  api.aiKnowledgeAdd.mockResolvedValue(1);
  api.aiKnowledgeUpdate.mockResolvedValue(1);
});

async function openModal(record: AiKnowledge | null = null) {
  const wrapper = mount(KnowledgeFormModal, {
    props: { open: false, record: null },
  });
  if (record) {
    await wrapper.setProps({ record });
  }
  await wrapper.setProps({ open: true });
  await flushPromises();
  return wrapper;
}

describe('知识库表单重排字段', () => {
  it('新增时提交所选重排模型', async () => {
    const wrapper = await openModal();

    await wrapper.find('input').setValue('测试知识库');
    const selects = wrapper.findAll('select');
    await selects[0]?.setValue('embedding');
    await selects[1]?.setValue('rerank-bge');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({
        embeddingModelKey: 'embedding',
        name: '测试知识库',
        rerankModelKey: 'rerank-bge',
      }),
    );
  });

  it('留空提交 null；仅改重排不触发重建索引确认', async () => {
    const record = {
      chunkOverlapChars: null,
      chunkTargetChars: null,
      documentCount: 3,
      embeddingModelKey: 'embedding',
      id: '1',
      name: '测试知识库',
      rerankModelKey: 'rerank-bge',
      version: 2,
    } as unknown as AiKnowledge;
    const wrapper = await openModal(record);

    await wrapper.findAll('select')[1]?.setValue('');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({
        id: '1',
        rerankModelKey: null,
        version: 2,
      }),
    );
  });

  it('重排模型列表加载失败仅提示，不影响保存', async () => {
    api.aiKnowledgeRerankModels.mockRejectedValue(new Error('无权限'));
    const wrapper = await openModal();

    expect(state.message.warning).toHaveBeenCalledWith('无权限');
    await wrapper.find('input').setValue('测试知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ rerankModelKey: null }),
    );
  });

  it('新增时提交所选视觉模型', async () => {
    const wrapper = await openModal();

    await wrapper.find('input').setValue('视觉知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.findAll('select')[7]?.setValue('qwen-vl');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ visualModelKey: 'qwen-vl' }),
    );
  });

  it('父子分块开关应随表单提交', async () => {
    const wrapper = await openModal();

    await wrapper.find('input').setValue('父子知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.findAll('select')[4]?.setValue('on');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ parentChild: true }),
    );
  });

  it('纯向量检索开关应随表单提交且不触发重建确认', async () => {
    const record = {
      autoQuestions: null,
      chunkOverlapChars: null,
      chunkOverlapPercent: null,
      chunkTargetChars: null,
      chunkingPreset: null,
      defaultOcrMode: 'Enhanced',
      documentCount: 3,
      embeddingModelKey: 'embedding',
      id: '2',
      metadataSchemaJson: null,
      name: '纯向量知识库',
      parentChild: null,
      vectorOnly: null,
      vectorSimilarityWeight: null,
      version: 2,
    } as unknown as AiKnowledge;
    const wrapper = await openModal(record);

    await wrapper.findAll('select')[5]?.setValue('on');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ id: '2', vectorOnly: true }),
    );
  });

  it('排序特征增强开关应随表单提交且不触发重建确认', async () => {
    const record = {
      chunkOverlapChars: null,
      chunkTargetChars: null,
      defaultOcrMode: 'Enhanced',
      documentCount: 3,
      embeddingModelKey: 'embedding',
      id: '3',
      metadataSchemaJson: null,
      name: '排序特征知识库',
      parentChild: null,
      rankFeatureEnabled: false,
      vectorOnly: null,
      version: 2,
    } as unknown as AiKnowledge;
    const wrapper = await openModal(record);

    await wrapper.find('.switch').trigger('click');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ id: '3', rankFeatureEnabled: true }),
    );
  });

  it('视觉模型列表加载失败仅提示，提交回落为 null', async () => {
    api.aiKnowledgeVisionModels.mockRejectedValue(new Error('视觉无权限'));
    const wrapper = await openModal();

    expect(state.message.warning).toHaveBeenCalledWith('视觉无权限');
    await wrapper.find('input').setValue('测试知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ visualModelKey: null }),
    );
  });
});
