import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import UploadQueueModal from '../upload-queue-modal.vue';

const state = vi.hoisted(() => ({
  beforeUpload: null as any,
  error: vi.fn(),
  modalApi: null as any,
  modalOptions: null as any,
}));

vi.mock('@mud/ui/popup', async () => {
  const { h, ref } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      const isOpen = ref(false);
      const api = {
        close: () => {
          isOpen.value = false;
          options.onOpenChange?.(false);
        },
        open: () => {
          isOpen.value = true;
          options.onOpenChange?.(true);
        },
      };
      state.modalApi = api;
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(props: any, { slots }: any) {
          return () =>
            isOpen.value
              ? h('section', { class: 'modal' }, [
                  h('header', { class: 'modal-title' }, props.title),
                  slots.default?.(),
                  h('footer', { class: 'modal-footer' }, slots.footer?.()),
                ])
              : null;
        },
      };
      return [BasicModal, api];
    },
  };
});

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return { RedoOutlined: icon };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Button: {
      name: 'Button',
      props: ['disabled', 'icon', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'btn',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    message: { error: state.error },
    Progress: {
      name: 'Progress',
      props: ['percent', 'showInfo', 'size'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'progress',
            'data-percent': String(props.percent),
          });
      },
    },
    Tag: {
      name: 'Tag',
      props: ['color'],
      setup(_: unknown, { slots }: any) {
        return () => h('span', { class: 'tag' }, slots.default?.());
      },
    },
    Upload: {
      Dragger: {
        name: 'UploadDragger',
        props: [
          'accept',
          'beforeUpload',
          'disabled',
          'multiple',
          'showUploadList',
        ],
        setup(props: any, { slots }: any) {
          state.beforeUpload = props.beforeUpload;
          return () =>
            h(
              'div',
              {
                class: 'dragger',
                'data-accept': props.accept ?? '',
                'data-disabled': String(Boolean(props.disabled)),
              },
              slots.default?.(),
            );
        },
      },
    },
  };
});

function file(name: string, size = 3) {
  return new File(['x'.repeat(size)], name, { type: 'application/pdf' });
}

function waitTick() {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

async function settleSelection() {
  await waitTick();
  await flushPromises();
}

function mountShell(overrides: Record<string, unknown> = {}) {
  return mount(UploadQueueModal, {
    props: {
      draggerHint: '拖拽或点击上传',
      draggerTitle: '上传文档',
      open: true,
      processFiles: vi.fn(),
      tasks: [],
      title: '上传文档',
      validate: () => null,
      ...overrides,
    },
    slots: {
      alerts: '<div class="slot-alert">提示</div>',
      hint: '<div class="slot-hint">限制提示</div>',
      options: '<div class="slot-options">选项</div>',
    },
  });
}

function buttonByText(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === text);
}

beforeEach(() => {
  vi.clearAllMocks();
  state.beforeUpload = null;
  state.modalApi = null;
  state.modalOptions = null;
});

