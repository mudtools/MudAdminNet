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
  counts: {
    pageIndexRows?: number;
    structureNodes?: number;
    wikiEntries?: number;
  };
  documentId: string;
  fileName: string;
  stage?: null | string;
  startedAtUtc?: null | string;
  status: string;
};

function health(overrides: Record<string, unknown> = {}) {
  return {
    compileEnabled: true,
    compileOverridden: false,
    documentCount: 2,
    failedCount: 0,
    globalCompileEnabled: true,
    knowledgeId: '77',
    pendingCount: 1,
    readyCount: 1,
    skippedCount: 0,
    details: [
      {
        counts: { pageIndexRows: 3, structureNodes: 2, wikiEntries: 1 },
        documentId: '1',
        fileName: '制度原文.pdf',
        startedAtUtc: '2026-01-01T00:00:00Z',
        status: 'ready',
      },
      {
        counts: { pageIndexRows: 0, structureNodes: 0, wikiEntries: 0 },
        documentId: '2',
        fileName: '待编译.pdf',
        startedAtUtc: '2026-01-01T00:00:00Z',
        status: 'pending',
      },
    ],
    ...overrides,
  } as any;
}

async function mountPanel(rows = health().details) {
  state.health = health({ details: rows });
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

describe('compile-panel 编译中自动轮询', () => {
  it('存在编译中文档时按间隔刷新健康数据', async () => {
    const rows = health().details.map((row: CompileRow) =>
      row.status === 'pending'
        ? { ...row, stage: 'wiki', status: 'compiling' }
        : row,
    );
    await mountPanel(rows);
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(5000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBeGreaterThan(
      baseline,
    );
  });

  it('无编译中文档时不启动轮询', async () => {
    await mountPanel();
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBe(baseline);
  });

  it('卸载后停止轮询', async () => {
    const rows = health().details.map((row: CompileRow) =>
      row.status === 'pending'
        ? { ...row, stage: 'tree', status: 'compiling' }
        : row,
    );
    const wrapper = await mountPanel(rows);
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;
    wrapper.unmount();

    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth.mock.calls.length).toBe(baseline);
  });
});

describe('compile-panel 进度与产物入口', () => {
  it('阶段列渲染文案与耗时', async () => {
    const rows = health().details.map((row: CompileRow) =>
      row.documentId === '1' ? { ...row, stage: 'wiki' } : row,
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
    const rows = health().details.map((row: CompileRow) => ({
      ...row,
      counts: { pageIndexRows: 0, structureNodes: 0, wikiEntries: 0 },
    }));
    const wrapper = await mountPanel(rows);

    expect(buttonByText(wrapper, '查看产物')).toBeUndefined();
  });

  it('开启编译时展示行内重编入口', async () => {
    const wrapper = await mountPanel();

    expect(buttonByText(wrapper, '重新编译')).toBeDefined();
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
  it('点击状态统计 chip 只保留对应状态', async () => {
    const wrapper = await mountPanel();

    const chips = statChips(wrapper);
    await chips[1]?.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.table-row')).toHaveLength(1);
    expect(wrapper.find('[data-col="status"]').text()).toContain(
      'pages.ai.knowledge.compileStatusPending',
    );

    await chips[0]?.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.table-row')).toHaveLength(2);
  });

  it('展示最后刷新时间', async () => {
    const wrapper = await mountPanel();

    expect(wrapper.text()).toContain('最后刷新');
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
