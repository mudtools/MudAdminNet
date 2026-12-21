import type { AiModel } from '@/api/ai/model/model';

import type { DOMWrapper, VueWrapper } from '@vue/test-utils';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AiModelDrawer from '../ai-model-drawer.vue';

const state = vi.hoisted(() => ({
  close: vi.fn(),
  confirm: null as null | Record<string, unknown>,
  drawerOptions: null as any,
  getData: vi.fn(),
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  validate: vi.fn(),
}));

const api = vi.hoisted(() => ({
  aiModelAdd: vi.fn(),
  aiModelInfo: vi.fn(),
  aiModelList: vi.fn(),
  aiModelPresets: vi.fn(),
  aiModelTest: vi.fn(),
  aiModelUpdate: vi.fn(),
}));
vi.mock('@/api/ai/model', () => api);

vi.mock('@/utils/dict', () => ({ getDictOptions: () => [] }));

vi.mock('@/components', () => {
  const TypeIcon = {
    name: 'AiModelTypeIcon',
    props: ['type'],
    setup: () => () => h('span', { class: 'type-icon' }),
  };
  const TypeLabel = {
    name: 'AiModelTypeLabel',
    props: ['type'],
    setup: (props: any) => () => h('span', { class: 'type-label' }, props.type),
  };
  return {
    AiModelTypeIcon: TypeIcon,
    AiModelTypeLabel: TypeLabel,
    useVbenDrawer: (options: any) => {
      state.drawerOptions = options;
      const Drawer = {
        name: 'BasicDrawer',
        props: ['size', 'title'],
        setup(_: unknown, { slots }: any) {
          return () =>
            h('div', { class: 'drawer' }, [
              slots.default?.(),
              slots['center-footer']?.(),
              slots.extra?.(),
            ]);
        },
      };
      return [
        Drawer,
        {
          close: state.close,
          drawerLoading: vi.fn(),
          getData: state.getData,
          lock: vi.fn(),
        },
      ];
    },
  };
});

vi.mock('@/components/global/form', async () => {
  const { h } = await import('vue');
  const make = (name: string, tag = 'input') => ({
    name,
    props: ['value'],
    emits: ['update:value'],
    setup:
      (props: any, { emit }: any) =>
      () =>
        h(tag, {
          class: name.toLowerCase(),
          onInput: (event: any) => emit('update:value', event.target.value),
          value: props.value ?? '',
        }),
  });
  return {
    FormAutoComplete: make('FormAutoComplete'),
    FormInput: make('FormInput'),
    FormInputPassword: make('FormInputPassword'),
    FormTextArea: make('FormTextArea', 'textarea'),
  };
});

vi.mock('@/components/model-select', async () => {
  const { h } = await import('vue');
  return {
    ModelSelect: {
      name: 'ModelSelect',
      props: [
        'keepUnavailable',
        'options',
        'placeholder',
        'purpose',
        'source',
        'value',
      ],
      emits: ['change'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h(
            'select',
            {
              class: 'model-select',
              onChange: (event: any) => emit('change', event.target.value),
            },
            (props.options ?? []).map((option: any) =>
              h('option', { value: option.value }, option.label),
            ),
          ),
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup:
      (_: unknown, { slots }: any) =>
      () => {
        const raw = slots.default?.() ?? [];
        return h('div', { class: name.toLowerCase() }, raw.flat());
      },
  });
  const Select = {
    name: 'Select',
    props: ['allowClear', 'options', 'placeholder', 'value'],
    emits: ['change', 'update:value'],
    setup:
      (props: any, { emit }: any) =>
      () =>
        h(
          'select',
          {
            class: 'select',
            onChange: (event: any) => {
              const value = event.target.value || undefined;
              emit('update:value', value);
              emit('change', value);
            },
          },
          (props.options ?? []).map((option: any) =>
            h('option', { value: option.value }, option.label),
          ),
        ),
  };
  return {
    Divider: passthrough('Divider'),
    Form: {
      name: 'Form',
      props: ['labelCol', 'model', 'rules'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          clearValidate: vi.fn(),
          resetFields: vi.fn(),
          validate: state.validate,
        });
        return () => h('form', slots.default?.());
      },
    },
    FormItem: passthrough('FormItem', ['label', 'name', 'tooltip']),
    InputNumber: {
      name: 'InputNumber',
      props: ['max', 'min', 'precision', 'placeholder', 'value'],
      emits: ['update:value'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h('input', {
            class: 'input-number',
            onInput: (event: any) =>
              emit(
                'update:value',
                event.target.value === '' ? null : Number(event.target.value),
              ),
            value: props.value ?? '',
          }),
    },
    RadioGroup: passthrough('RadioGroup', [
      'buttonStyle',
      'disabled',
      'options',
      'value',
    ]),
    Select,
  };
});

vi.mock('@antdv-next/icons', () => ({
  ThunderboltOutlined: { name: 'ThunderboltOutlined' },
}));

vi.mock('../ai-model-preset-panel.vue', () => ({
  default: {
    name: 'AiModelPresetPanel',
    props: [
      'hasExisting',
      'loadFailed',
      'loading',
      'modelType',
      'open',
      'presets',
    ],
    setup: () => () => h('div', { class: 'preset-panel' }),
  },
}));

function detail(): AiModel {
  return {
    id: '1761900000000000001',
    apiKeyMasked: 'sk-****abcd',
    baseUrl: 'https://api.example.com/v1',
    dailyCallLimit: 0,
    dailyTokenLimit: 0,
    displayName: '示例模型',
    fallbackChain: [],
    isDefault: 'N',
    modelKey: 'demo-key',
    modelName: 'demo-model',
    modelType: 'Chat',
    provider: 'openai',
    remark: '备注',
    status: '0',
    supportsTools: 'Y',
    supportsVision: 'N',
    timeoutSeconds: 30,
  } as AiModel;
}

