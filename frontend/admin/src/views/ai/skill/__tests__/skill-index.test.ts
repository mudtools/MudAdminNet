import type { AiSkill } from '@/api/ai/skill/model';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SkillIndex from '../index.vue';

const api = vi.hoisted(() => ({
  aiSkillInfo: vi.fn(),
  aiSkillList: vi.fn(),
  aiSkillRemove: vi.fn(),
  aiSkillSetStatus: vi.fn(),
}));

const search = vi.hoisted(() => ({
  values: {} as Record<string, any>,
}));

const childStubs = vi.hoisted(() => ({
  drawerReload: vi.fn(),
}));

const confirm = vi.hoisted(() => vi.fn());
const modalConfirm = vi.hoisted(() => vi.fn());
const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/api/ai/skill', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      name: 'PageStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
  };
});

function need<T>(value: T | undefined, label: string): T {
  if (value === undefined) {
    throw new Error(`缺少预期的测试数据：${label}`);
  }
  return value;
}

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: async (_ref: unknown, raw?: unknown) => {
    if (raw && typeof raw === 'object' && !(raw instanceof Event)) {
      return { ...(raw as Record<string, any>) };
    }
    return { ...search.values };
  },
  useTableQuery: (
    searchFormRef: any,
    tableRef: any,
    onCompleted?: () => void,
  ) => ({
    query: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('query', {
        ...formValues,
        ...params,
      });
      onCompleted?.();
    },
    reload: async (params: Record<string, any> = {}) => {
      const formValues = (await searchFormRef.value?.getValues?.()) ?? {};
      await tableRef.value?.commitProxy('reload', {
        ...formValues,
        ...params,
      });
      onCompleted?.();
    },
    reset: vi.fn(),
  }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('../skill-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillSearchForm',
      emits: ['reset', 'submit'],
      setup(_: unknown, { expose, slots }: any) {
        expose({
          getValues: () => search.values,
          resetFields: () => {
            search.values = {};
          },
        });
        return () => h('div', { class: 'search-form' }, slots.toolbar?.());
      },
    }),
  };
});

vi.mock('../skill-upload-modal.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillUploadModal',
      props: ['open'],
      emits: ['update:open', 'uploaded'],
      setup(props: any) {
        return () => (props.open ? h('div', { class: 'upload-stub' }) : null);
      },
    }),
  };
});

vi.mock('../skill-edit-modal.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillEditModal',
      props: ['open', 'skill'],
      emits: ['update:open', 'saved'],
      setup(props: any) {
        return () =>
          props.open
            ? h('div', { class: 'edit-stub' }, props.skill?.name)
            : null;
      },
    }),
  };
});

vi.mock('../skill-detail-drawer.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillDetailDrawer',
      props: ['open', 'skillId'],
      emits: ['changed', 'edit', 'update:open'],
      setup(props: any, { expose }: any) {
        expose({ reload: childStubs.drawerReload });
        return () =>
          props.open
            ? h('div', { class: 'drawer-stub' }, String(props.skillId))
            : null;
      },
    }),
  };
});

