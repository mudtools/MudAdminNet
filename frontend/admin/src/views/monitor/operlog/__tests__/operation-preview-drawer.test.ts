import type { OperationLog } from '@/api/monitor/operlog/model';

import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import OperationPreviewDrawer from '../operation-preview-drawer.vue';

const state = vi.hoisted(() => ({
  data: null as null | { record: OperationLog },
  drawerOptions: null as any,
}));

vi.mock('@/components', () => ({
  useVbenDrawer: (options: any) => {
    state.drawerOptions = options;
    const drawerApi = {
      getData: () => state.data,
      open: vi.fn(),
      setData: vi.fn(),
    };
    return [
      {
        name: 'BasicDrawer',
        props: ['title', 'size', 'footer'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            slots.default?.(),
      },
      drawerApi,
    ];
  },
}));

vi.mock('@/utils/render', () => ({
  renderDict: (value: string, dictName: string) => `dict:${dictName}:${value}`,
  renderHttpMethodTag: (method: string) => `method:${method}`,
  renderJsonPreview: (json: any) => `json:${String(json)}`,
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
    Tag: {
      name: 'Tag',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('span', { class: 'tag' }, slots.default?.()),
    },
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          h('span', { 'data-tooltip': props.title }, slots.default?.()),
    },
  };
});

function record(partial: Partial<OperationLog> = {}): OperationLog {
  return {
    action: '重置密码',
    browser: 'Chrome 120',
    businessType: 2,
    clientKey: 'mud-app-2026',
    costTime: 120,
    deptName: '研发部',
    deviceType: 'app',
    errorMsg: '',
    jsonResult: '{"ok":true}',
    method: 'MudAdmin.System.UserService.ResetPasswordAsync',
    operId: '100',
    operIp: '10.0.0.8',
    operLocation: '上海市',
    operName: 'tester',
    operParam: '{"id":9}',
    operTime: '2026-01-02T03:04:05Z',
    operUrl: '/system/user/resetPwd',
    requestMethod: 'post',
    status: 0,
    targetId: '9',
    targetType: '用户',
    title: '用户管理',
    traceId: 'abcdef1234567890',
    ...partial,
  } as OperationLog;
}

async function mountWith(data: OperationLog) {
  state.data = { record: data };
  const wrapper = mount(OperationPreviewDrawer);
  state.drawerOptions.onOpenChange(true);
  await nextTick();
  return wrapper;
}

function itemText(wrapper: ReturnType<typeof mount>, label: string) {
  const item = wrapper
    .findAll('.desc-item')
    .find((node) => node.find('dt').text() === label);
  return item?.find('dd').text() ?? '';
}

beforeEach(() => {
  state.data = null;
  state.drawerOptions = null;
});

describe('操作日志详情抽屉', () => {
  it('按信息层级渲染三端、设备、浏览器、系统、操作人及复用纯函数结果', async () => {
    const wrapper = await mountWith(record());
    const text = wrapper.text();

    expect(wrapper.findComponent({ name: 'BasicDrawer' }).props('title')).toBe(
      '查看日志',
    );
    expect(wrapper.findComponent({ name: 'BasicDrawer' }).props('size')).toBe(
      600,
    );
    expect(text).toContain('用户管理 · 重置密码');
    expect(text).toContain('用户:9');
    expect(text).toContain('移动端（mud-app-2026）');
    expect(text.match(/mud-app-2026/g)).toHaveLength(1);
    expect(text).toContain('dict:sys_device_type:app');
    expect(text).toContain('dict:sys_oper_type:2');
    expect(text).toContain('Chrome 120');
    expect(text).toContain('研发部');
    expect(text).toContain('10.0.0.8');
    expect(text).toContain('上海市');
    expect(text).toContain('method:post');
    expect(text).toContain('/system/user/resetPwd');
    expect(text).toContain('json:{"id":9}');
    expect(text).toContain('json:{"ok":true}');
    expect(text).toContain('120 ms');
    expect(text).not.toContain('异常信息');
  });

  it('未知客户端回退原始标识且不重复拼接', async () => {
    const wrapper = await mountWith(record({ clientKey: 'custom-client' }));
    const source = itemText(wrapper, '来源终端');

    expect(source).toContain('custom-client');
    expect(source).not.toContain('custom-client（');
    expect(source.match(/custom-client/g)).toHaveLength(1);
  });

  it('失败记录展示具体异常信息并应用滚动与换行样式', async () => {
    const wrapper = await mountWith(
      record({ errorMsg: '密码错误\n请重试', status: 1 }),
    );
    const reason = wrapper.find('.whitespace-pre-wrap');

    expect(reason.exists()).toBe(true);
    expect(reason.text()).toContain('密码错误');
    expect(reason.classes()).toContain('break-all');
    expect(reason.classes()).toContain('max-h-[300px]');
    expect(reason.classes()).toContain('text-red-600');
  });

  it('失败但无 errorMsg 时展示兜底原因而不是空白', async () => {
    const wrapper = await mountWith(record({ errorMsg: '', status: 1 }));
    expect(itemText(wrapper, '异常信息')).toBe(
      '操作失败（服务端未返回具体原因）',
    );
  });

  it('耗时为空时显示占位符，方法名与参数容器支持长文本折行滚动', async () => {
    const wrapper = await mountWith(record({ costTime: undefined as any }));

    expect(itemText(wrapper, '操作耗时')).toBe('-');
    expect(wrapper.find('.break-all').exists()).toBe(true);
    const scrollContainers = wrapper.findAll('.max-h-\\[300px\\]');
    expect(scrollContainers.length).toBeGreaterThanOrEqual(2);
  });
});
