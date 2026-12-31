import { flushPromises, mount } from '@vue/test-utils';

import { Button, Input, Select, TextArea } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import AutoTaskFormModal from '../auto-task-form-modal.vue';

const api = vi.hoisted(() => ({
  create: vi.fn(),
  options: vi.fn(),
  preview: vi.fn(),
  update: vi.fn(),
}));

const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

const state = vi.hoisted(() => ({
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    open: vi.fn(),
    setData: vi.fn(),
    setState: vi.fn(),
  },
  modalOptions: null as any,
}));

vi.mock('@/api/ai/auto-task', () => ({
  aiAutoTaskCreate: api.create,
  aiAutoTaskOptions: api.options,
  aiAutoTaskPreview: api.preview,
  aiAutoTaskUpdate: api.update,
}));

vi.mock('../auto-task-recipient-field.vue', () => ({
  default: {
    emits: ['labelsChange', 'update:modelValue'],
    name: 'AutoTaskRecipientField',
    props: ['modelValue', 'currentUser'],
    template: '<div class="recipient-field" />',
  },
}));

vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: {},
  formatDateTime: (value?: string) => value ?? '',
}));

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'loading'],
        setup(props: any, { slots }: any) {
          return () =>
            h('div', { class: 'basic-modal' }, [
              h('div', { class: 'modal-title' }, props.title),
              slots.default?.(),
              h('div', { class: 'modal-footer' }, slots.footer?.()),
            ]);
        },
      };
      return [BasicModal, state.modalApi];
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: any, { slots }: any) {
      return () => h('div', null, slots.default?.());
    },
  });
  return {
    Alert: {
      name: 'AntAlert',
      props: ['type', 'message', 'showIcon'],
      setup(props: any) {
        return () => h('div', { class: 'ant-alert' }, props.message);
      },
    },
    Button: {
      name: 'AntButton',
      props: ['disabled', 'loading', 'type', 'size', 'danger', 'icon'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled,
              onClick: () => {
                if (!props.disabled) {
                  emit('click');
                }
              },
            },
            slots.default?.(),
          );
      },
    },
    Collapse: passthrough('AntCollapse', ['ghost', 'size', 'activeKey']),
    CollapsePanel: passthrough('AntCollapsePanel', ['header']),
    Form: passthrough('AntForm', ['model', 'labelCol', 'layout']),
    FormItem: {
      name: 'AntFormItem',
      props: ['label', 'help', 'validateStatus', 'required', 'extra'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'ant-form-item' }, [
            h('div', { class: 'form-item-label' }, props.label),
            slots.default?.(),
            props.help
              ? h('div', { class: 'form-item-help' }, props.help)
              : null,
          ]);
      },
    },
    Input: {
      name: 'AntInput',
      props: ['value', 'placeholder', 'maxlength', 'allowClear', 'disabled'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) => {
              emit('update:value', (event.target as HTMLInputElement).value);
            },
            placeholder: props.placeholder,
            value: props.value ?? '',
          });
      },
    },
    InputNumber: {
      name: 'AntInputNumber',
      props: ['value', 'min', 'max', 'precision', 'placeholder'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) => {
              const raw = (event.target as HTMLInputElement).value;
              emit('update:value', raw === '' ? null : Number(raw));
            },
            placeholder: props.placeholder,
            type: 'number',
            value: props.value ?? '',
          });
      },
    },
    message,
    Select: {
      name: 'AntSelect',
      props: [
        'value',
        'options',
        'placeholder',
        'mode',
        'showSearch',
        'allowClear',
        'disabled',
        'loading',
        'optionFilterProp',
        'notFoundContent',
        'filterOption',
      ],
      emits: ['update:value', 'change', 'search'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'ant-select' }, [
            h('span', { class: 'select-value' }, JSON.stringify(props.value)),
            slots.default?.(),
          ]);
      },
    },
    Switch: {
      name: 'AntSwitch',
      props: ['checked'],
      emits: ['update:checked'],
      setup(props: any, { emit }: any) {
        return () =>
          h('button', {
            class: 'ant-switch',
            onClick: () => emit('update:checked', !props.checked),
          });
      },
    },
    TextArea: {
      name: 'AntTextArea',
      props: ['value', 'placeholder', 'maxlength', 'rows', 'allowClear'],
      emits: ['update:value', 'change'],
      setup(props: any, { emit }: any) {
        return () =>
          h('textarea', {
            onInput: (event: Event) => {
              emit('update:value', (event.target as HTMLTextAreaElement).value);
            },
            placeholder: props.placeholder,
            value: props.value ?? '',
          });
      },
    },
  };
});

