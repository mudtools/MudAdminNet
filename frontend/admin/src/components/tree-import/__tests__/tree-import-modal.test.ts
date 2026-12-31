import type { TreeImportAdapter } from '@/api/tree-import';

import { flushPromises, mount } from '@vue/test-utils';

import { message } from 'antdv-next';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

// 首个用例要承担弹窗组件与依赖的即时转换成本，并发门禁下容易击穿默认 5s 超时。
vi.setConfig({ testTimeout: 20_000 });

const harness = vi.hoisted(() => ({
  close: vi.fn(async () => undefined),
  downloadByData: vi.fn(),
  exportBlob: vi.fn(async () => undefined),
}));

vi.mock('@mud/ui/popup', async () => {
  const { h } = await import('vue');
  return {
    useVbenModal: () => {
      const api = {
        close: harness.close,
        lock: vi.fn(),
        modalLoading: vi.fn(),
        open: vi.fn(),
        setData: vi.fn(),
      };
      const BasicModal = {
        name: 'BasicModal',
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            h('div', [slots.default?.(), slots.footer?.()]),
      };
      return [BasicModal, api] as const;
    },
  };
});

vi.mock('@/utils/file/export', () => ({
  useBlobExport: () => ({
    buildExportFileName: (module: string) => module,
    exportBlob: harness.exportBlob,
    exportLoading: { value: false },
  }),
}));

vi.mock('@/utils/file/download', () => ({
  downloadByData: harness.downloadByData,
}));

