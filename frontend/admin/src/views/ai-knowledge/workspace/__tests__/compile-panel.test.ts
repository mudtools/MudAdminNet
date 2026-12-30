import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import CompilePanel from '../compile-panel.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(['ai:knowledge:document:reprocess']),
  drawer: null as any,
  health: null as any,
}));

const api = vi.hoisted(() => ({
  aiKnowledgeCompileHealth: vi.fn(),
  aiKnowledgeRecompile: vi.fn(),
  aiKnowledgeRecompileDocument: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => ({
  ...api,
  aiKnowledgeCompileArtifacts: vi.fn(),
}));

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.some((code) => state.allowed.has(code)),
  }),
}));

vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return { ReloadOutlined: icon, SyncOutlined: icon };
});

vi.mock('../compile-graph-panel.vue', async () => {
  const { defineComponent } = await import('vue');
  return {
    default: defineComponent({
      name: 'CompileGraphPanel',
      setup(_props, { expose }) {
        // 真实面板暴露 openSettings 供宿主跳转设置卡；替身同契约返回允许
        expose({ openSettings: () => true });
        return () => null;
      },
    }),
  };
});

vi.mock('../compile-artifacts-drawer.vue', () => ({
  default: {
    name: 'CompileArtifactsDrawer',
    props: ['open', 'knowledgeId', 'documentId', 'fileName'],
    setup(props: any) {
      state.drawer = props;
      return () => null;
    },
  },
}));

vi.mock('@mud/ui/business/data-table', async () => {
  const { h: vueH } = await import('vue');
  return {
    DataTable: {
      name: 'DataTable',
      props: ['columns', 'dataSource'],
      setup(props: any, { slots }: any) {
        return () =>
          vueH(
            'div',
            { class: 'data-table' },
            (props.dataSource ?? []).map((row: any) =>
              vueH(
                'div',
                { class: 'table-row' },
                (props.columns ?? [])
                  .filter((column: any) => column.key && slots.bodyCell)
                  .map((column: any) =>
                    vueH(
                      'div',
                      { 'data-col': String(column.key) },
                      slots.bodyCell?.({ column, record: row, text: '' }),
                    ),
                  ),
              ),
            ),
          );
      },
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h: vueH } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () =>
        vueH('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Alert: passthrough('Alert'),
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type', 'icon'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          vueH(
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
    Empty: passthrough('Empty'),
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
    Spin: passthrough('Spin'),
    Tag: passthrough('Tag'),
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup(props: any, { slots }: any) {
        return () =>
          vueH('span', { 'data-tip': props.title ?? '' }, slots.default?.());
      },
    },
  };
});

/** 测试构造的编译明细行；字段与 AiKnowledgeCompileStateVo 对齐 */
type CompileRow = {
  artifactAvailable?: boolean;
  artifactIndexGeneration?: number;
  attemptCount?: number;
  completedSeq?: string;
  counts: {
    pageIndexRows?: number;
    structureNodes?: number;
    wikiEntries?: number;
  };
  documentId: string;
  errorCode?: null | string;
  errorMessage?: null | string;
  fileName: string;
  leaseUntil?: null | string;
  nextRetryAtUtc?: null | string;
  requestedSeq?: string;
  stage?: null | string;
  startedAtUtc?: null | string;
  status: string;
  targetIndexGeneration?: number;
  targetReady?: boolean;
};

function row(overrides: Partial<CompileRow> = {}): CompileRow {
  return {
    artifactAvailable: false,
    artifactIndexGeneration: 1,
    attemptCount: 1,
    completedSeq: '1',
    counts: { pageIndexRows: 3, structureNodes: 2, wikiEntries: 1 },
    documentId: '1',
    fileName: '制度原文.pdf',
    requestedSeq: '1',
    stage: null,
    startedAtUtc: '2026-01-01T00:00:00Z',
    status: 'ready',
    targetIndexGeneration: 1,
    targetReady: true,
    ...overrides,
  };
}