describe('公共上传弹窗壳', () => {
  it('使用系统标准弹窗并展示标题、提示、选项与空态，关闭时不渲染', async () => {
    const wrapper = mountShell({ accept: '.pdf' });
    await flushPromises();

    expect(state.modalOptions.showConfirmButton).toBe(false);
    expect(state.modalOptions.showCancelButton).toBe(false);
    expect(wrapper.find('.modal-title').text()).toBe('上传文档');
    expect(wrapper.find('.modal-footer').text()).toBe('关闭');
    expect(wrapper.find('.dragger').attributes('data-accept')).toBe('.pdf');
    expect(wrapper.find('.dragger').text()).toContain('拖拽或点击上传');
    expect(wrapper.find('.slot-alert').text()).toBe('提示');
    expect(wrapper.find('.slot-options').text()).toBe('选项');
    expect(wrapper.find('.slot-hint').text()).toBe('限制提示');
    expect(wrapper.text()).toContain('尚未选择文件');

    await wrapper.setProps({ open: false });
    expect(wrapper.find('.modal').exists()).toBe(false);
  });

  it('多选时把逐个 before-upload 合并成一次批次交给 processFiles', async () => {
    const processFiles = vi.fn();
    mountShell({ processFiles });
    await flushPromises();

    const first = file('a.pdf');
    const second = file('b.pdf');
    expect(state.beforeUpload(first)).toBe(false);
    expect(state.beforeUpload(second)).toBe(false);
    await settleSelection();

    expect(processFiles).toHaveBeenCalledTimes(1);
    expect(processFiles).toHaveBeenCalledWith([first, second]);
  });

  it('validate 返回错误文案时提示并拦截该文件', async () => {
    const processFiles = vi.fn();
    mountShell({
      processFiles,
      validate: (picked: File) =>
        picked.name.endsWith('.txt') ? '不支持该文件类型' : null,
    });
    await flushPromises();

    expect(state.beforeUpload(file('a.txt'))).toBe(false);
    await settleSelection();

    expect(state.error).toHaveBeenCalledWith('不支持该文件类型');
    expect(processFiles).not.toHaveBeenCalled();
  });

  it('禁用状态下 beforeUpload 直接拒绝', async () => {
    const processFiles = vi.fn();
    const wrapper = mountShell({ disabled: true, processFiles });
    await flushPromises();

    expect(wrapper.find('.dragger').attributes('data-disabled')).toBe('true');
    expect(state.beforeUpload(file('a.pdf'))).toBe(false);
    await settleSelection();
    expect(processFiles).not.toHaveBeenCalled();
  });

  it('任务列表展示汇总、状态、进度与失败原因，并支持重试、清除与关闭', async () => {
    const failed = {
      error: '格式错误',
      file: file('d.pdf'),
      id: 't4',
      name: 'd.pdf',
      payload: undefined,
      progress: 0,
      size: 3,
      status: 'failed',
    };
    const tasks = [
      {
        error: undefined,
        file: file('a.pdf'),
        id: 't1',
        name: 'a.pdf',
        payload: undefined,
        progress: 0,
        size: 3,
        status: 'queued',
      },
      {
        error: undefined,
        file: file('b.pdf'),
        id: 't2',
        name: 'b.pdf',
        payload: undefined,
        progress: 40,
        size: 3,
        status: 'uploading',
      },
      {
        error: undefined,
        file: file('c.pdf'),
        id: 't3',
        name: 'c.pdf',
        payload: undefined,
        progress: 100,
        size: 3,
        status: 'success',
      },
      failed,
    ];
    const wrapper = mountShell({ tasks });
    await flushPromises();

    expect(wrapper.text()).toContain('本次上传');
    expect(wrapper.text()).toContain('已处理 2 / 4');
    expect(wrapper.text()).toContain('成功 1 个');
    expect(wrapper.text()).toContain('失败 1 个');
    expect(wrapper.text()).toContain('排队中');
    expect(wrapper.text()).toContain('40%');
    expect(wrapper.text()).toContain('已完成');
    expect(wrapper.text()).toContain('格式错误');

    const list = wrapper.find('.overflow-y-auto');
    expect(list.exists()).toBe(true);
    expect(list.classes()).toContain('max-h-64');

    await buttonByText(wrapper, '重试')?.trigger('click');
    expect(wrapper.emitted('retry')?.[0]).toEqual([failed]);

    await buttonByText(wrapper, '清除记录')?.trigger('click');
    expect(wrapper.emitted('clear')).toHaveLength(1);

    await buttonByText(wrapper, '关闭')?.trigger('click');
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('无已完成任务时禁用清除记录按钮', async () => {
    const wrapper = mountShell({
      tasks: [
        {
          error: undefined,
          file: file('a.pdf'),
          id: 't1',
          name: 'a.pdf',
          payload: undefined,
          progress: 0,
          size: 3,
          status: 'queued',
        },
      ],
    });
    await flushPromises();

    expect(
      buttonByText(wrapper, '清除记录')?.attributes('disabled'),
    ).toBeDefined();
  });
});
