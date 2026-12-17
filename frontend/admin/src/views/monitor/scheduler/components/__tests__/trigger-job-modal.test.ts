import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import TriggerJobModal from '../trigger-job-modal.vue';

const api = vi.hoisted(() => ({ triggerJob: vi.fn() }));

const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
}));

const state = vi.hoisted(() => ({
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    setState: vi.fn(),
  },
  modalOptions: null as any,
}));

vi.mock('@/api/monitor/job', () => ({ triggerJob: api.triggerJob }));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      state.modalApi,
    ];
  },
}));
vi.mock('@/components/global/form', async () => {
  const { h } = await import('vue');
  return {
    FormTextArea: {
      name: 'FormTextArea',
      props: ['value', 'rows', 'placeholder'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('textarea', {
            value: props.value,
            onInput: (event: Event) => {
              emit('update:value', (event.target as HTMLTextAreaElement).value);
            },
          });
      },
    },
  };
});
vi.mock('@mud/foundation', () => ({ FORM_LABEL_COL: {} }));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, extraProps: string[] = []) => ({
    name,
    props: extraProps,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Form: passthrough('AntForm', ['label-col', 'layout']),
    FormItem: passthrough('AntFormItem', ['label']),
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
    Tag: passthrough('AntTag'),
  };
});

const record = {
  group: 'mudadmin',
  jobParams: '{"default":true}',
  name: 'demo-a',
};

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  state.modalApi.getData.mockReturnValue({ record });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: message,
  });
});

async function openModal() {
  const wrapper = mount(TriggerJobModal);
  await state.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

function inputAt(wrapper: ReturnType<typeof mount>, index: number) {
  const input = wrapper.findAll('textarea')[index];
  if (!input) {
    throw new Error(`缺少第 ${index} 个参数输入框`);
  }
  return input;
}

describe('手动触发弹窗参数覆盖语义', () => {
  it('未开启覆盖时沿用执行器默认参数', async () => {
    await openModal();

    await state.modalOptions.onConfirm();

    expect(api.triggerJob).toHaveBeenCalledWith({
      jobParams: null,
      name: 'demo-a',
      wfContext: null,
    });
    expect(state.modalApi.close).toHaveBeenCalledOnce();
    expect(message.success).toHaveBeenCalledWith('已提交 demo-a 到调度队列');
  });

  it('开启覆盖后提交合法 JSON，留空字段显式传空串', async () => {
    const wrapper = await openModal();
    await wrapper.find('.ant-switch').trigger('click');

    await inputAt(wrapper, 0).setValue(' {"a":1} ');
    await inputAt(wrapper, 1).setValue('');

    await state.modalOptions.onConfirm();

    expect(api.triggerJob).toHaveBeenCalledWith({
      jobParams: '{"a":1}',
      name: 'demo-a',
      wfContext: '',
    });
    expect(state.modalApi.setState).toHaveBeenCalledWith({
      confirmLoading: true,
    });
    expect(state.modalApi.setState).toHaveBeenLastCalledWith({
      confirmLoading: false,
    });
  });

  it.each([
    ['任务参数', 0, '{"valid":1}'],
    ['流程上下文', 1, '{"valid":1}'],
  ])('%s 非法 JSON 时提示并阻断提交', async (label, index, validText) => {
    const wrapper = await openModal();
    await wrapper.find('.ant-switch').trigger('click');

    await inputAt(wrapper, 0).setValue(index === 0 ? '{bad' : validText);
    await inputAt(wrapper, 1).setValue(index === 1 ? '{bad' : validText);

    await state.modalOptions.onConfirm();

    expect(message.error).toHaveBeenCalledWith(`${label}不是合法的 JSON`);
    expect(api.triggerJob).not.toHaveBeenCalled();
    expect(state.modalApi.close).not.toHaveBeenCalled();
  });

  it('自定义任务按作业键触发并使用展示名提示', async () => {
    state.modalApi.getData.mockReturnValue({
      record: {
        displayName: '日志清理',
        group: 'custom',
        jobKey: 'custom-1761900000000000001',
        jobId: '1761900000000000001',
        jobParams: null,
        name: 'custom-1761900000000000001',
        source: 'custom',
      },
    });
    await openModal();

    await state.modalOptions.onConfirm();

    expect(api.triggerJob).toHaveBeenCalledWith({
      group: 'custom',
      jobKey: 'custom-1761900000000000001',
      jobParams: null,
      wfContext: null,
    });
    expect(message.success).toHaveBeenCalledWith('已提交 日志清理 到调度队列');
  });
});
