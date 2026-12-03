import { flushPromises, mount } from '@vue/test-utils';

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

vi.mock('@/components', async () => {
  const { createVbenModalStub } =
    await import('../../__tests__/vben-modal-stub');
  return { useVbenModal: createVbenModalStub(modals.instances) };
});

vi.mock('vue-router', () => ({
  useRoute: () => ({ params: { code: 'public-code' } }),
}));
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
  });
});