vi.mock('@antdv-next/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const icon = (name: string) =>
    defineComponent({
      name,
      setup: () => () => h('span', { class: 'icon', 'data-icon': name }),
    });
  return {
    AppstoreOutlined: icon('AppstoreOutlined'),
    BarsOutlined: icon('BarsOutlined'),
    DeleteOutlined: icon('DeleteOutlined'),
    LeftOutlined: icon('LeftOutlined'),
    PlusOutlined: icon('PlusOutlined'),
    RightOutlined: icon('RightOutlined'),
    UploadOutlined: icon('UploadOutlined'),
  };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    });
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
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
          h('div', { class: 'card-stub' }, slots.default?.()),
    }),
    Dropdown: defineComponent({
      name: 'AntDropdown',
      props: ['menu', 'trigger'],
      setup(props: any) {
        return () =>
          h(
            'div',
            { class: 'dropdown' },
            ((props.menu?.items ?? []) as any[]).map((item: any) =>
              h(
                'button',
                {
                  'data-menu-key': item.key,
                  disabled: item.disabled,
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          );
      },
    }),
    Empty: passthrough('AntEmpty', ['description']),
    Modal: { confirm: modalConfirm },
    Pagination: passthrough('AntPagination', [
      'current',
      'pageSize',
      'pageSizeOptions',
      'showTotal',
      'total',
    ]),
    Popover: passthrough('AntPopover', ['trigger']),
    Skeleton: passthrough('AntSkeleton', ['active', 'paragraph']),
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
                  'data-scope': option.value,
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
    Space: defineComponent({
      name: 'AntSpace',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'space' }, slots.default?.()),
    }),
    Spin: defineComponent({
      name: 'AntSpin',
      props: ['delay', 'size', 'spinning', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'spin' }, slots.default?.()),
    }),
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
  };
});

const ActionButton = {
  name: 'ActionButton',
  props: ['danger', 'disabled', 'loading'],
  emits: ['click'],
  setup(props: any, { emit, slots }: any) {
    return () =>
      h(
        'button',
        {
          disabled: props.disabled,
          onClick: () => emit('click'),
        },
        slots.default?.(),
      );
  },
};

const enabledSkill: AiSkill = {
  activeReferenceCount: 1,
  createTime: '2026-01-01 09:00:00',
  description: '生成周报的技能',
  id: '501',
  latestVersionId: '702',
  latestVersionNo: 2,
  name: 'report-helper',
  remark: null,
  resourceCount: 2,
  sha256: 'abcdef0123456789abcdef',
  sizeBytes: 2048,
  status: '0',
  updateTime: '2026-02-01 09:00:00',
  versionCount: 2,
};

const disabledSkill: AiSkill = {
  activeReferenceCount: 0,
  createTime: '2026-01-01 09:00:00',
  description: '旧的技能',
  id: '502',
  latestVersionId: '703',
  latestVersionNo: 1,
  name: 'old-helper',
  remark: null,
  resourceCount: 1,
  sha256: '1111111122222222',
  sizeBytes: 1024,
  status: '1',
  updateTime: '2026-01-02 09:00:00',
  versionCount: 1,
};

beforeEach(() => {
  vi.clearAllMocks();
  modalConfirm.mockReset();
  localStorage.clear();
  search.values = {};
  api.aiSkillList.mockResolvedValue({
    rows: [enabledSkill, disabledSkill],
    total: 2,
  });
  api.aiSkillSetStatus.mockResolvedValue(undefined);
  api.aiSkillRemove.mockResolvedValue(undefined);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm, error: vi.fn() },
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: message,
  });
});

function mountPage() {
  return mount(SkillIndex, {
    attachTo: document.body,
    global: {
      directives: { access: {} },
      stubs: { 'action-button': ActionButton },
    },
  });
}

function findButton(
  wrapper: ReturnType<typeof mountPage>,
  text: string,
): HTMLButtonElement {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().trim() === text);
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button.element as HTMLButtonElement;
}

function buttonIn(root: Element, text: string): HTMLButtonElement | undefined {
  return Array.from(root.querySelectorAll('button')).find(
    (button) => button.textContent?.trim() === text,
  ) as HTMLButtonElement | undefined;
}

async function submitSearch(
  wrapper: ReturnType<typeof mountPage>,
  values: Record<string, any>,
) {
  search.values = values;
  wrapper.findComponent({ name: 'SkillSearchForm' }).vm.$emit('submit', values);
  await flushPromises();
}