vi.mock('antdv-next', async () => {
  const { h, inject, onMounted, provide, ref } = await import('vue');

  const Button = {
    name: 'Button',
    props: ['disabled', 'icon', 'loading', 'size', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        h(
          'button',
          { disabled: props.disabled, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  };

  // TabPane 的 key 是 Vue 保留属性、不会作为 prop 传入，这里用固定顺序定位页签。
  const TAB_KEYS = ['excel', 'text'];

  const Tabs = {
    name: 'Tabs',
    props: ['activeKey'],
    emits: ['update:activeKey'],
    setup(props: any, { emit, slots }: any) {
      const panes = ref<Array<{ key: string; title: string }>>([]);
      const active = ref(
        Math.max(0, TAB_KEYS.indexOf(String(props.activeKey ?? 'excel'))),
      );
      provide('tree-import-panes', panes);
      provide('tree-import-active', active);
      provide('tree-import-counter', { value: 0 });
      return () =>
        h('div', [
          h(
            'div',
            { class: 'tab-headers' },
            panes.value.map((pane, index) =>
              h(
                'button',
                {
                  class: 'tab-header',
                  'data-index': index,
                  onClick: () => {
                    active.value = index;
                    emit('update:activeKey', TAB_KEYS[index]);
                  },
                },
                pane.title,
              ),
            ),
          ),
          h('div', { class: 'tab-body' }, slots.default?.()),
        ]);
    },
  };

  const TabPane = {
    name: 'TabPane',
    props: ['tab'],
    setup(props: any, { slots }: any) {
      const panes = inject<any>('tree-import-panes');
      const active = inject<any>('tree-import-active');
      const counter = inject<any>('tree-import-counter');
      const index = counter.value++;
      onMounted(() =>
        panes.value.push({ key: TAB_KEYS[index], title: props.tab }),
      );
      return () =>
        active.value === index
          ? h('div', { class: `pane-${index}` }, slots.default?.())
          : null;
    },
  };

  return {
    Alert: {
      props: ['message'],
      setup: (props: any) => () => h('div', { class: 'alert' }, props.message),
    },
    Button,
    Empty: {
      props: ['description'],
      setup: (props: any) => () =>
        h('div', { class: 'empty' }, props.description),
    },
    Spin: {
      name: 'Spin',
      props: ['spinning'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'spin' }, slots.default?.()),
    },
    Table: {
      name: 'Table',
      props: ['columns', 'dataSource'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'div',
            { class: 'table-stub' },
            (props.dataSource ?? []).map((record: any, index: number) =>
              h(
                'div',
                { class: 'error-row', 'data-index': index },
                (props.columns ?? []).map((column: any) =>
                  h(
                    'span',
                    { class: `cell-${column.key}` },
                    column.key === 'raw'
                      ? slots.bodyCell?.({ column, record })
                      : (record[column.dataIndex] ?? ''),
                  ),
                ),
              ),
            ),
          );
      },
    },
    TabPane,
    Tabs,
    Tag: {
      props: ['color'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('em', slots.default?.()),
    },
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  };
});

function preview(overrides: Record<string, unknown> = {}) {
  return {
    errorCount: 0,
    errors: [],
    nodes: [
      {
        depth: 1,
        isSupplement: false,
        name: '人力资源部',
        order: 1,
        path: '人力资源部',
        rowNumber: 1,
      },
      {
        depth: 2,
        isSupplement: true,
        name: '招聘岗',
        order: 1,
        path: '人力资源部/招聘岗',
        rowNumber: 2,
      },
    ],
    totalRows: 2,
    validRows: 2,
    ...overrides,
  };
}

function adapter(
  overrides: Partial<TreeImportAdapter> = {},
): TreeImportAdapter {
  return {
    downloadTemplate: vi.fn(async () => new Blob()),
    downloadTreeTemplate: vi.fn(async () => new Blob()),
    importExcel: vi.fn(async () => ({
      errorCount: 0,
      errors: [],
      success: true,
      successRows: 2,
      totalRows: 2,
    })),
    importText: vi.fn(async () => ({
      errorCount: 0,
      errors: [],
      success: true,
      successRows: 2,
      totalRows: 2,
    })),
    parseExcel: vi.fn(async () => preview()),
    parseText: vi.fn(async () => preview()),
    ...overrides,
  };
}

async function mountModal(api: TreeImportAdapter) {
  const { default: TreeImportModal } = await import('../tree-import-modal.vue');
  const wrapper = mount(TreeImportModal, {
    props: { api, name: '部门树', title: '批量导入' },
  });
  await flushPromises();
  return wrapper;
}

function buttonByText(wrapper: ReturnType<typeof mount>, text: string) {
  return wrapper.findAll('button').find((item) => item.text().includes(text));
}

async function chooseFile(wrapper: ReturnType<typeof mount>, name: string) {
  const input = wrapper.find('input[type="file"]');
  Object.defineProperty(input.element, 'files', {
    value: [new File(['x'], name)],
  });
  await input.trigger('change');
}

function resolveAt(
  resolvers: Array<(value: ReturnType<typeof preview>) => void>,
  index: number,
) {
  const resolver = resolvers[index];
  if (!resolver) {
    throw new Error(`未捕获第 ${index} 个解析请求`);
  }
  return resolver;
}

describe('树形批量导入弹窗', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('下载模板与当前树底稿走统一导出通道', async () => {
    const wrapper = await mountModal(adapter());

    await buttonByText(wrapper, '下载模板')?.trigger('click');
    await buttonByText(wrapper, '导出当前树底稿')?.trigger('click');

    expect(harness.exportBlob).toHaveBeenCalledTimes(2);
    expect(harness.exportBlob).toHaveBeenNthCalledWith(1, {
      fileName: '部门树导入模板.xlsx',
    });
    expect(harness.exportBlob).toHaveBeenNthCalledWith(2, {
      fileName: '部门树底稿.xlsx',
    });
  });

  it('未选择文件时解析给出提示且不调用接口', async () => {
    const api = adapter();
    const wrapper = await mountModal(api);

    await buttonByText(wrapper, '解析')?.trigger('click');

    expect(api.parseExcel).not.toHaveBeenCalled();
  });

  it('Excel 解析出错误时禁用确认并提供错误明细 CSV', async () => {
    const api = adapter({
      parseExcel: vi.fn(async () =>
        preview({
          errorCount: 1,
          errors: [
            {
              code: 'DUPLICATE_EXISTING',
              message: '节点已存在',
              rowNumber: 2,
            },
          ],
          validRows: 1,
        }),
      ),
    });
    const wrapper = await mountModal(api);

    await chooseFile(wrapper, 'dept.xlsx');
    await buttonByText(wrapper, '解析')?.trigger('click');
    await flushPromises();

    expect(api.parseExcel).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('DUPLICATE_EXISTING');
    expect(
      buttonByText(wrapper, '确认导入')?.attributes('disabled'),
    ).toBeDefined();

    await buttonByText(wrapper, '下载错误明细')?.trigger('click');
    expect(harness.downloadByData).toHaveBeenCalledTimes(1);
    const [content, fileName] = harness.downloadByData.mock.calls[0] as [
      string,
      string,
    ];
    expect(content.charCodeAt(0)).toBe(0xfeff);
    expect(content).toContain('DUPLICATE_EXISTING');
    expect(fileName).toContain('.csv');
  });

  it('零错误时确认导入成功并通知列表刷新', async () => {
    const api = adapter();
    const wrapper = await mountModal(api);

    await chooseFile(wrapper, 'dept.xlsx');
    await buttonByText(wrapper, '解析')?.trigger('click');
    await flushPromises();

    const confirm = buttonByText(wrapper, '确认导入');
    expect(confirm?.attributes('disabled')).toBeUndefined();
    await confirm?.trigger('click');
    await flushPromises();

    expect(api.importExcel).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('reload')).toHaveLength(1);
    expect(harness.close).toHaveBeenCalled();
  });

  it('文本通道防抖预览并在导入失败后展示服务端错误', async () => {
    vi.useFakeTimers();
    const api = adapter({
      importText: vi.fn(async () => ({
        errorCount: 1,
        errors: [
          {
            code: 'DATA_SCOPE_DENIED',
            message: '超出数据范围',
            rowNumber: 3,
          },
        ],
        success: false,
        successRows: 0,
        totalRows: 3,
      })),
    });
    const wrapper = await mountModal(api);

    await wrapper.find('.tab-header[data-index="1"]').trigger('click');
    await flushPromises();
    expect(wrapper.find('textarea').exists()).toBe(true);

    const textarea = wrapper.find('textarea');
    await textarea.setValue('集团办公室\n人力资源部');
    await vi.advanceTimersByTimeAsync(400);
    await flushPromises();
    expect(api.parseText).toHaveBeenCalledWith('集团办公室\n人力资源部');

    await textarea.setValue('集团办公室\n人力资源部\n财务共享中心');
    await vi.advanceTimersByTimeAsync(400);
    await flushPromises();
    expect(api.parseText).toHaveBeenCalledTimes(2);

    const confirm = buttonByText(wrapper, '确认导入');
    expect(confirm?.attributes('disabled')).toBeUndefined();
    await confirm?.trigger('click');
    await flushPromises();

    expect(api.importText).toHaveBeenCalledWith(
      '集团办公室\n人力资源部\n财务共享中心',
    );
    expect(wrapper.text()).toContain('DATA_SCOPE_DENIED');
    expect(wrapper.emitted('reload')).toBeUndefined();
    expect(harness.close).not.toHaveBeenCalled();
  });

  it('旧解析响应不得覆盖较新的预览', async () => {
    vi.useFakeTimers();
    const resolvers: Array<(value: ReturnType<typeof preview>) => void> = [];
    const api = adapter({
      parseText: vi.fn(
        () =>
          new Promise<ReturnType<typeof preview>>((resolve) => {
            resolvers.push(resolve);
          }),
      ),
    });
    const wrapper = await mountModal(api);

    await wrapper.find('.tab-header[data-index="1"]').trigger('click');
    const textarea = wrapper.find('textarea');

    await textarea.setValue('旧路径');
    await vi.advanceTimersByTimeAsync(400);
    expect(api.parseText).toHaveBeenCalledTimes(1);

    // 输入变化立即清空旧预览，并使在途请求失效
    await textarea.setValue('新路径');
    expect(wrapper.text()).not.toContain('解析预览');
    await vi.advanceTimersByTimeAsync(400);
    expect(api.parseText).toHaveBeenCalledTimes(2);

    resolveAt(
      resolvers,
      1,
    )(
      preview({
        nodes: [
          {
            depth: 1,
            isSupplement: false,
            name: '新节点',
            order: 1,
            path: '新路径',
            rowNumber: 1,
          },
        ],
      }),
    );
    await flushPromises();
    expect(wrapper.text()).toContain('新节点');

    // 旧响应迟归不得覆盖新预览
    resolveAt(
      resolvers,
      0,
    )(
      preview({
        nodes: [
          {
            depth: 1,
            isSupplement: false,
            name: '旧节点',
            order: 1,
            path: '旧路径',
            rowNumber: 1,
          },
        ],
      }),
    );
    await flushPromises();
    expect(wrapper.text()).toContain('新节点');
    expect(wrapper.text()).not.toContain('旧节点');
  });

  it('切换页签应作废旧通道的在途解析', async () => {
    vi.useFakeTimers();
    let resolveFirst: ((value: ReturnType<typeof preview>) => void) | undefined;
    const api = adapter({
      parseText: vi.fn(
        () =>
          new Promise<ReturnType<typeof preview>>((resolve) => {
            resolveFirst = resolve;
          }),
      ),
    });
    const wrapper = await mountModal(api);

    await wrapper.find('.tab-header[data-index="1"]').trigger('click');
    await wrapper.find('textarea').setValue('文本节点');
    await vi.advanceTimersByTimeAsync(400);
    expect(api.parseText).toHaveBeenCalledTimes(1);

    await wrapper.find('.tab-header[data-index="0"]').trigger('click');
    resolveFirst?.(preview());
    await flushPromises();

    expect(wrapper.text()).not.toContain('解析预览');
  });

  it('错误明细 CSV 应对含分隔符的单元格转义', async () => {
    const api = adapter({
      parseExcel: vi.fn(async () =>
        preview({
          errorCount: 1,
          errors: [
            {
              code: 'DUPLICATE_IN_SHEET',
              message: '含,逗号与"引号"的原因',
              rowNumber: 2,
            },
          ],
          validRows: 1,
        }),
      ),
    });
    const wrapper = await mountModal(api);

    await chooseFile(wrapper, 'dept.xlsx');
    await buttonByText(wrapper, '解析')?.trigger('click');
    await flushPromises();
    await buttonByText(wrapper, '下载错误明细')?.trigger('click');

    const [content] = harness.downloadByData.mock.calls[0] as [string, string];
    expect(content).toContain('"含,逗号与""引号""的原因"');
  });

  it('解析请求失败给出错误提示并结束加载态', async () => {
    const api = adapter({
      parseExcel: vi.fn(async () => {
        throw new Error('network error');
      }),
    });
    const wrapper = await mountModal(api);

    await chooseFile(wrapper, 'dept.xlsx');
    await buttonByText(wrapper, '解析')?.trigger('click');
    await flushPromises();

    expect(message.error).toHaveBeenCalledWith('请求失败，请稍后重试');
    expect(wrapper.findComponent({ name: 'Spin' }).props('spinning')).toBe(
      false,
    );
    expect(wrapper.text()).not.toContain('解析预览');
  });

  it('旧请求迟到结束不得关闭新请求的加载态', async () => {
    vi.useFakeTimers();
    const resolvers: Array<(value: ReturnType<typeof preview>) => void> = [];
    const api = adapter({
      parseText: vi.fn(
        () =>
          new Promise<ReturnType<typeof preview>>((resolve) => {
            resolvers.push(resolve);
          }),
      ),
    });
    const wrapper = await mountModal(api);
    await wrapper.find('.tab-header[data-index="1"]').trigger('click');
    const textarea = wrapper.find('textarea');

    await textarea.setValue('旧文本');
    await vi.advanceTimersByTimeAsync(400);
    await textarea.setValue('新文本');
    await vi.advanceTimersByTimeAsync(400);
    expect(api.parseText).toHaveBeenCalledTimes(2);

    // 旧请求先返回：新请求仍在途，loading 必须保持
    resolveAt(resolvers, 0)(preview());
    await flushPromises();
    expect(wrapper.findComponent({ name: 'Spin' }).props('spinning')).toBe(
      true,
    );
    expect(wrapper.text()).not.toContain('解析预览');

    resolveAt(resolvers, 1)(preview());
    await flushPromises();
    expect(wrapper.findComponent({ name: 'Spin' }).props('spinning')).toBe(
      false,
    );
    expect(wrapper.text()).toContain('解析预览');
  });

  it('导入请求失败给出提示并保持弹窗打开', async () => {
    const api = adapter({
      importExcel: vi.fn(async () => {
        throw new Error('network error');
      }),
    });
    const wrapper = await mountModal(api);

    await chooseFile(wrapper, 'dept.xlsx');
    await buttonByText(wrapper, '解析')?.trigger('click');
    await flushPromises();
    await buttonByText(wrapper, '确认导入')?.trigger('click');
    await flushPromises();

    expect(message.error).toHaveBeenCalledWith('请求失败，请稍后重试');
    expect(wrapper.emitted('reload')).toBeUndefined();
    expect(harness.close).not.toHaveBeenCalled();
  });
});
