import type { LoginLog } from '@/api/monitor/logininfo/model';

import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import LoginInfoModal from '../login-info-modal.vue';

const state = vi.hoisted(() => ({
  data: null as LoginLog | null,
  modalOptions: null as any,
}));

vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    const modalApi = {
      getData: () => state.data,
      open: vi.fn(),
      setData: vi.fn(),
    };
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            slots.default?.(),
      },
      modalApi,
    ];
  },
}));

vi.mock('@/utils/render', () => ({
  renderBrowserIcon: (value: string) => `browser-icon:${value}`,
  renderDict: (value: string, dictName: string) => `dict:${dictName}:${value}`,
  renderOsIcon: (value: string) => `os-icon:${value}`,
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Descriptions: {
      name: 'Descriptions',
      props: ['items'],
      setup(props: any) {
        return () =>
          h(
            'dl',
            (props.items ?? []).map((item: any) =>
              h('div', { class: 'desc-item' }, [
                h('dt', item.label),
                h('dd', item.content),
              ]),
            ),
          );
      },
    },
  };
});

function record(partial: Partial<LoginLog>): LoginLog {
  return {
    browser: 'Chrome',
    clientKey: 'mud-biz-2026',
    deviceType: 'app',
    infoId: '1',
    ipaddr: '10.0.0.8',
    loginLocation: '上海市',
    loginTime: '2026-01-02T03:04:05Z',
    msg: '登录成功',
    os: 'Windows 10 or Windows Server 2016',
    status: '0',
    userName: 'tester',
    ...partial,
  };
}

async function mountWith(data: LoginLog) {
  state.data = data;
  const wrapper = mount(LoginInfoModal);
  state.modalOptions.onOpenChange(true);
  await nextTick();
  return wrapper;
}

beforeEach(() => {
  state.data = null;
  state.modalOptions = null;
});

describe('登录日志详情弹窗', () => {
  it('展示完整 OS、平台友好名与原始标识及设备类型', async () => {
    const wrapper = await mountWith(record({}));
    const text = wrapper.text();

    expect(text).toContain('Windows 10 or Windows Server 2016');
    expect(text).toContain('业务工作台（mud-biz-2026）');
    expect(text).toContain('dict:sys_device_type:app');
    expect(text).toContain('tester');
    expect(text).toContain('上海市');
  });

  it('未知客户端回退原始标识且不重复拼接', async () => {
    const wrapper = await mountWith(record({ clientKey: 'custom-client' }));

    expect(wrapper.text()).toContain('custom-client');
    expect(wrapper.text()).not.toContain('custom-client（');
  });

  it('成功状态不标红，失败状态标红', async () => {
    const success = await mountWith(record({ status: '0' }));
    expect(success.find('.text-red-500').exists()).toBe(false);

    const failed = await mountWith(record({ status: '1', msg: '密码错误' }));
    expect(failed.find('.text-red-500').exists()).toBe(true);
    expect(failed.text()).toContain('密码错误');
  });
});