const optionsFixture = {
  agents: [
    { description: '', id: '1001', name: '巡检助手' },
    { description: '', id: '1002', name: '日报助手' },
  ],
  automationEnabled: true,
  currentUser: { id: '9001', name: '张三' },
  limits: {
    descriptionMaxChars: 200,
    jobNameMaxChars: 64,
    maxRecipientUserIds: 50,
    maxTurnsDefault: 10,
    maxTurnsMax: 50,
    maxTurnsMin: 1,
    maxWriteToolWhitelist: 10,
    taskPromptMaxChars: 2000,
    timeoutSecondsDefault: 600,
    timeoutSecondsMax: 3600,
    timeoutSecondsMin: 10,
  },
  writeTools: [
    {
      description: '创建通知',
      displayName: '发送通知',
      name: 'notify',
      toolKey: 'notify.send',
    },
  ],
};

const recordFixture = {
  agentAvailable: true,
  agentId: '1001',
  agentName: '巡检助手',
  budgetTokens: 0,
  cronExpression: '0 30 8 ? * TUE',
  jobId: '5001',
  jobName: '每日告警日报',
  lastRun: null,
  manageable: true,
  maxTurns: 8,
  ownerUserId: '9001',
  paused: false,
  recipientUserIds: ['9001', '9002'],
  retryOnFailure: true,
  runIdentity: 'creator',
  schedule: { kind: 'weekly', time: '08:30', weekDay: 2 },
  scheduled: true,
  syncState: 'synced',
  taskPrompt: '汇总昨日新增告警',
  timeoutSeconds: 300,
  triggerType: 'cron',
  writeToolWhitelist: [],
};

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  api.options.mockResolvedValue(optionsFixture);
  api.preview.mockResolvedValue({
    cronExpression: '0 30 8 ? * TUE',
    nextFireTimes: ['2026-01-06 08:30:00'],
    triggerType: 'cron',
    valid: true,
  });
  api.create.mockResolvedValue('6001');
  api.update.mockResolvedValue(true);
  state.modalApi.close.mockResolvedValue(undefined);
});

async function openModal(data: any = { record: null }) {
  state.modalApi.getData.mockReturnValue(data);
  const wrapper = mount(AutoTaskFormModal);
  await state.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  const button = wrapper
    .findAllComponents(Button)
    .find((item) => item.text().includes(text));
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button;
}

async function fillRequired(wrapper: ReturnType<typeof mount>) {
  const jobNameInput =
    wrapper
      .findAllComponents(Input)
      .find((item) => item.props('placeholder') === '例如：每日告警日报') ??
    wrapper.findAllComponents(Input)[0];
  if (!jobNameInput) {
    throw new Error('未找到任务名称输入框');
  }
  jobNameInput.vm.$emit('update:value', '每日告警日报');
  const promptInput = wrapper
    .findAllComponents(TextArea)
    .find(
      (item) =>
        item.props('placeholder') ===
        '用一句话说明它要完成的事情，例如：汇总昨日新增告警并生成日报',
    );
  if (!promptInput) {
    throw new Error('未找到指令输入框');
  }
  promptInput.vm.$emit('update:value', '汇总昨日新增告警并生成日报');
  const agentSelect = wrapper.findAllComponents(Select)[0];
  if (!agentSelect) {
    throw new Error('未找到智能体选择框');
  }
  agentSelect.vm.$emit('update:value', '1001');
  await flushPromises();
}