describe('AI 技能列表页', () => {
  it('默认卡片视图一次性拉取全量清单，关键字与状态在本地筛选且不重复请求', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiSkillList).toHaveBeenCalledTimes(1);
    expect(api.aiSkillList).toHaveBeenCalledWith();
    expect(wrapper.text()).toContain('report-helper');
    expect(wrapper.text()).toContain('old-helper');
    expect(wrapper.text()).toContain('生成周报的技能');

    await submitSearch(wrapper, { keyword: '  report ', status: '0' });

    expect(api.aiSkillList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('report-helper');
    expect(wrapper.text()).not.toContain('old-helper');

    search.values = {};
    wrapper.findComponent({ name: 'SkillSearchForm' }).vm.$emit('reset');
    await flushPromises();

    expect(api.aiSkillList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('old-helper');
  });

  it('卡片展示详情、编辑、启停、删除入口，与表格行操作保持同一组动作', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const cards = wrapper.findAll('.card-stub');
    const enabledCard = need(
      cards.find((item) => item.text().includes('report-helper')),
      '启用技能卡片',
    );
    const disabledCard = need(
      cards.find((item) => item.text().includes('old-helper')),
      '停用技能卡片',
    );

    expect(
      Array.from(enabledCard.element.querySelectorAll('button')).map((button) =>
        button.textContent?.trim(),
      ),
    ).toEqual(['详情', '编辑', '禁用', '删除']);
    expect(
      Array.from(disabledCard.element.querySelectorAll('button')).map(
        (button) => button.textContent?.trim(),
      ),
    ).toEqual(['详情', '编辑', '启用', '删除']);
    expect(wrapper.text()).not.toContain('版本历史');
    expect(wrapper.text()).not.toContain('回滚');

    await wrapper.find('[data-scope="table"]').trigger('click');
    await flushPromises();

    const row = need(
      wrapper
        .findAll('.row')
        .find((item) => item.text().includes('report-helper')),
      '技能表格行',
    );
    expect(
      Array.from(row.element.querySelectorAll('button')).map((button) =>
        button.textContent?.trim(),
      ),
    ).toEqual(['详情', '编辑', '禁用', '删除']);
    expect(wrapper.text()).not.toContain('版本历史');
  });

  it('表格视图复用本地全量数据，提交筛选后在内存过滤且不再请求接口', async () => {
    const wrapper = mountPage();
    await flushPromises();
    await wrapper.find('[data-scope="table"]').trigger('click');
    await flushPromises();

    expect(api.aiSkillList).toHaveBeenCalledTimes(1);

    await submitSearch(wrapper, { keyword: ' report ', status: '0' });

    expect(api.aiSkillList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('report-helper');
    expect(wrapper.text()).not.toContain('old-helper');
    expect(findButton(wrapper, '批量启用').disabled).toBe(true);
  });

  it('卡片操作打开上传、详情与编辑入口，并可单条启停刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await findButton(wrapper, '上传 ZIP').click();
    await flushPromises();
    expect(wrapper.find('.upload-stub').exists()).toBe(true);

    const card = need(
      wrapper
        .findAll('.card-stub')
        .find((item) => item.text().includes('report-helper')),
      '技能卡片',
    );
    buttonIn(card.element, '详情')?.click();
    await flushPromises();
    expect(wrapper.find('.drawer-stub').text()).toBe('501');

    buttonIn(card.element, '编辑')?.click();
    await flushPromises();
    expect(wrapper.find('.edit-stub').text()).toBe('report-helper');

    buttonIn(card.element, '禁用')?.click();
    await flushPromises();
    expect(api.aiSkillSetStatus).toHaveBeenCalledWith({
      ids: ['501'],
      status: '1',
    });
    expect(message.success).toHaveBeenCalledWith('已停用技能「report-helper」');
    expect(api.aiSkillList).toHaveBeenCalledTimes(2);
  });

  it('表格勾选后可批量停用，成功后清空勾选并刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();
    await wrapper.find('[data-scope="table"]').trigger('click');
    await flushPromises();

    const grid = wrapper.findComponent({ name: 'VxeGrid' });
    const rows = (grid.vm as any).getData() as AiSkill[];
    expect(rows).toHaveLength(2);
    expect(findButton(wrapper, '批量停用').disabled).toBe(true);

    (grid.vm as any).setCheckboxRow(rows[0], true);
    (grid.vm as any).setCheckboxRow(rows[1], true);
    grid.vm.$emit('checkboxChange', { checked: true, row: rows[0] });
    grid.vm.$emit('checkboxChange', { checked: true, row: rows[1] });
    await flushPromises();
    expect(findButton(wrapper, '批量停用').disabled).toBe(false);

    findButton(wrapper, '批量停用').click();
    expect(confirm).toHaveBeenCalledTimes(1);
    expect(api.aiSkillSetStatus).not.toHaveBeenCalled();

    const options = need(confirm.mock.calls[0], '确认调用')[0] as {
      content: string;
      onOk: () => Promise<void>;
      title: string;
    };
    expect(options.title).toBe('批量禁用');
    expect(options.content).toContain('2');
    await options.onOk();
    await flushPromises();

    expect(api.aiSkillSetStatus).toHaveBeenCalledWith({
      ids: ['501', '502'],
      status: '1',
    });
    expect(message.success).toHaveBeenCalledWith('已对 2 个技能执行禁用操作');
    // 卡片首屏加载一次 + 本地刷新强制重拉一次（切表格不重复请求）
    expect(api.aiSkillList).toHaveBeenCalledTimes(2);
    expect((grid.vm as any).getCheckboxRecords()).toHaveLength(0);
    expect(findButton(wrapper, '批量停用').disabled).toBe(true);
  });

  it('表格勾选后可批量删除，确认一次后调用删除并刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();
    await wrapper.find('[data-scope="table"]').trigger('click');
    await flushPromises();

    const grid = wrapper.findComponent({ name: 'VxeGrid' });
    const rows = (grid.vm as any).getData() as AiSkill[];
    (grid.vm as any).setCheckboxRow(rows[0], true);
    (grid.vm as any).setCheckboxRow(rows[1], true);
    grid.vm.$emit('checkboxChange', { checked: true, row: rows[0] });
    grid.vm.$emit('checkboxChange', { checked: true, row: rows[1] });
    await flushPromises();

    findButton(wrapper, '批量删除').click();
    expect(confirm).toHaveBeenCalledTimes(1);
    expect(api.aiSkillRemove).not.toHaveBeenCalled();

    const options = need(confirm.mock.calls[0], '确认调用')[0] as {
      content: string;
      onOk: () => Promise<void>;
      title: string;
    };
    expect(options.title).toBe('批量删除技能');
    expect(options.content).toContain('2');
    await options.onOk();
    await flushPromises();

    expect(api.aiSkillRemove).toHaveBeenCalledWith(['501', '502']);
    expect(message.success).toHaveBeenCalledWith('已删除 2 个技能');
    // 卡片首屏加载一次 + 本地刷新强制重拉一次（切表格不重复请求）
    expect(api.aiSkillList).toHaveBeenCalledTimes(2);
    expect((grid.vm as any).getCheckboxRecords()).toHaveLength(0);
  });

  it('单条删除经卡片动作确认一次，确认前不请求，确认后提示并刷新', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const card = need(
      wrapper
        .findAll('.card-stub')
        .find((item) => item.text().includes('report-helper')),
      '技能卡片',
    );
    buttonIn(card.element, '删除')?.click();
    expect(modalConfirm).toHaveBeenCalledTimes(1);
    expect(api.aiSkillRemove).not.toHaveBeenCalled();

    const options = need(modalConfirm.mock.calls[0], '确认调用')[0] as {
      content: string;
      okType: string;
      onOk: () => Promise<void>;
    };
    expect(options.okType).toBe('danger');
    expect(options.content).toContain('report-helper');
    await options.onOk();
    await flushPromises();

    expect(api.aiSkillRemove).toHaveBeenCalledWith(['501']);
    expect(message.success).toHaveBeenCalledWith('已删除技能「report-helper」');
    expect(api.aiSkillList).toHaveBeenCalledTimes(2);
  });
});