function health(overrides: Record<string, unknown> = {}) {
  return {
    compileEnabled: true,
    compileOverridden: false,
    compilingCount: 0,
    documentCount: 2,
    failedCount: 1,
    globalCompileEnabled: true,
    knowledgeId: '77',
    pendingCount: 0,
    queuedCount: 0,
    readyCount: 1,
    skippedCount: 0,
    details: [
      row(),
      row({
        artifactAvailable: false,
        artifactIndexGeneration: 1,
        attemptCount: 2,
        completedSeq: '1',
        counts: { pageIndexRows: 0, structureNodes: 0, wikiEntries: 0 },
        documentId: '2',
        errorCode: 'retry_exhausted',
        errorMessage: '重试次数耗尽',
        fileName: '失败文档.pdf',
        nextRetryAtUtc: '2026-01-01T00:05:00Z',
        requestedSeq: '1',
        status: 'failed',
        targetIndexGeneration: 2,
        targetReady: false,
      }),
    ],
    ...overrides,
  } as any;
}

async function mountPanel(
  rows = health().details,
  overrides: Record<string, unknown> = {},
) {
  state.health = health({ details: rows, ...overrides });
  api.aiKnowledgeCompileHealth.mockResolvedValue(state.health);
  const wrapper = mount(CompilePanel, {
    props: { knowledgeId: '77', refreshToken: 0 },
  });
  await flushPromises();
  return wrapper;
}

function buttons(wrapper: ReturnType<typeof mount>) {
  return wrapper.findAll('button.btn');
}

function buttonByText(wrapper: ReturnType<typeof mount>, text: string) {
  return buttons(wrapper).find((button) => button.text().trim() === text);
}

/** 工具条内的统计 chip：原生 button，不含组件 mock 的 btn class */
function statChips(wrapper: ReturnType<typeof mount>) {
  return wrapper.findAll('button').filter((button) => !button.classes('btn'));
}

beforeEach(() => {
  Object.defineProperty(Element.prototype, 'scrollIntoView', {
    value: vi.fn(),
    writable: true,
  });
  vi.useFakeTimers();
  vi.setSystemTime(new Date('2026-01-01T00:01:30Z'));
  state.drawer = null;
  api.aiKnowledgeCompileHealth.mockReset();
  api.aiKnowledgeRecompile.mockReset();
  api.aiKnowledgeRecompileDocument.mockReset();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('compile-panel 自动轮询', () => {
  it('存在编译中文档时按间隔刷新健康数据', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '2'
        ? { ...item, stage: 'wiki', status: 'compiling' }
        : item,
    );
    await mountPanel(rows, { compilingCount: 1, pendingCount: 1 });
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(5000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBeGreaterThan(
      baseline,
    );
  });

  it('仅有排队任务时也启动轮询', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '2'
        ? { ...item, errorCode: null, status: 'pending', targetReady: false }
        : item,
    );
    await mountPanel(rows, { failedCount: 0, pendingCount: 1, queuedCount: 1 });
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(5000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBeGreaterThan(
      baseline,
    );
  });

  it('全部到达终态后不启动轮询', async () => {
    await mountPanel();
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBe(baseline);
  });

  it('卸载后停止轮询', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '2'
        ? { ...item, stage: 'tree', status: 'compiling' }
        : item,
    );
    const wrapper = await mountPanel(rows, {
      compilingCount: 1,
      pendingCount: 1,
    });
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;
    wrapper.unmount();

    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBe(baseline);
  });
});

describe('compile-panel 进度与产物入口', () => {
  it('阶段列渲染文案与耗时', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '1' ? { ...item, stage: 'wiki' } : item,
    );
    const wrapper = await mountPanel(rows);

    const stageCells = wrapper
      .findAll('[data-col="stage"]')
      .map((cell) => cell.text());
    // useI18n 被替换为返回 key，阶段文案断言到 key 层级；耗时文案走真实语言包
    expect(stageCells[0]).toContain('pages.ai.knowledge.compileStageWiki');
    expect(stageCells[0]).toContain('耗时 01:30');
  });

  it('有产物的文档出现「查看产物」并打开抽屉透传文档', async () => {
    const wrapper = await mountPanel();
    const viewButton = buttonByText(wrapper, '查看产物');

    expect(viewButton).toBeDefined();
    await viewButton?.trigger('click');

    expect(state.drawer?.open).toBe(true);
    expect(state.drawer?.documentId).toBe('1');
    expect(state.drawer?.fileName).toBe('制度原文.pdf');
  });

  it('无产物的文档不出现「查看产物」', async () => {
    const rows = health().details.map((item: CompileRow) => ({
      ...item,
      counts: { pageIndexRows: 0, structureNodes: 0, wikiEntries: 0 },
    }));
    const wrapper = await mountPanel(rows);

    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.compileViewArtifacts'),
    ).toBeUndefined();
  });

  it('开启编译时展示行内重编入口', async () => {
    const wrapper = await mountPanel();

    expect(buttonByText(wrapper, '重新编译')).toBeDefined();
  });
});

