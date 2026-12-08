import type {
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '@mud/selectors';

import { createApp, nextTick } from 'vue';

import SelectorSheet from '@/components/SelectorSheet.vue';
import { clearSelectorCache } from '@mud/selectors';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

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
});
