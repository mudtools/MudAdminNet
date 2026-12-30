import { flushPromises, mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import PublicSharePage from '../index.vue';

const api = vi.hoisted(() => ({
  documentPublicShareContent: vi.fn(),
  documentPublicShareResolve: vi.fn(),
  downloadFileFromBlob: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  instances:
    [] as import('../../__tests__/vben-modal-stub').VbenModalInstanceStub[],
}));

const routeState = vi.hoisted(() => ({
  params: null as null | { code: string },
}));

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../__tests__/vben-modal-stub');
  return { useVbenModal: createVbenModalStub(modals.instances) };
});

vi.mock('vue-router', async () => {
  const { reactive } = await import('vue');
  routeState.params = reactive({ code: 'public-code' });
  return {
    useRoute: () => ({ params: routeState.params }),
  };
});
vi.mock('@/api/document', () => ({
  documentPublicShareContent: api.documentPublicShareContent,
  documentPublicShareResolve: api.documentPublicShareResolve,
}));
vi.mock('@/utils/download', () => ({
  downloadFileFromBlob: api.downloadFileFromBlob,
}));
vi.mock('@/components/office-preview/index.vue', () => ({
  default: { name: 'OfficePreview', template: '<div />' },
}));
vi.mock('@mud/foundation', () => ({
  formatDateTime: (value: string) => value,
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Alert: {
      props: ['message'],
      setup: (props: { message: string }) => () => h('div', props.message),
    },
    Button: {
      props: ['htmlType', 'loading'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.loading,
              onClick: (event: Event) => {
                if (props.htmlType !== 'submit') {
                  emit('click', event);
                }
              },
              type: props.htmlType || 'button',
            },
            slots.default?.(),
          );
      },
    },
    Card: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('section', slots.default?.()),
    },
    Input: {
      props: ['value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
            value: props.value,
          });
      },
    },
    message: { error: vi.fn() },
    Spin: {
      props: ['spinning'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
  };
});

const passwordOnly = {
  contentType: '',
  expireTime: '2026-12-31T00:00:00Z',
  fileName: '',
  fileSize: '0',
  fileSuffix: '',
  requiresPassword: true,
};

const metadata = {
  contentType: 'application/pdf',
  expireTime: '2026-12-31T00:00:00Z',
  fileName: '项目说明书.pdf',
  fileSize: '2048',
  fileSuffix: 'pdf',
  requiresPassword: true,
};

beforeEach(() => {
  vi.clearAllMocks();
  modals.instances.length = 0;
  if (routeState.params) {
    routeState.params.code = 'public-code';
  }
  api.documentPublicShareResolve.mockResolvedValue(passwordOnly);
  api.documentPublicShareContent.mockResolvedValue(new Blob(['pdf']));
});

describe('公共分享页密码与内容 POST', () => {
  it('首屏只探测是否需要提取码，不把空提取码当作错误', async () => {
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    expect(api.documentPublicShareResolve).toHaveBeenCalledWith({
      code: 'public-code',
      password: null,
    });
    expect(wrapper.find('form').exists()).toBe(true);
    expect(wrapper.find('input').attributes('type')).toBe('password');
    expect(wrapper.text()).toContain('该分享已设置提取码');
    expect(wrapper.text()).not.toContain('提取码错误');
    wrapper.unmount();
  });

  it('提取码通过 POST Body 提交，成功后内容也通过 POST 获取 Blob', async () => {
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    await wrapper.find('input').setValue('123456');
    api.documentPublicShareResolve.mockResolvedValueOnce(metadata);
    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(api.documentPublicShareResolve).toHaveBeenLastCalledWith({
      code: 'public-code',
      password: '123456',
    });
    expect(wrapper.text()).toContain('项目说明书');

    await wrapper
      .findAll('button')
      .find((button) => button.text() === '下载文件')
      ?.trigger('click');
    await flushPromises();

    expect(api.documentPublicShareContent).toHaveBeenCalledWith({
      code: 'public-code',
      download: true,
      password: '123456',
    });
    expect(api.downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: '项目说明书.pdf',
      source: expect.any(Blob),
    });
    wrapper.unmount();
  });

  it('错误提取码显示错误并保留密码表单', async () => {
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    api.documentPublicShareResolve.mockRejectedValueOnce(
      new Error('提取码错误'),
    );
    await wrapper.find('input').setValue('bad-code');
    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(wrapper.text()).toContain('提取码错误');
    expect(wrapper.find('form').exists()).toBe(true);
    wrapper.unmount();
  });

  it('无需提取码的分享直接展示元数据', async () => {
    api.documentPublicShareResolve.mockResolvedValue({
      ...metadata,
      requiresPassword: false,
    });
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    expect(wrapper.find('form').exists()).toBe(false);
    expect(wrapper.text()).toContain('项目说明书');
    wrapper.unmount();
  });

  it('在线预览携带分享码与提取码打开预览弹窗', async () => {
    api.documentPublicShareResolve.mockResolvedValue({
      ...metadata,
      requiresPassword: false,
    });
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    await wrapper
      .findAll('button')
      .find((button) => button.text() === '在线预览')
      ?.trigger('click');
    await flushPromises();

    const [instance] = modals.instances;
    expect(instance?.api.setData).toHaveBeenCalledWith({
      code: 'public-code',
      password: '',
      share: expect.objectContaining({ fileName: '项目说明书.pdf' }),
    });
    expect(instance?.api.open).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });

  it('切换分享码时只采纳最后一次解析结果', async () => {
    const wrapper = mount(PublicSharePage);
    await flushPromises();

    // 首屏探测已完成，再为两次切换分别准备慢/快响应
    const slow = deferred<typeof metadata & { requiresPassword: boolean }>();
    api.documentPublicShareResolve
      .mockReturnValueOnce(slow.promise)
      .mockResolvedValueOnce({
        ...metadata,
        fileName: '新分享.pdf',
        requiresPassword: false,
      });

    if (routeState.params) {
      routeState.params.code = 'old-code';
    }
    await nextTick();
    if (routeState.params) {
      routeState.params.code = 'new-code';
    }
    await nextTick();
    await flushPromises();

    expect(wrapper.text()).toContain('新分享.pdf');

    // 较早的旧码响应返回后不得覆盖新码页面
    slow.resolve({
      ...metadata,
      fileName: '旧分享.pdf',
      requiresPassword: false,
    });
    await flushPromises();

    expect(wrapper.text()).toContain('新分享.pdf');
    wrapper.unmount();
  });
});
