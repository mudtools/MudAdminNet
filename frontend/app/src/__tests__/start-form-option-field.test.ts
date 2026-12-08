import type { MobileApi } from '@/api/client';
import type { StartFormNode } from '@/services/start-form-schema';

import { createApp, nextTick } from 'vue';

import { mobileApiKey } from '@/types/injection';
import StartFormOptionField from '@/views/start/components/StartFormOptionField.vue';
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
      setup() {
        return () => h('input');
      },
    }),
  };
});

vi.mock('@/components/MudEmptyState.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      props: ['description', 'title'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'empty' }, slots.default?.());
      },
    }),
  };
});

const mocks = vi.hoisted(() => ({
  formHandlerFeedback: vi.fn(),
  formHandlerOptions: vi.fn(),
}));

const mounted: ReturnType<typeof createApp>[] = [];

function handlerNode(overrides: Partial<StartFormNode> = {}): StartFormNode {
  return {
    accept: '',
    control: 'single',
    controlRules: [],
    disabled: false,
    hidden: false,
    info: '',
    key: 'handler',
    kind: 'field',
    multiple: false,
    optionSource: { handlerType: '用户', kind: 'handler' },
    options: [],
    path: 'handler',
    placeholder: '请选择办理人',
    required: false,
    title: '办理人',
    ...overrides,
  } as StartFormNode;
}

function mountField(node: StartFormNode, modelValue: unknown) {
  const root = document.createElement('div');
  document.body.append(root);
  const api = {
    formHandlerFeedback: mocks.formHandlerFeedback,
    formHandlerOptions: mocks.formHandlerOptions,
  } as unknown as MobileApi;
  let emitted: unknown;
  const app = createApp(StartFormOptionField, {
    disabled: false,
    modelValue,
    node,
    'onUpdate:modelValue': (value: unknown) => {
      emitted = value;
    },
  });
  app.provide(mobileApiKey, api);
  app.config.globalProperties.$t = (key: string) => key;
  app.mount(root);
  mounted.push(app);
  return {
    root,
    takeEmitted: () => emitted,
  };
}

async function flush(times = 8) {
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
  vi.clearAllMocks();
  mocks.formHandlerOptions.mockResolvedValue({
    groups: [],
    rows: [
      {
        groupName: '研发',
        handlerCode: 'zhangsan',
        handlerName: '张三',
        storageId: 'zhangsan',
      },
      {
        groupName: '研发',
        handlerCode: 'lisi',
        handlerName: '李四',
        storageId: 'lisi',
      },
    ],
    total: 2,
  });
  mocks.formHandlerFeedback.mockResolvedValue([
    { handlerName: '历史已选', storageId: 'history-1' },
  ]);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('APP 发起表单选项字段（办理人）', () => {
  it('初始值不在选项内时水合名称回显', async () => {
    const { root } = mountField(handlerNode(), 'history-1');
    await flush();

    expect(mocks.formHandlerFeedback).toHaveBeenCalledWith(['history-1']);
    expect(root.textContent).toContain('历史已选');
  });

  it('打开抽屉后按 handler 类型检索，点击即回写单选值', async () => {
    const { root, takeEmitted } = mountField(handlerNode(), undefined);
    await flush();

    requireElement(
      root.querySelector<HTMLButtonElement>('.start-form-options__trigger'),
      '选择触发器',
    ).click();
    await flush();

    expect(mocks.formHandlerOptions).toHaveBeenCalledWith(
      expect.objectContaining({ handlerType: '用户', pageNum: 1 }),
    );
    const items = root.querySelectorAll('.selector-sheet__item');
    expect(items).toHaveLength(2);
    expect(root.textContent).toContain('张三');

    requireElement(items[0], '选项一').dispatchEvent(new Event('click'));
    await flush();
    expect(takeEmitted()).toBe('zhangsan');
  });

  it('多选在抽屉内累计，完成时回写全部 key', async () => {
    const { root, takeEmitted } = mountField(
      handlerNode({ control: 'multi', multiple: true }),
      undefined,
    );
    await flush();

    requireElement(
      root.querySelector<HTMLButtonElement>('.start-form-options__trigger'),
      '选择触发器',
    ).click();
    await flush();

    const items = root.querySelectorAll('.selector-sheet__item');
    requireElement(items[0], '选项一').dispatchEvent(new Event('click'));
    requireElement(items[1], '选项二').dispatchEvent(new Event('click'));
    await flush();

    requireElement(
      root.querySelector<HTMLDivElement>('.selector-sheet__done'),
      '完成按钮',
    ).dispatchEvent(new Event('click'));
    await flush();
    expect(takeEmitted()).toEqual(['zhangsan', 'lisi']);
  });
});
