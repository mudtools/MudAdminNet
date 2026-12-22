import type { AiKnowledge } from '@/api/ai/knowledge/model';

import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeFormDrawer from '../knowledge-form-drawer.vue';

const state = vi.hoisted(() => ({
  close: vi.fn(),
  confirm: vi.fn(),
  drawerLoading: vi.fn(),
  drawerOptions: null as any,
  formProps: null as any,
  getData: vi.fn(),
  lock: vi.fn(),
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  validate: vi.fn(),
}));

const api = vi.hoisted(() => ({
  aiKnowledgeAdd: vi.fn(),
  aiKnowledgeEmbeddingModels: vi.fn(),
  aiKnowledgeRerankModels: vi.fn(),
  aiKnowledgeUpdate: vi.fn(),
  aiKnowledgeVisionModels: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

// 字典链路依赖运行时网络，表单测试只关心展示与提交参数，用带值回退的空替身
vi.mock('@/utils/dict', () => {
  function match(
    options: Array<{ label: string; value: string }>,
    value: unknown,
  ) {
    if (value === undefined || value === null) return undefined;
    const text = String(value);
    return options.find(
      (item) => String(item.value) === text || item.label === text,
    );
  }
  return {
    dictLabel: (
      options: Array<{ label: string; value: string }>,
      value?: null | number | string,
    ): string =>
      value === undefined || value === null
        ? ''
        : (match(options, value)?.label ?? String(value)),
    findDictOption: match,
    getDictOptions: () => [],
    isDictLoading: () => false,
  };
});

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    useVbenDrawer: (options: any) => {
      state.drawerOptions = options;
      const Drawer = {
        name: 'BasicDrawer',
        props: ['size', 'title'],
        setup(_: unknown, { slots }: any) {
          return () => h('div', { class: 'drawer' }, slots.default?.());
        },
      };
      return [
        Drawer,
        {
          close: state.close,
          drawerLoading: state.drawerLoading,
          getData: state.getData,
          lock: state.lock,
        },
      ];
    },
  };
});

vi.mock('@/components/global/form', async () => {
  const { h } = await import('vue');
  return {
    FormInputNumber: {
      name: 'FormInputNumber',
      props: ['max', 'min', 'placeholder', 'step', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            class: 'number-input',
            onInput: (event: any) =>
              emit(
                'update:value',
                event.target.value === '' ? null : Number(event.target.value),
              ),
            value: props.value ?? '',
          });
      },
    },
  };
});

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
    setup(props: any, { expose, slots }: any) {
      state.formProps = props;
      expose({ validate: state.validate });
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
  const Collapse = passthrough('Collapse', ['activeKey', 'ghost', 'size']);
  const CollapsePanel = {
    name: 'CollapsePanel',
    props: ['forceRender', 'header'],
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: 'collapse-panel' }, [
          h('div', { class: 'collapse-header' }, props.header),
          slots.default?.(),
        ]);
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
    Button: passthrough('Button', ['disabled', 'size', 'type']),
    Collapse,
    CollapsePanel,
    Divider: passthrough('Divider'),
    Empty: passthrough('Empty', ['description']),
    Form,
    FormItem,
    Input,
    message: state.message,
    Modal: { confirm: state.confirm },
    Select,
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
  state.validate.mockResolvedValue(true);
  state.getData.mockReturnValue({ record: null });
  // 默认让确认弹窗走「确定」，避免测试里 await 永不收敛
  state.confirm.mockImplementation((options: any) => options.onOk?.());
  api.aiKnowledgeEmbeddingModels.mockResolvedValue([embeddingOption]);
  api.aiKnowledgeRerankModels.mockResolvedValue([rerankOption]);
  api.aiKnowledgeVisionModels.mockResolvedValue([visionOption]);
  api.aiKnowledgeAdd.mockResolvedValue(1);
  api.aiKnowledgeUpdate.mockResolvedValue(1);
});

