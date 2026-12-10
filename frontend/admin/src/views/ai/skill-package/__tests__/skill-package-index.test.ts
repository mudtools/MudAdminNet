import type { AiSkillPackage } from '@/api/ai/skill-package/model';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SkillPackagePage from '../index.vue';

const api = vi.hoisted(() => ({
  aiSkillPackageInfo: vi.fn(),
  aiSkillPackageList: vi.fn(),
  aiSkillPackageRemove: vi.fn(),
  aiSkillPackageSetStatus: vi.fn(),
  aiSkillPackageUpload: vi.fn(),
}));

/** 搜索表单当前值与上传文件体积：用例内修改后触发对应交互 */
const state = vi.hoisted(() => ({
  fileSize: 10,
  keyword: '',
  status: '' as string,
}));

vi.mock('@/api/ai/skill-package', () => api);

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: (_ref: unknown, values: unknown) => values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn(), reset: vi.fn() }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
  };
});

vi.mock('../skill-package-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillPackageSearch',
      emits: ['reset', 'submit'],
      setup(_: unknown, { emit, expose, slots }: any) {
        expose({
          getValues: () => ({
            keyword: state.keyword,
            status: state.status,
          }),
          resetFields: () => undefined,
        });
        return () =>
          h('div', { class: 'search-form' }, [
            slots.toolbar?.(),
            h(
              'button',
              {
                class: 'search-submit',
                onClick: () =>
                  emit('submit', {
                    keyword: state.keyword,
                    status: state.status,
                  }),
              },
              '搜索',
            ),
          ]);
      },
    }),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    });
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'loading', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          );
      },
    }),
    Card: defineComponent({
      name: 'AntCard',
      props: ['size', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'card' }, slots.default?.()),
    }),
    Modal: passthrough('AntModal'),
    Popconfirm: passthrough('AntPopconfirm', ['placement', 'title']),
    Segmented: defineComponent({
      name: 'AntSegmented',
      props: ['options', 'value'],
      emits: ['change', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-mode': option.value,
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', option.value);
                  },
                },
                option.label,
              ),
            ),
          );
      },
    }),
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin', ['delay', 'size', 'spinning', 'styles']),
    Tag: defineComponent({
      name: 'AntTag',
      props: ['color'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'tag', 'data-color': props.color },
            slots.default?.(),
          );
      },
    }),
    Upload: defineComponent({
      name: 'AntUpload',
      props: ['accept', 'beforeUpload', 'showUploadList'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'upload-trigger',
              onClick: () =>
                props.beforeUpload?.(
                  new File(
                    [new Uint8Array(Math.max(0, state.fileSize))],
                    'skill.zip',
                  ),
                ),
            },
            slots.default?.(),
          );
      },
    }),
  };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => null,
  },
}));

const row: AiSkillPackage = {
  createTime: '2026-01-01 00:00:00',
  description: '报表技能包',
  id: '7001',
  name: '报表助手技能',
  resources: ['SKILL.md', 'templates/report.md'],
  status: '0',
  updateTime: '2026-01-02 00:00:00',
  version: 3,
};

function mountPage() {
  return mount(SkillPackagePage, {
    global: {
      directives: { access: {} },
      stubs: {
        'action-button': {
          props: ['danger', 'disabled'],
          setup(
            props: { danger?: boolean; disabled?: boolean },
            { slots }: any,
          ) {
            return () =>
              h(
                'button',
                { class: 'action-button', disabled: props.disabled },
                slots.default?.(),
              );
          },
        },
      },
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  state.fileSize = 10;
  state.keyword = '';
  state.status = '';
  api.aiSkillPackageList.mockResolvedValue([row]);
  api.aiSkillPackageInfo.mockResolvedValue(row);
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: vi.fn(), error: vi.fn() },
  });
});

describe('AI 技能包列表', () => {
  it('默认卡片视图加载清单并渲染状态与资源数', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('报表助手技能');
    expect(wrapper.text()).toContain('已启用');
    // 批量启停依赖表格勾选，卡片视图不出现
    expect(wrapper.text()).not.toContain('批量启用');
  });

  it('切换到表格视图后渲染表格与批量入口（未选中时禁用）', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('[data-mode="table"]').trigger('click');
    await flushPromises();

    expect(wrapper.find('.grid-toolbar').exists()).toBe(true);
    expect(wrapper.text()).toContain('批量启用');
    expect(
      wrapper
        .findAll('button')
        .find((node) => node.text() === '批量启用')
        ?.attributes('disabled'),
    ).toBeDefined();
  });

  it('关键字筛选按名称查询（卡片与表格共用同一条件）', async () => {
    const wrapper = mountPage();
    await flushPromises();

    state.keyword = 'report';
    await wrapper.find('.search-submit').trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageList).toHaveBeenLastCalledWith(
      expect.objectContaining({ name: 'report' }),
    );
  });

  it('卡片操作区启停后按目标状态调用并刷新清单', async () => {
    api.aiSkillPackageSetStatus.mockResolvedValue(undefined);
    const wrapper = mountPage();
    await flushPromises();

    const toggle = wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '禁用');
    expect(toggle).toBeDefined();
    await toggle?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageSetStatus).toHaveBeenCalledWith({
      ids: ['7001'],
      status: '1',
    });
    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(2);
  });

  it('卡片详情打开时拉取完整资源清单', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const detail = wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情');
    expect(detail).toBeDefined();
    await detail?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageInfo).toHaveBeenCalledWith('7001');
  });

  it('上传前做体积预检：空文件与超限给出可读错误', async () => {
    const wrapper = mountPage();
    await flushPromises();

    state.fileSize = 0;
    await wrapper.find('.upload-trigger').trigger('click');
    expect(window.message.error).toHaveBeenCalledWith('技能包文件不能为空');
    expect(api.aiSkillPackageUpload).not.toHaveBeenCalled();

    state.fileSize = 3 * 1024 * 1024;
    await wrapper.find('.upload-trigger').trigger('click');
    expect(window.message.error).toHaveBeenCalledWith('技能包大小不能超过 2MB');
    expect(api.aiSkillPackageUpload).not.toHaveBeenCalled();
  });
});