describe('compile-panel 状态双标识与详情', () => {
  it('目标代次就绪时状态标签改为「目标已就绪」', async () => {
    const wrapper = await mountPanel();

    expect(wrapper.find('[data-col="status"]').text()).toContain(
      '目标已就绪',
    );
  });

  it('排队且存在旧产物时提示上一代产物可用', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '2'
        ? {
            ...item,
            artifactAvailable: true,
            errorCode: null,
            status: 'pending',
            targetReady: false,
          }
        : item,
    );
    const wrapper = await mountPanel(rows, {
      failedCount: 0,
      pendingCount: 1,
      queuedCount: 1,
    });

    expect(wrapper.text()).toContain('上一代产物可用');
  });

  it('失败行展示错误码中文说明与下次重试时间', async () => {
    const wrapper = await mountPanel();
    const errorCells = wrapper
      .findAll('[data-col="error"]')
      .map((cell) => cell.text());

    expect(
      errorCells.some((text) =>
        text.includes('pages.ai.knowledge.compileErrorRetryExhausted'),
      ),
    ).toBe(true);
    expect(errorCells.some((text) => text.includes('下次重试'))).toBe(true);
    expect(errorCells.join('\n')).toMatch(
      /\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}/,
    );
  });

  it('展开详情展示目标/产物代次、尝试次数与租约到期', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '1'
        ? {
            ...item,
            artifactIndexGeneration: 3,
            attemptCount: 2,
            leaseUntil: '2026-01-01T00:10:00Z',
            targetIndexGeneration: 7,
          }
        : item,
    );
    const wrapper = await mountPanel(rows);

    const detailButton = buttonByText(wrapper, '详情');
    await detailButton?.trigger('click');
    await flushPromises();

    const documentCell = wrapper.find('[data-col="document"]');
    expect(documentCell.text()).toContain(
      'pages.ai.knowledge.compileDetailTargetGeneration',
    );
    expect(documentCell.text()).toContain(
      'pages.ai.knowledge.compileDetailArtifactGeneration',
    );
    expect(documentCell.text()).toContain(
      'pages.ai.knowledge.compileDetailAttemptCount',
    );
    expect(documentCell.text()).toContain(
      'pages.ai.knowledge.compileDetailLeaseUntil',
    );
    expect(documentCell.text()).toContain('7');
    expect(documentCell.text()).toContain('3');
    expect(documentCell.text()).toMatch(/\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}/);
  });
});

describe('compile-panel 未开启状态联动', () => {
  it('未开启时展示成因状态条并可跳转到设置卡', async () => {
    state.health = health({
      compileEnabled: false,
      compileOverridden: true,
    });
    api.aiKnowledgeCompileHealth.mockResolvedValue(state.health);
    const wrapper = mount(CompilePanel, {
      props: { knowledgeId: '77', refreshToken: 0 },
    });
    await flushPromises();

    const strip = wrapper
      .findAll('button')
      .find((button) => button.text().includes('去开启'));
    expect(strip).toBeDefined();
    expect(strip?.text()).toContain('pages.ai.knowledge.compileSourceLibrary');

    await strip?.trigger('click');
    expect(Element.prototype.scrollIntoView).toHaveBeenCalled();
  });

  it('本库跟随全局且全局关闭时说明来源为全局默认', async () => {
    state.health = health({
      compileEnabled: false,
      compileOverridden: false,
      globalCompileEnabled: false,
    });
    api.aiKnowledgeCompileHealth.mockResolvedValue(state.health);
    const wrapper = mount(CompilePanel, {
      props: { knowledgeId: '77', refreshToken: 0 },
    });
    await flushPromises();

    const strip = wrapper
      .findAll('button')
      .find((button) => button.text().includes('去开启'));
    expect(strip?.text()).toContain('pages.ai.knowledge.compileSourceGlobal');
  });

  it('未开启时隐藏行内重编并禁用整库重编', async () => {
    state.health = health({ compileEnabled: false });
    api.aiKnowledgeCompileHealth.mockResolvedValue(state.health);
    const wrapper = mount(CompilePanel, {
      props: { knowledgeId: '77', refreshToken: 0 },
    });
    await flushPromises();

    expect(buttonByText(wrapper, '重新编译')).toBeUndefined();
    expect(
      buttonByText(wrapper, '整库重新编译')?.attributes('disabled'),
    ).toBeDefined();
  });
});