async function openDrawer(record: AiKnowledge | null = null) {
  state.getData.mockReturnValue({ record });
  const wrapper = mount(KnowledgeFormDrawer);
  await state.drawerOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

async function submit() {
  await state.drawerOptions.onConfirm();
  await flushPromises();
}

describe('知识库表单（抽屉）', () => {
  it('新增时提交所选重排模型', async () => {
    const wrapper = await openDrawer();

    await wrapper.find('input').setValue('测试知识库');
    const selects = wrapper.findAll('select');
    await selects[0]?.setValue('embedding');
    await selects[1]?.setValue('rerank-bge');
    await submit();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({
        embeddingModelKey: 'embedding',
        name: '测试知识库',
        rerankModelKey: 'rerank-bge',
      }),
    );
  });

  it('创建成功回传新库 id，由列表页给出上传引导', async () => {
    const wrapper = await openDrawer();

    await wrapper.find('input').setValue('测试知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await submit();

    expect(wrapper.emitted('created')?.[0]).toEqual([1]);
    expect(wrapper.emitted('reload')).toBeTruthy();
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
    const wrapper = await openDrawer(record);

    await wrapper.findAll('select')[1]?.setValue('');
    await submit();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({
        id: '1',
        rerankModelKey: null,
        version: 2,
      }),
    );
  });

  it('分块参数变更只确认一次，并列出改动字段', async () => {
    const record = {
      chunkOverlapChars: null,
      chunkTargetChars: null,
      documentCount: 3,
      embeddingModelKey: 'embedding',
      id: '4',
      name: '分块知识库',
      rerankModelKey: null,
      version: 2,
    } as unknown as AiKnowledge;
    const wrapper = await openDrawer(record);

    await wrapper.findAll('input.number-input')[0]?.setValue('1000');
    await submit();

    expect(state.confirm).toHaveBeenCalledTimes(1);
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ chunkTargetChars: 1000, id: '4' }),
    );
  });

  it('重排模型列表加载失败仅提示，不影响保存', async () => {
    api.aiKnowledgeRerankModels.mockRejectedValue(new Error('无权限'));
    const wrapper = await openDrawer();

    expect(state.message.warning).toHaveBeenCalledWith('无权限');
    await wrapper.find('input').setValue('测试知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await submit();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ rerankModelKey: null }),
    );
  });

  it('新增时提交所选视觉模型', async () => {
    const wrapper = await openDrawer();

    await wrapper.find('input').setValue('视觉知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.findAll('select')[2]?.setValue('qwen-vl');
    await submit();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ visualModelKey: 'qwen-vl' }),
    );
  });

  it('父子分块开关应随表单提交', async () => {
    const wrapper = await openDrawer();

    await wrapper.find('input').setValue('父子知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await wrapper.findAll('select')[6]?.setValue('on');
    await submit();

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
    const wrapper = await openDrawer(record);

    await wrapper.findAll('select')[7]?.setValue('on');
    await submit();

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
    const wrapper = await openDrawer(record);

    await wrapper.find('.switch').trigger('click');
    await submit();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ id: '3', rankFeatureEnabled: true }),
    );
  });

  it('Claim Filter 开关应随表单提交且不触发重建确认', async () => {
    const record = {
      chunkOverlapChars: null,
      chunkTargetChars: null,
      claimFilterEnabled: null,
      defaultOcrMode: 'Enhanced',
      documentCount: 3,
      embeddingModelKey: 'embedding',
      id: '4',
      metadataSchemaJson: null,
      name: 'Claim Filter 知识库',
      parentChild: null,
      rankFeatureEnabled: false,
      vectorOnly: null,
      version: 2,
    } as unknown as AiKnowledge;
    const wrapper = await openDrawer(record);

    // Claim Filter 是检索分组最后一个下拉（顺序：纯向量 → Claim Filter）
    const selects = wrapper.findAll('select');
    await selects[selects.length - 1]?.setValue('on');
    await submit();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(api.aiKnowledgeUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ id: '4', claimFilterEnabled: true }),
    );
  });

  it('视觉模型列表加载失败仅提示，提交回落为 null', async () => {
    api.aiKnowledgeVisionModels.mockRejectedValue(new Error('视觉无权限'));
    const wrapper = await openDrawer();

    expect(state.message.warning).toHaveBeenCalledWith('视觉无权限');
    await wrapper.find('input').setValue('测试知识库');
    await wrapper.findAll('select')[0]?.setValue('embedding');
    await submit();

    expect(api.aiKnowledgeAdd).toHaveBeenCalledWith(
      expect.objectContaining({ visualModelKey: null }),
    );
  });

  it('元数据 Schema 只接受 JSON 数组；留空表示不抽取', async () => {
    await openDrawer();
    const validator = state.formProps.rules.metadataSchemaJson[0].validator;

    await expect(validator({}, '')).resolves.toBeUndefined();
    await expect(validator({}, '[]')).resolves.toBeUndefined();
    await expect(validator({}, '{"a":1}')).rejects.toThrow();
    await expect(validator({}, 'not-json')).rejects.toThrow();
  });

  it('校验失败时不提交，并展开错误所在分组', async () => {
    state.validate.mockRejectedValueOnce({
      errorFields: [{ name: ['metadataSchemaJson'] }],
    });
    const wrapper = await openDrawer();

    await submit();

    expect(api.aiKnowledgeAdd).not.toHaveBeenCalled();
    expect(wrapper.html()).toContain('collapse-panel');
  });

  it('有未保存修改时关闭需确认，取消则保持打开', async () => {
    state.confirm.mockImplementation((options: any) => options.onCancel?.());
    const wrapper = await openDrawer();
    await wrapper.find('input').setValue('未保存名称');

    const allowed = await state.drawerOptions.onBeforeClose();

    expect(state.confirm).toHaveBeenCalledTimes(1);
    expect(allowed).toBe(false);
  });

  it('未修改时关闭不再确认', async () => {
    await openDrawer();

    const allowed = await state.drawerOptions.onBeforeClose();

    expect(state.confirm).not.toHaveBeenCalled();
    expect(allowed).toBe(true);
  });
});
