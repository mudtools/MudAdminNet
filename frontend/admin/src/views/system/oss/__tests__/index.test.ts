import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import OssListPage from '../index.vue';

const api = vi.hoisted(() => ({
  ossDownload: vi.fn(),
  ossList: vi.fn(),
  ossPresignedUrl: vi.fn(),
  ossRemove: vi.fn(),
}));

const downloads = vi.hoisted(() => ({
  byData: vi.fn(),
  byUrl: vi.fn(),
}));

const feedback = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

const modals = vi.hoisted(() => ({
  confirm: [] as Record<string, any>[],
}));

/** 工厂执行时回填，供 mount 的 global.stubs 复用同一批组件定义 */
const stubHolder = vi.hoisted(() => ({ stubs: {} as Record<string, any> }));

vi.mock('@/api/system/oss', () => api);
vi.mock('@/utils/file/download', () => ({
  downloadByData: downloads.byData,
  downloadByUrl: downloads.byUrl,
}));
vi.mock('vue-router', () => ({ useRouter: () => ({ push: vi.fn() }) }));
vi.mock('@/locales', () => ({ $t: (key: string) => key }));
vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const gridHolder = vi.hoisted(() => ({
  clears: {} as {
    checkboxReserve?: ReturnType<typeof vi.fn>;
    checkboxRow?: ReturnType<typeof vi.fn>;
  },
  stub: null as any,
}));

vi.mock('vxe-table', async () => {
  const { defineComponent, getCurrentInstance, h, onMounted, ref } =
    await import('vue');

  /**
   * OSS 页专用轻量表格桩：渲染行/列插槽与工具栏插槽，并模拟勾选事件，
   * 让批量操作链路（勾选 -> 工具栏删除 -> 确认 -> 清理选中态）可端到端断言。
   */
  const GridStub = defineComponent({
    name: 'VxeGrid',
    inheritAttrs: false,
    setup(_props, { attrs, slots }) {
      const config = attrs as Record<string, any>;
      const rows = ref<any[]>([]);
      const checked = ref<any[]>([]);

      async function commitProxy(
        code: string,
        params: Record<string, any> = {},
      ) {
        if (code === 'reload') {
          checked.value = [];
        }
        const ajax = config.proxyConfig?.ajax;
        if (!ajax?.query) {
          return;
        }
        const result = await ajax.query(
          { page: { currentPage: 1, pageSize: 10 } },
          params ?? {},
        );
        rows.value = result?.rows ?? [];
        ajax.querySuccess?.(result);
      }

      const clears = {
        checkboxRow: vi.fn(),
        checkboxReserve: vi.fn(),
      };
      gridHolder.clears = clears;

      function emitCheckboxChange() {
        config.onCheckboxChange?.();
      }

      function setCheckboxRow(row: any, value: boolean) {
        const exists = checked.value.includes(row);
        if (value && !exists) {
          checked.value = [...checked.value, row];
        } else if (!value && exists) {
          checked.value = checked.value.filter((item) => item !== row);
        }
        emitCheckboxChange();
      }

      onMounted(() => {
        void commitProxy('query');
      });

      // 运行时 defineExpose 是编译器宏占位，这里把方法挂到实例上下文，
      // 页面的表格模板引用即可读到勾选态读写方法
      const instance = getCurrentInstance();
      if (!instance) {
        throw new Error('GridStub 必须在组件 setup 中创建');
      }
      Object.assign((instance as any).ctx, {
        clearCheckboxReserve: clears.checkboxReserve,
        clearCheckboxRow: () => {
          checked.value = [];
          clears.checkboxRow();
        },
        commitProxy,
        getCheckboxRecords: () => checked.value,
        getCheckboxReserveRecords: () => [],
        getData: () => rows.value,
        setCheckboxRow,
      });

      return () =>
        h('div', [
          h(
            'button',
            {
              class: 'check-first-row',
              onClick: () =>
                rows.value[0] && setCheckboxRow(rows.value[0], true),
            },
            'check',
          ),
          h('div', { class: 'grid-toolbar' }, [
            slots['toolbar-left']?.(),
            slots['toolbar-right']?.(),
          ]),
          ...(rows.value.length === 0 && slots.empty ? [slots.empty()] : []),
          ...rows.value.map((row) =>
            h(
              'div',
              { class: 'row' },
              (config.columns ?? [])
                .filter((column: any) => column.type !== 'checkbox')
                .map((column: any) => {
                  const slotName = column.slots?.default;
                  const content =
                    typeof slotName === 'string'
                      ? slots[slotName]?.({ row })
                      : typeof slotName === 'function'
                        ? slotName({ row })
                        : (row[column.field] ?? '');
                  return h('span', content);
                }),
            ),
          ),
        ]);
    },
  });
  gridHolder.stub = GridStub;
  return { VxeGrid: GridStub };
});
vi.mock('@/components/vxe-table', () => ({
  addSortParams: () => {},
  resolveQueryFormValues: async (_ref: unknown, values: unknown) =>
    values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn() }),
  withDefaultVxeGridOptions: (options: Record<string, unknown>) => options,
}));
vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('main', slots.default?.()),
  },
  useVbenModal: () => [{ template: '<div />' }, {}],
}));

vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  const components: Record<string, any> = {
    Empty: {
      props: ['description'],
      setup: (props: any) => () =>
        render('div', { class: 'empty' }, props.description),
    },
    Image: {
      props: ['fallback', 'src'],
      setup: (props: any) => () =>
        render('img', { class: 'oss-image', src: props.src }),
    },
    Space: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('div', slots.default?.()),
    },
    Switch: {
      props: ['checked'],
      emits: ['update:checked'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          render(
            'button',
            {
              class: 'preview-switch',
              onClick: () => emit('update:checked', !props.checked),
            },
            String(props.checked),
          ),
    },
    Tooltip: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          render('span', slots.default?.()),
    },
  };
  const Button = {
    props: ['danger', 'disabled', 'loading', 'size', 'type'],
    emits: ['click'],
    setup:
      (props: any, { emit, slots }: any) =>
      () =>
        render(
          'button',
          {
            disabled: props.disabled,
            onClick: () => emit('click'),
          },
          slots.default?.(),
        ),
  };
  const ActionButton = {
    props: ['danger'],
    emits: ['click'],
    setup:
      (_props: any, { emit, slots }: any) =>
      () =>
        render('button', { onClick: () => emit('click') }, slots.default?.()),
  };
  stubHolder.stubs = {
    ...components,
    'a-button': Button,
    'action-button': ActionButton,
    AButton: Button,
    ActionButton,
  };
  return {
    Button,
    message: feedback,
    Modal: {
      confirm: (options: Record<string, any>) => {
        modals.confirm.push(options);
      },
    },
    ...components,
  };
});

vi.mock('../oss-search.vue', () => ({
  default: {
    name: 'OssSearchForm',
    setup:
      (_: unknown, { slots }: any) =>
      () =>
        h('div', [slots.toolbar?.(), slots.default?.()]),
  },
}));
vi.mock('../file-upload-modal.vue', () => ({
  default: { name: 'FileUploadModal', template: '<div />' },
}));
vi.mock('../image-upload-modal.vue', () => ({
  default: { name: 'ImageUploadModal', template: '<div />' },
}));

const row = {
  createTime: '2026-01-01T00:00:00Z',
  createByName: '管理员',
  fileName: 'uuid.png',
  fileSuffix: 'png',
  originalName: '截图.png',
  ossId: '9007199254740993',
  service: 'local',
  size: '1024',
  url: 'http://localhost:5000/upload/uuid.png',
};

function findButton(wrapper: ReturnType<typeof mount>, text: string) {
  const button = wrapper.findAll('button').find((item) => item.text() === text);
  if (!button) {
    throw new Error(`未找到按钮：${text}`);
  }
  return button;
}

function lastConfirm() {
  const options = modals.confirm.at(-1);
  if (!options) {
    throw new Error('未捕获到确认框');
  }
  return options;
}