describe('AI 自动任务表单弹窗', () => {
  it('编辑模式回填并保存调用 update，ID 字段保持字符串', async () => {
    const wrapper = await openModal({ record: recordFixture });

    expect(wrapper.find('.modal-title').text()).toBe('编辑自动任务');
    expect(wrapper.text()).toContain('巡检助手');
    expect(api.preview).toHaveBeenCalledWith({
      kind: 'weekly',
      time: '08:30',
      weekDay: 2,
    });

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.update).toHaveBeenCalledTimes(1);
    expect(api.create).not.toHaveBeenCalled();
    const [jobId, payload] = api.update.mock.calls[0] ?? [];
    expect(jobId).toBe('5001');
    expect(payload).toMatchObject({
      agentId: '1001',
      jobName: '每日告警日报',
      maxTurns: 8,
      paused: false,
      recipientUserIds: ['9001', '9002'],
      retryOnFailure: true,
      runIdentity: 'creator',
      schedule: { kind: 'weekly', time: '08:30', weekDay: 2 },
      taskPrompt: '汇总昨日新增告警',
      timeoutSeconds: 300,
    });
    expect(typeof payload.agentId).toBe('string');
    expect(
      payload.recipientUserIds.every((id: string) => typeof id === 'string'),
    ).toBe(true);
    expect(message.success).toHaveBeenCalledWith('自动任务已更新');
    expect(state.modalApi.close).toHaveBeenCalled();
    expect(wrapper.emitted('reload')).toBeTruthy();
  });

  it('新建未填必填项提交被本地校验拦截', async () => {
    const wrapper = await openModal();

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.create).not.toHaveBeenCalled();
    expect(api.update).not.toHaveBeenCalled();
    expect(state.modalApi.close).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('请填写任务名称');
    expect(wrapper.text()).toContain('请选择一个智能体');
    expect(wrapper.text()).toContain('请描述要它完成的动作');
  });

  it('新建填写必填项后保存并启用，默认推送给当前用户', async () => {
    const wrapper = await openModal();
    await fillRequired(wrapper);

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.create).toHaveBeenCalledTimes(1);
    expect(api.create.mock.calls[0]?.[0]).toMatchObject({
      agentId: '1001',
      jobName: '每日告警日报',
      paused: false,
      recipientUserIds: ['9001'],
      runIdentity: 'creator',
      schedule: { kind: 'daily', time: '09:00' },
      taskPrompt: '汇总昨日新增告警并生成日报',
      writeToolWhitelist: [],
    });
    expect(message.success).toHaveBeenCalledWith('自动任务已创建');
    expect(state.modalApi.close).toHaveBeenCalled();
    expect(wrapper.emitted('reload')).toBeTruthy();
  });

  it('总开关关闭时禁用保存并启用，草稿仍可保存', async () => {
    api.options.mockResolvedValue({
      ...optionsFixture,
      automationEnabled: false,
    });
    const wrapper = await openModal();
    await fillRequired(wrapper);

    const enableButton = findButton(wrapper, '保存并启用');
    expect(enableButton.attributes('disabled')).toBeDefined();
    await enableButton.trigger('click');
    await flushPromises();
    expect(api.create).not.toHaveBeenCalled();

    await findButton(wrapper, '仅保存草稿').trigger('click');
    await flushPromises();
    expect(api.create).toHaveBeenCalledTimes(1);
    expect(api.create.mock.calls[0]?.[0]).toMatchObject({ paused: true });
  });

  it('后端重名错误映射到任务名称字段', async () => {
    api.create.mockRejectedValue(new Error('任务名称已存在：每日告警日报'));
    const wrapper = await openModal();
    await fillRequired(wrapper);

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.create).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('任务名称已存在，请换一个名称');
    expect(state.modalApi.close).not.toHaveBeenCalled();
  });

  it('指令超长提交被本地校验拦截并提示上限', async () => {
    api.options.mockResolvedValue({
      ...optionsFixture,
      limits: { ...optionsFixture.limits, taskPromptMaxChars: 5 },
    });
    const wrapper = await openModal();
    await fillRequired(wrapper);

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.create).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('指令最多 5 字');
  });

  it('编辑原智能体不可用时提示重选并拦截提交', async () => {
    const wrapper = await openModal({
      record: {
        ...recordFixture,
        agentAvailable: false,
        agentId: '9999',
        agentName: '已下线助手',
      },
    });

    expect(wrapper.text()).toContain('原智能体已不可用，请重新选择');

    await findButton(wrapper, '保存并启用').trigger('click');
    await flushPromises();

    expect(api.update).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('智能体不存在或不可用，请重新选择');
  });

  it('表单配置加载失败时拦截提交并提示', async () => {
    api.options.mockRejectedValue(new Error('network'));
    const wrapper = await openModal();

    expect(wrapper.text()).toContain('表单配置加载失败');
    await findButton(wrapper, '仅保存草稿').trigger('click');
    await flushPromises();

    expect(api.create).not.toHaveBeenCalled();
    expect(message.error).toHaveBeenCalledWith(
      '表单配置尚未加载完成，请稍后重试',
    );
  });
});
