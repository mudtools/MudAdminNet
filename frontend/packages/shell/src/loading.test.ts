/* eslint-disable vue/one-component-per-file -- 测试集中定义轻量加载组件替身。 */
import type { App, Directive } from 'vue';

import { createApp, h, nextTick, ref, withDirectives } from 'vue';

import { unmountGlobalLoading } from '@mud/foundation';
import { Loading, registerLoadingDirective, Spinner } from '@mud/ui/loading';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const apps: ReturnType<typeof createApp>[] = [];

function captureDirectives() {
  const directives = new Map<string, Directive>();
  const app = {
    directive: (name: string, directive: Directive) => {
      directives.set(name, directive);
    },
  } as unknown as App;
  registerLoadingDirective(app);
  return directives;
}

function mountLoadingDirective(initialSpinning = true) {
  const directive = captureDirectives().get('loading');
  if (!directive) throw new Error('未注册 loading 指令');
  const spinning = ref(initialSpinning);
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        withDirectives(h('div', { class: 'loading-target' }, '业务内容'), [
          [directive, spinning.value],
        ]);
    },
  });
  app.mount(root);
  apps.push(app);
  const target = root.querySelector<HTMLElement>('.loading-target');
  if (!target) throw new Error('未渲染 loading 容器');
  return { app, spinning, target };
}

function mountLoadingComponent(
  component: typeof Loading | typeof Spinner,
  props: Record<string, unknown>,
  slots: Record<string, () => unknown> = {},
) {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () => h(component, props, slots);
    },
  });
  app.mount(root);
  apps.push(app);
  return root;
}

function dispatchTransitionEnd(target: Element, propertyName: string) {
  const event = new Event('transitionend', { bubbles: true });
  Object.defineProperty(event, 'propertyName', { value: propertyName });
  target.dispatchEvent(event);
}

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  document
    .querySelectorAll('style#spinner-parent--relative')
    .forEach((style) => {
      style.remove();
    });
  document.body.replaceChildren();
  vi.useRealTimers();
});

describe('loading 指令', () => {
  it('true/false 切换可见性，卸载时清理遮罩与相对定位类', async () => {
    const { app, spinning, target } = mountLoadingDirective();
    const overlay = target.querySelector<HTMLElement>('.bg-overlay-content');
    if (!overlay) throw new Error('未渲染 loading 遮罩');

    expect(target.classList.contains('spinner-parent--relative')).toBe(true);
    expect(overlay.classList.contains('invisible')).toBe(true);

    await vi.advanceTimersByTimeAsync(50);
    await nextTick();
    expect(overlay.classList.contains('invisible')).toBe(false);

    spinning.value = false;
    await nextTick();
    await nextTick();
    expect(overlay.classList.contains('invisible')).toBe(true);

    spinning.value = true;
    await nextTick();
    await nextTick();
    await vi.advanceTimersByTimeAsync(50);
    await nextTick();
    expect(overlay.classList.contains('invisible')).toBe(false);

    app.unmount();
    apps.pop();
    expect(target.classList.contains('spinner-parent--relative')).toBe(false);
    expect(target.querySelector('.bg-overlay-content')).toBeNull();
  });

  it('支持自定义 loading 名称并禁用 spinning 注册', () => {
    const directive = vi.fn();
    registerLoadingDirective({ directive } as unknown as App, {
      loading: 'busy',
      spinning: false,
    });

    expect(directive).toHaveBeenCalledTimes(1);
    expect(directive).toHaveBeenCalledWith('busy', expect.any(Object));
    expect(
      document.head.querySelector('style#spinner-parent--relative')
        ?.textContent,
    ).toContain('position: relative !important');
  });
});

describe('loading 组件', () => {
  it('Loading 保留内容、文案与自定义图标插槽', async () => {
    const root = mountLoadingComponent(
      Loading,
      { minLoadingTime: 10, spinning: true, text: '加载中' },
      {
        default: () => h('p', '业务内容'),
        icon: () => h('span', { 'data-custom-icon': 'true' }, '图标'),
      },
    );

    expect(root.textContent).toContain('业务内容');
    expect(root.textContent).toContain('加载中');
    expect(root.querySelector('[data-custom-icon]')).toBeNull();
    expect(
      root
        .querySelector('.bg-overlay-content')
        ?.classList.contains('invisible'),
    ).toBe(true);

    await vi.advanceTimersByTimeAsync(10);
    await nextTick();
    expect(root.querySelector('[data-custom-icon]')).not.toBeNull();
    expect(
      root
        .querySelector('.bg-overlay-content')
        ?.classList.contains('invisible'),
    ).toBe(false);
  });

  it('Spinner 保留默认插槽并转发 loading 参数', async () => {
    const root = mountLoadingComponent(
      Spinner,
      { minLoadingTime: 20, spinning: true },
      { default: () => h('p', '业务内容') },
    );

    expect(root.textContent).toContain('业务内容');
    expect(root.querySelector('.ant-spin')).toBeNull();

    await vi.advanceTimersByTimeAsync(20);
    await nextTick();
    expect(root.querySelector('.ant-spin')).not.toBeNull();
  });
});

describe('unmountGlobalLoading', () => {
  it('仅响应遮罩自身的 opacity 过渡，并一并移除注入 loading 节点', () => {
    const overlay = document.createElement('div');
    overlay.id = '__app-loading__';
    const injectedChild = document.createElement('div');
    injectedChild.dataset.appLoading = 'inject-child';
    const injectedOutside = document.createElement('div');
    injectedOutside.dataset.appLoading = 'inject-outside';
    overlay.append(injectedChild);
    document.body.append(overlay, injectedOutside);

    unmountGlobalLoading();
    expect(overlay.classList.contains('hidden')).toBe(true);
    expect(overlay.style.opacity).toBe('0');
    expect(overlay.style.pointerEvents).toBe('none');
    expect(overlay.isConnected).toBe(true);

    dispatchTransitionEnd(injectedChild, 'opacity');
    dispatchTransitionEnd(overlay, 'transform');
    expect(overlay.isConnected).toBe(true);
    expect(injectedChild.isConnected).toBe(true);
    expect(injectedOutside.isConnected).toBe(true);

    dispatchTransitionEnd(overlay, 'opacity');
    expect(overlay.isConnected).toBe(false);
    expect(injectedChild.isConnected).toBe(false);
    expect(injectedOutside.isConnected).toBe(false);
  });

  it('过渡事件未触发时按兜底计时移除遮罩', () => {
    const overlay = document.createElement('div');
    overlay.id = '__app-loading__';
    document.body.append(overlay);

    unmountGlobalLoading();
    expect(overlay.isConnected).toBe(true);

    vi.advanceTimersByTime(1000);
    expect(overlay.isConnected).toBe(false);
  });

  it('没有首屏遮罩时安全返回', () => {
    expect(() => unmountGlobalLoading()).not.toThrow();
  });
});