function mountPage() {
  return mount(OssListPage, {
    global: {
      directives: { access: () => {} },
      stubs: stubHolder.stubs,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  modals.confirm.length = 0;
  localStorage.clear();
  api.ossList.mockResolvedValue({ rows: [row], total: 1 });
  api.ossPresignedUrl.mockResolvedValue(
    'https://cdn.example.com/uuid.png?sign=abc',
  );
  api.ossDownload.mockResolvedValue(new Blob(['x']));
  api.ossRemove.mockResolvedValue(undefined);
});

describe('OSS 列表页下载', () => {
  it('优先使用预签名直链且 URL 不含用户令牌', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await findButton(wrapper, 'pages.common.download').trigger('click');
    await flushPromises();

    expect(api.ossPresignedUrl).toHaveBeenCalledWith(row.ossId);
    expect(downloads.byUrl).toHaveBeenCalledWith({
      fileName: row.originalName,
      url: 'https://cdn.example.com/uuid.png?sign=abc',
    });
    expect(api.ossDownload).not.toHaveBeenCalled();
  });

  it('预签名失败时回退 blob 下载', async () => {
    api.ossPresignedUrl.mockRejectedValue(new Error('无权限'));
    const wrapper = mountPage();
    await flushPromises();

    await findButton(wrapper, 'pages.common.download').trigger('click');
    await flushPromises();

    expect(api.ossDownload).toHaveBeenCalledWith(row.ossId);
    expect(downloads.byData).toHaveBeenCalledWith(
      expect.any(Blob),
      row.originalName,
    );
  });

  it('blob 下载也失败时提示错误', async () => {
    api.ossPresignedUrl.mockRejectedValue(new Error('无权限'));
    api.ossDownload.mockRejectedValue(new Error('网络错误'));
    const wrapper = mountPage();
    await flushPromises();

    await findButton(wrapper, 'pages.common.download').trigger('click');
    await flushPromises();

    expect(feedback.error).toHaveBeenCalled();
  });
});

describe('OSS 列表页图片预览开关', () => {
  it('默认开启时渲染图片，关闭后退回纯文本地址并持久化', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.find('.oss-image').exists()).toBe(true);

    await wrapper.find('.preview-switch').trigger('click');
    await flushPromises();

    expect(wrapper.find('.oss-image').exists()).toBe(false);
    expect(wrapper.text()).toContain(row.url);
    expect(localStorage.getItem('mud:admin:oss-preview-image')).toBe('false');

    wrapper.unmount();
  });

  it('读取到持久化的关闭偏好时不再渲染图片', async () => {
    localStorage.setItem('mud:admin:oss-preview-image', 'false');
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.find('.oss-image').exists()).toBe(false);
  });
});

describe('OSS 列表页类型判断', () => {
  it('依 fileSuffix 判定：PDF 后缀即便 URL 以 .png 结尾也走 PDF 预览', async () => {
    api.ossList.mockResolvedValue({
      rows: [
        {
          ...row,
          fileSuffix: 'pdf',
          url: 'http://localhost:5000/upload/uuid.png?sign=1',
        },
      ],
      total: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.find('.oss-image').exists()).toBe(false);
    expect(wrapper.find('span[class*="vscode-icons"]').exists()).toBe(true);
  });

  it('依 fileSuffix 判定：图片后缀即便 URL 无扩展名也渲染图片', async () => {
    api.ossList.mockResolvedValue({
      rows: [{ ...row, fileSuffix: 'png', url: '/upload/no-suffix' }],
      total: 1,
    });
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.find('.oss-image').exists()).toBe(true);
  });
});

describe('OSS 列表页删除确认', () => {
  it('单行删除走统一二次确认', async () => {
    const wrapper = mountPage();
    await flushPromises();

    // 行内删除按钮（工具栏删除文案相同，行内后渲染）
    const deleteButtons = wrapper
      .findAll('button')
      .filter((item) => item.text() === 'pages.common.delete');
    const rowDeleteButton = deleteButtons.at(-1);
    if (rowDeleteButton) {
      await rowDeleteButton.trigger('click');
    }
    await flushPromises();

    expect(lastConfirm().title).toBe('pages.common.deleteConfirm');
    expect(lastConfirm().okType).toBe('danger');

    await lastConfirm().onOk?.();
    await flushPromises();
    expect(api.ossRemove).toHaveBeenCalledWith([row.ossId]);
  });

  it('勾选后批量删统一确认并清理选中态', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const toolbarDelete = wrapper
      .findAll('button')
      .find((item) => item.text() === 'pages.common.delete');
    expect(toolbarDelete?.attributes('disabled')).toBeDefined();

    await wrapper.find('.check-first-row').trigger('click');
    await flushPromises();
    expect(toolbarDelete?.attributes('disabled')).toBeUndefined();

    if (toolbarDelete) {
      await toolbarDelete.trigger('click');
    }
    await flushPromises();

    expect(lastConfirm().title).toBe('pages.common.tip');
    expect(lastConfirm().content).toBe('pages.common.deleteSelected');

    await lastConfirm().onOk?.();
    await flushPromises();
    expect(api.ossRemove).toHaveBeenCalledWith([row.ossId]);
    expect(gridHolder.clears.checkboxRow).toHaveBeenCalled();
    expect(gridHolder.clears.checkboxReserve).toHaveBeenCalled();
  });

  it('空结果渲染统一空态文案', async () => {
    api.ossList.mockResolvedValue({ rows: [], total: 0 });
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.find('.empty').text()).toBe('pages.common.noData');
  });
});
