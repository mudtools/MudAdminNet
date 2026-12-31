import type {
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '@mud/selectors';

import { createApp, defineComponent, h, nextTick, ref } from 'vue';

import { clearSelectorCache } from '@mud/selectors';
import {
  afterEach,
  beforeAll,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from 'vitest';

// IntersectionObserver 必须在 SelectorSheet 模块求值 canObserve 前替换，
// 因此组件改为动态导入；回调由测试手动触发以模拟“哨兵进入视口”
const hoisted = vi.hoisted(() => ({
  callbacks: [] as ((entries: { isIntersecting: boolean }[]) => void)[],
  observed: [] as (HTMLElement | null)[],
}));

vi.stubGlobal(
  'IntersectionObserver',
  class MockIntersectionObserver {
    constructor(callback: (entries: { isIntersecting: boolean }[]) => void) {
      hoisted.callbacks.push(callback);
    }

    disconnect() {}

    observe(target: HTMLElement | null) {
      hoisted.observed.push(target);
    }
  },
);

type SelectorSheetComponent =
  (typeof import('@/components/SelectorSheet.vue'))['default'];

let SelectorSheet: SelectorSheetComponent;

vi.mock('@/adapters/mobile-ui', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string) =>
    defineComponent({
      name,
      setup(_: unknown, { slots }: any) {
        return () => h('div', slots.default?.());
      },
    });
  return {
    Button: passthrough('Button'),
    Icon: passthrough('Icon'),
    Loading: passthrough('Loading'),
  };
});

vi.mock('@/components/MudSheet.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: ['modelValue', 'title'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'sheet' }, slots.default?.());
      },
    }),
  };
});

vi.mock('@/components/MudSearchBar.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: ['modelValue', 'placeholder'],
      emits: ['search', 'update:modelValue'],
      setup(_: unknown, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) =>
              emit(
                'update:modelValue',
                (event.target as HTMLInputElement).value,
              ),
          });
      },
    }),
  };
});

vi.mock('@/components/MudEmptyState.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: ['description', 'title'],
      setup(props: any) {
        return () =>
          h('div', { class: 'empty' }, `${props.title}/${props.description}`);
      },
    }),
  };
});

interface FakeSheetSource extends SelectorSource {
  calls: SelectorQuery[];
  resolveCalls: string[][];
}

function fakeSource(
  pages: Record<number, SelectorPage>,
  overrides: Partial<SelectorSource> = {},
): FakeSheetSource {
  const source: FakeSheetSource = {
    calls: [],
    id: 'sheet-fake',
    resolveCalls: [],
    async groups() {
      return [{ key: 'g1', label: '部门A' }];
    },
    async resolve(keys) {
      source.resolveCalls.push([...keys]);
      return keys.map((key) => ({ key, label: `已选${key}` }));
    },
    async search(query) {
      source.calls.push({ ...query });
      return pages[query.pageNum] ?? { rows: [], total: 0 };
    },
    ...overrides,
  };
  return source;
}

const apps: ReturnType<typeof createApp>[] = [];
const roots: HTMLElement[] = [];

function mountSheet(
  source: SelectorSource,
  props: Record<string, unknown> = {},
) {
  const root = document.createElement('div');
  document.body.append(root);
  roots.push(root);
  const app = createApp(SelectorSheet, {
    modelValue: true,
    source,
    ...props,
  });
  app.config.globalProperties.$t = (key: string) => key;
  app.mount(root);
  apps.push(app);
  return root;
}

