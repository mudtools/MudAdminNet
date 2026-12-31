/* eslint-disable vue/one-component-per-file -- 测试仅替换滚动容器与图标依赖。 */
import type { MenuRecordRaw } from '@mud/stores';

import { createApp, h, nextTick, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import SearchPanel from './search-panel.vue';

const runtime = vi.hoisted(() => ({
  keyHandlers: new Map<string, Set<() => void>>(),
  push: vi.fn(),
  storage: new Map<string, { value: unknown }>(),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: runtime.push }),
}));

vi.mock('@mud/foundation', () => {
  function mapTree<T extends { children?: T[] }>(
    list: T[],
    callback: (item: T) => T,
  ): T[] {
    return list.map((item) => {
      const mapped = callback(item);
      return {
        ...mapped,
        children: item.children?.length
          ? mapTree(item.children, callback)
          : mapped.children,
      };
    });
  }
  function traverseTreeValues<T extends { children?: T[] }>(
    list: T[],
    callback: (item: T) => void,
  ) {
    for (const item of list) {
      callback(item);
      if (item.children?.length) {
        traverseTreeValues(item.children, callback);
      }
    }
  }
  return {
    isHttpUrl: (path: string) => /^https?:\/\//.test(path),
    mapTree,
    traverseTreeValues,
    uniqueByField<T extends Record<string, unknown>>(
      list: T[],
      field: keyof T,
    ) {
      const seen = new Set<unknown>();
      return list.filter((item) => {
        if (seen.has(item[field])) return false;
        seen.add(item[field]);
        return true;
      });
    },
  };
});

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent } = await import('vue');
  return {
    VbenIcon: defineComponent({
      setup: () => () => h('span', { 'aria-hidden': 'true' }),
    }),
    VbenScrollbar: defineComponent({
      setup(_props, { slots }) {
        return () => h('div', slots.default?.());
      },
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent } = await import('vue');
  const Icon = defineComponent({
    setup: () => () => h('span', { 'aria-hidden': 'true' }),
  });
  return { SearchX: Icon, X: Icon };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@vueuse/core', async () => {
  const { onScopeDispose, ref } = await import('vue');
  return {
    onKeyStroke(key: string, handler: () => void) {
      let handlers = runtime.keyHandlers.get(key);
      if (!handlers) {
        handlers = new Set();
        runtime.keyHandlers.set(key, handlers);
      }
      handlers.add(handler);
      const stop = () => handlers?.delete(handler);
      onScopeDispose(stop);
      return stop;
    },
    useEventListener() {},
    useLocalStorage<T>(key: string, initial: T) {
      const existing = runtime.storage.get(key) as undefined | { value: T };
      if (existing) return existing;
      const created = ref(initial);
      runtime.storage.set(key, created as { value: T });
      return created;
    },
    useThrottleFn<T>(fn: T) {
      return fn;
    },
  };
});

function menuItem(name: string, path: string): MenuRecordRaw {
  return { name, path } as MenuRecordRaw;
}

const apps: ReturnType<typeof createApp>[] = [];

function mountPanel(options: { keyword?: string; menus: MenuRecordRaw[] }) {
  const keyword = ref(options.keyword ?? '');
  const menus = ref<MenuRecordRaw[]>(options.menus);
  const close = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        h(SearchPanel, {
          keyword: keyword.value,
          menus: menus.value,
          onClose: close,
        });
    },
  });
  app.mount(root);
  apps.push(app);
  return { close, keyword, menus, root };
}

function dispatchKey(key: string) {
  for (const handler of runtime.keyHandlers.get(key) ?? []) {
    handler();
  }
}

async function search(root: HTMLElement, keyword: string) {
  await nextTick();
  await nextTick();
  expect(root.querySelectorAll('li[data-search-item]').length).toBeGreaterThan(
    0,
  );
  expect(keyword).toBeTruthy();
}