async function open(getData: Record<string, unknown> = {}) {
  state.getData.mockReturnValue(getData);
  const wrapper = mount(AiModelDrawer);
  await state.drawerOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

beforeEach(() => {
  vi.clearAllMocks();
  state.confirm = null;
  state.validate.mockResolvedValue(true);
  (window as any).message = state.message;
  (window as any).modal = {
    confirm: (options: any) => {
      state.confirm = options;
      options.onOk?.();
    },
  };
  api.aiModelInfo.mockResolvedValue(detail());
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiModelPresets.mockResolvedValue([]);
  api.aiModelAdd.mockResolvedValue('1');
  api.aiModelUpdate.mockResolvedValue('1');
  api.aiModelTest.mockResolvedValue({ latencyMs: 10, ok: true });
});

describe('AI 模型抽屉', () => {
  it('新建打开加载候选且不回填详情', async () => {
    const wrapper = await open();
    expect(api.aiModelInfo).not.toHaveBeenCalled();
    expect(api.aiModelList).toHaveBeenCalled();
    expect(wrapper.find('.forminput').attributes('value')).toBe('');
  });

  it('编辑打开回填详情且密钥留空表示不修改', async () => {
    const wrapper = await open({ id: '1761900000000000001' });
    expect(api.aiModelInfo).toHaveBeenCalledWith('1761900000000000001');
    expect(wrapper.find('.forminput').attributes('value')).toBe('demo-key');
    expect(wrapper.find('.forminputpassword').attributes('value')).toBe('');
  });

  it('空态引导按 presetKey/presetType 自动套用首个模板', async () => {
    api.aiModelPresets.mockResolvedValue([
      {
        baseUrl: 'https://api.openai.com/v1',
        modelName: 'auto-name',
        modelType: 'Chat',
        provider: 'openai',
        sort: 1,
      },
    ] as never);
    const wrapper = await open({ presetKey: 'openai', presetType: 'Chat' });
    expect(wrapper.find('.forminput').attributes('value')).toBe('auto-name');
  });

  it('保存新增走 add 并触发 reload', async () => {
    const wrapper = await open();
    await state.drawerOptions.onConfirm();
    await flushPromises();
    expect(api.aiModelAdd).toHaveBeenCalledTimes(1);
    expect(api.aiModelUpdate).not.toHaveBeenCalled();
    expect(wrapper.emitted('reload')).toHaveLength(1);
    expect(state.close).toHaveBeenCalled();
  });

  it('保存更新走 update，公网缺密钥先二次确认', async () => {
    const wrapper = await open({ id: '1761900000000000001' });
    await state.drawerOptions.onConfirm();
    await flushPromises();
    expect(state.confirm).toBeTruthy();
    expect(api.aiModelUpdate).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('reload')).toHaveLength(1);
  });

  it('关闭后重置表单与初始化标记', async () => {
    const wrapper = await open({ id: '1761900000000000001' });
    await state.drawerOptions.onClosed();
    expect(wrapper.find('.forminput').attributes('value')).toBe('');
  });

  it('启用推理档位后清空并禁用温度与TopP', async () => {
    const wrapper = await open();
    const [timeoutSeconds, temperature, topP] = samplingInputs(wrapper);
    await temperature.setValue('0.7');
    await topP.setValue('0.9');
    expect(temperature.attributes('value')).toBe('0.7');

    await selectByOption(wrapper, 'extra_high').setValue('high');
    await flushPromises();

    expect(temperature.attributes('value')).toBe('');
    expect(topP.attributes('value')).toBe('');
    expect(temperature.attributes('disabled')).toBeDefined();
    expect(topP.attributes('disabled')).toBeDefined();
    // 超时不受推理护栏影响
    expect(timeoutSeconds.attributes('disabled')).toBeUndefined();
  });

  it('仅配置思考输出也按启用推理处理', async () => {
    const wrapper = await open();
    const [, temperature] = samplingInputs(wrapper);
    await temperature.setValue('0.5');

    await selectByOption(wrapper, 'full').setValue('summary');
    await flushPromises();

    expect(temperature.attributes('value')).toBe('');
    expect(temperature.attributes('disabled')).toBeDefined();
  });

  it('未启用推理时保留采样参数且不禁用', async () => {
    const wrapper = await open();
    const [, temperature] = samplingInputs(wrapper);
    await temperature.setValue('0.5');
    await flushPromises();

    expect(temperature.attributes('value')).toBe('0.5');
    expect(temperature.attributes('disabled')).toBeUndefined();
  });
});

/** 运行参数区的数字输入：超时、温度、TopP（模板内固定顺序） */
function samplingInputs(
  wrapper: VueWrapper,
): [DOMWrapper<Element>, DOMWrapper<Element>, DOMWrapper<Element>] {
  const inputs = [...wrapper.findAll('input.input-number')];
  const [timeoutSeconds, temperature, topP] = inputs;
  if (!timeoutSeconds || !temperature || !topP) {
    throw new Error(`运行参数区数字输入不足 3 个（实际 ${inputs.length}）`);
  }
  return [timeoutSeconds, temperature, topP];
}

/** 按选项值定位下拉（模板里多个 Select 共用同一 mock） */
function selectByOption(wrapper: VueWrapper, marker: string) {
  const target = [...wrapper.findAll('select.select')].find((item) =>
    item
      .findAll('option')
      .some((option) => option.attributes('value') === marker),
  );
  if (!target) {
    throw new Error(`未找到含选项 ${marker} 的下拉`);
  }
  return target;
}