async function settle(times = 8) {
  for (let index = 0; index < times; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function requireElement<T extends Element>(
  value: null | T | undefined,
  name: string,
): T {
  if (!value) throw new Error(`缺少元素：${name}`);
  return value;
}

beforeAll(async () => {
  ({ default: SelectorSheet } = await import('@/components/SelectorSheet.vue'));
});

beforeEach(() => {
  clearSelectorCache();
});

afterEach(() => {
  while (apps.length > 0) {
    apps.pop()?.unmount();
  }
  while (roots.length > 0) {
    roots.pop()?.remove();
  }
});

describe('移动端选择抽屉', () => {
  it('打开即按首屏检索，并水合初始已选 key', async () => {
    const source = fakeSource({
      1: { rows: [{ key: '1', label: '张三' }], total: 1 },
    });
    const root = mountSheet(source, { initialKeys: ['9'] });
    await settle();

    expect(source.calls).toHaveLength(1);
    expect(source.calls[0]?.pageNum).toBe(1);
    expect(source.resolveCalls).toEqual([['9']]);
    expect(root.textContent).toContain('张三');
  });

  it('单选点击即回传并关闭', async () => {
    const source = fakeSource({
      1: { rows: [{ key: '1', label: '张三' }], total: 1 },
    });
    let finished: [unknown[], string[]] | undefined;
    const root = mountSheet(source, {
      mode: 'single',
      onFinish: (items: unknown[], keys: string[]) => {
        finished = [items, keys];
      },
    });
    await settle();

    const item = root.querySelector('.selector-sheet__item');
    expect(item).not.toBeNull();
    requireElement(item, '选项').dispatchEvent(new Event('click'));
    await settle();

    if (!finished) throw new Error('未收到 finish 回传');
    expect(finished[0]).toEqual([{ key: '1', label: '张三' }]);
    expect(finished[1]).toEqual(['1']);
  });

  it('多选累计后点完成回传全部已选', async () => {
    const source = fakeSource({
      1: {
        rows: [
          { key: '1', label: '张三' },
          { key: '2', label: '李四' },
        ],
        total: 2,
      },
    });
    let finished: [unknown[], string[]] | undefined;
    const root = mountSheet(source, {
      mode: 'multiple',
      onFinish: (items: unknown[], keys: string[]) => {
        finished = [items, keys];
      },
    });
    await settle();

    const items = root.querySelectorAll('.selector-sheet__item');
    expect(items).toHaveLength(2);
    requireElement(items[0], '选项一').dispatchEvent(new Event('click'));
    requireElement(items[1], '选项二').dispatchEvent(new Event('click'));
    await settle();

    const done = root.querySelector('.selector-sheet__done');
    expect(done).not.toBeNull();
    const doneButton = requireElement(done, '完成按钮');
    expect(doneButton.textContent).toContain('（2）');
    doneButton.dispatchEvent(new Event('click'));
    await settle();

    if (!finished) throw new Error('未收到 finish 回传');
    expect(finished[0]).toEqual([
      { key: '1', label: '张三' },
      { key: '2', label: '李四' },
    ]);
    expect(finished[1]).toEqual(['1', '2']);
  });

  it('检索失败给出错误与重试入口', async () => {
    const source = fakeSource({}, {});
    source.search = vi.fn(async () => {
      throw new Error('网络异常');
    }) as unknown as SelectorSource['search'];
    const root = mountSheet(source);
    await settle();

    expect(root.textContent).toContain('网络异常');
    expect(root.textContent).toContain('selector.retry');
  });

  it('空结果显示空态', async () => {
    const source = fakeSource({ 1: { rows: [], total: 0 } });
    const root = mountSheet(source);
    await settle();

    expect(root.querySelector('.empty')).not.toBeNull();
  });

  it('哨兵进入视口时追加下一页而非替换', async () => {
    const source = fakeSource({
      1: { rows: [{ key: '1', label: '张三' }], total: 3 },
      2: {
        rows: [
          { key: '2', label: '李四' },
          { key: '3', label: '王五' },
        ],
        total: 3,
      },
    });
    const root = mountSheet(source, { pageSize: 2 });
    await settle();

    expect(source.calls.map((call) => call.pageNum)).toEqual([1]);
    expect(root.querySelectorAll('.selector-sheet__item')).toHaveLength(1);
    // 观察器应在 sentinel 渲染后挂上（回归修复 open 期间元素未出现的竞态）
    expect(hoisted.observed.length).toBeGreaterThan(0);

    const callback = hoisted.callbacks.at(-1);
    if (!callback) throw new Error('缺少 IntersectionObserver 回调');
    callback([{ isIntersecting: true }]);
    await settle();

    expect(source.calls.map((call) => call.pageNum)).toEqual([1, 2]);
    expect(root.querySelectorAll('.selector-sheet__item')).toHaveLength(3);
  });

  it('多选达到上限后禁用未选项，仍允许取消已选项', async () => {
    const source = fakeSource({
      1: {
        rows: [
          { key: '1', label: '张三' },
          { key: '2', label: '李四' },
        ],
        total: 2,
      },
    });
    const root = mountSheet(source, { maxSelect: 1 });
    await settle();

    requireElement(
      root.querySelector<HTMLButtonElement>('.selector-sheet__item'),
      '选项一',
    ).dispatchEvent(new Event('click'));
    await settle();

    const second = root.querySelectorAll<HTMLButtonElement>(
      '.selector-sheet__item',
    )[1];
    expect(second?.disabled).toBe(true);
    requireElement(second, '选项二').dispatchEvent(new Event('click'));
    await settle();
    expect(root.querySelector('.selector-sheet__done')?.textContent).toContain(
      '（1）',
    );
  });

  it('数据源变化后重建 store 并按新数据源重新查询', async () => {
    const sourceA = fakeSource({
      1: { rows: [{ key: 'a', label: '旧数据源' }], total: 1 },
    });
    const sourceB = fakeSource({
      1: { rows: [{ key: 'b', label: '新数据源' }], total: 1 },
    });
    const currentSource = ref(sourceA);
    const root = document.createElement('div');
    document.body.append(root);
    roots.push(root);
    const Wrapper = defineComponent({
      setup() {
        return () =>
          h(SelectorSheet, {
            modelValue: true,
            source: currentSource.value,
          });
      },
    });
    const app = createApp(Wrapper);
    app.config.globalProperties.$t = (key: string) => key;
    app.mount(root);
    apps.push(app);
    await settle();

    expect(root.textContent).toContain('旧数据源');
    currentSource.value = sourceB;
    await settle();

    expect(sourceB.calls).toHaveLength(1);
    expect(root.textContent).toContain('新数据源');
    expect(root.textContent).not.toContain('旧数据源');
  });

  it('打开请求在途时关闭，不再补做已选水合', async () => {
    let resolveSearch!: (page: SelectorPage) => void;
    const source = fakeSource({});
    source.search = vi.fn(
      () =>
        new Promise<SelectorPage>((resolve) => {
          resolveSearch = resolve;
        }),
    );
    const modelValue = ref(true);
    const root = document.createElement('div');
    document.body.append(root);
    roots.push(root);
    const Wrapper = defineComponent({
      setup() {
        return () =>
          h(SelectorSheet, {
            initialKeys: ['9'],
            modelValue: modelValue.value,
            source,
          });
      },
    });
    const app = createApp(Wrapper);
    app.config.globalProperties.$t = (key: string) => key;
    app.mount(root);
    apps.push(app);
    await settle(1);

    modelValue.value = false;
    await nextTick();
    resolveSearch({ rows: [], total: 0 });
    await settle();

    expect(source.resolveCalls).toEqual([]);
  });
});