beforeEach(() => {
  runtime.keyHandlers.clear();
  runtime.storage.clear();
  vi.clearAllMocks();
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('SearchPanel', () => {
  it('重复路径只渲染一条，点击导航到对应项', async () => {
    const { root } = mountPanel({
      keyword: 'alpha',
      menus: [
        menuItem('alpha-1', '/dup'),
        menuItem('alpha-2', '/dup'),
        menuItem('alpha-3', '/next'),
      ],
    });
    await nextTick();

    const items = root.querySelectorAll<HTMLElement>('li[data-search-item]');
    expect(items).toHaveLength(2);
    expect(items[0]?.textContent).toContain('alpha-1');

    items[0]?.click();
    await nextTick();
    expect(runtime.push).toHaveBeenCalledWith({
      path: '/dup',
      replace: true,
    });
  });

  it('键盘回车选中当前激活项并导航', async () => {
    mountPanel({
      keyword: 'alpha',
      menus: [
        menuItem('alpha-1', '/dup'),
        menuItem('alpha-2', '/dup'),
        menuItem('alpha-3', '/next'),
      ],
    });
    await nextTick();

    dispatchKey('ArrowDown');
    dispatchKey('Enter');
    await nextTick();

    expect(runtime.push).toHaveBeenCalledWith({
      path: '/next',
      replace: true,
    });
  });

  it('删除指定项只移除对应路径，其他结果保留', async () => {
    const { root } = mountPanel({
      keyword: 'a',
      menus: [menuItem('apple', '/a'), menuItem('banana', '/b')],
    });
    await search(root, 'a');
    await nextTick();
    await nextTick();

    const items = root.querySelectorAll<HTMLElement>('li[data-search-item]');
    expect(items).toHaveLength(2);
    const removeButton = items[0]?.lastElementChild as HTMLElement | null;
    if (!removeButton) throw new Error('未渲染删除按钮');
    removeButton.click();
    await nextTick();

    const remaining = root.querySelectorAll<HTMLElement>(
      'li[data-search-item]',
    );
    expect(remaining).toHaveLength(1);
    expect(remaining[0]?.textContent).toContain('banana');
  });

  it('菜单更新后按新菜单重新建立搜索索引', async () => {
    const { keyword, menus, root } = mountPanel({
      menus: [menuItem('alpha', '/a')],
    });
    keyword.value = 'beta';
    await nextTick();
    expect(root.querySelectorAll('li[data-search-item]')).toHaveLength(0);

    menus.value = [menuItem('alpha', '/a'), menuItem('beta', '/b')];
    await nextTick();
    await nextTick();

    const items = root.querySelectorAll<HTMLElement>('li[data-search-item]');
    expect(items).toHaveLength(1);
    expect(items[0]?.textContent).toContain('beta');
  });

  it('卸载后释放全局按键监听并发送关闭事件', async () => {
    const { close } = mountPanel({
      keyword: 'alpha',
      menus: [menuItem('alpha', '/a')],
    });
    await nextTick();
    expect(runtime.keyHandlers.get('Escape')?.size).toBe(1);

    dispatchKey('Escape');
    expect(close).toHaveBeenCalledTimes(1);

    apps.pop()?.unmount();
    expect(runtime.keyHandlers.get('Escape')?.size ?? 0).toBe(0);
    expect(runtime.keyHandlers.get('Enter')?.size ?? 0).toBe(0);
  });

  it('搜索历史使用固定键并只保存最小字段，不持久化子菜单树', async () => {
    const parentMenu = {
      ...menuItem('parent', '/parent'),
      children: [menuItem('child', '/parent/child')],
    };
    const { root } = mountPanel({
      keyword: 'parent',
      menus: [parentMenu],
    });
    await nextTick();

    const item = root.querySelector<HTMLElement>('li[data-search-item]');
    if (!item) throw new Error('未渲染搜索结果');
    item.click();
    await nextTick();

    const stored = runtime.storage.get('mud:shell:search-history');
    expect(stored).toBeDefined();
    const history = (stored as { value: Record<string, unknown>[] }).value;
    expect(history).toHaveLength(1);
    expect(Object.keys(history[0] ?? {}).sort()).toEqual([
      'icon',
      'name',
      'path',
    ]);
    expect(history[0]).toMatchObject({ name: 'parent', path: '/parent' });
    expect(history[0]).not.toHaveProperty('children');
  });

  it('空关键词关闭后保留搜索历史列表', async () => {
    runtime.storage.set(
      'mud:shell:search-history',
      ref([menuItem('recent', '/recent')]),
    );
    const { root } = mountPanel({ keyword: '', menus: [] });
    await nextTick();
    expect(root.querySelectorAll('li[data-search-item]')).toHaveLength(1);

    dispatchKey('Escape');
    await nextTick();
    expect(root.querySelectorAll('li[data-search-item]')).toHaveLength(1);
  });
});