describe('compile-panel 统计筛选', () => {
  it('点击排队统计 chip 只保留排队状态', async () => {
    const rows = health().details.map((item: CompileRow) =>
      item.documentId === '2'
        ? { ...item, errorCode: null, status: 'pending', targetReady: false }
        : item,
    );
    const wrapper = await mountPanel(rows, {
      failedCount: 0,
      pendingCount: 1,
      queuedCount: 1,
    });

    const chips = statChips(wrapper);
    const queuedChip = chips.find((chip) =>
      chip.text().includes('pages.ai.knowledge.compileSummaryQueued'),
    );
    await queuedChip?.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.table-row')).toHaveLength(1);
    expect(wrapper.find('[data-col="status"]').text()).toContain(
      'pages.ai.knowledge.compileStatusPending',
    );
  });

  it('点击失败统计 chip 只保留失败状态', async () => {
    const wrapper = await mountPanel();
    const chips = statChips(wrapper);
    const failedChip = chips.find((chip) =>
      chip.text().includes('pages.ai.knowledge.compileSummaryFailed'),
    );
    await failedChip?.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.table-row')).toHaveLength(1);
    expect(wrapper.find('[data-col="status"]').text()).toContain(
      'pages.ai.knowledge.compileStatusFailed',
    );
  });

  it('展示最后刷新时间', async () => {
    const wrapper = await mountPanel();
    expect(wrapper.text()).toContain('最后刷新');
  });
});

describe('compile-panel 重编结果提示', () => {
  it('后端消息优先展示', async () => {
    api.aiKnowledgeRecompile.mockResolvedValue({
      accepted: true,
      acceptedCount: 3,
      coalescedCount: 0,
      message: '已登记 3 篇文档编译任务',
      status: 'accepted',
    });
    const wrapper = await mountPanel();
    const rebuild = buttonByText(
      wrapper,
      '整库重新编译',
    );

    await rebuild?.trigger('click');
    await flushPromises();

    const antd = (await import('antdv-next')) as any;
    expect(antd.message.success).toHaveBeenCalledWith(
      '已登记 3 篇文档编译任务',
    );
  });

  it('无消息时按 accepted/coalesced 数量走 i18n', async () => {
    api.aiKnowledgeRecompile.mockResolvedValue({
      accepted: true,
      acceptedCount: 2,
      coalescedCount: 1,
      message: '',
      status: 'accepted',
    });
    const wrapper = await mountPanel();
    const rebuild = buttonByText(
      wrapper,
      '整库重新编译',
    );

    await rebuild?.trigger('click');
    await flushPromises();

    const antd = (await import('antdv-next')) as any;
    expect(antd.message.success).toHaveBeenCalledWith(
      'pages.ai.knowledge.compileRebuildAcceptedCoalesced',
    );
  });

  it('入队被拒绝时提示无需重编', async () => {
    api.aiKnowledgeRecompile.mockResolvedValue({
      accepted: false,
      acceptedCount: 0,
      coalescedCount: 0,
      message: '',
      status: 'disabled',
    });
    const wrapper = await mountPanel();
    const rebuild = buttonByText(
      wrapper,
      '整库重新编译',
    );

    await rebuild?.trigger('click');
    await flushPromises();

    const antd = (await import('antdv-next')) as any;
    expect(antd.message.warning).toHaveBeenCalledWith(
      'pages.ai.knowledge.compileRebuildSkipped',
    );
  });
});

describe('compile-panel 激活生命周期', () => {
  it('KeepAlive 首次挂载只请求一次健康数据', async () => {
    state.health = health();
    api.aiKnowledgeCompileHealth.mockResolvedValue(state.health);
    const Host = defineComponent({
      setup() {
        const active = ref(true);
        return () =>
          h(
            KeepAlive,
            null,
            active.value
              ? [h(CompilePanel, { knowledgeId: '77', refreshToken: 0 })]
              : [],
          );
      },
    });
    const wrapper = mount(Host);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(1);
    wrapper.unmount();
  });
});
