import type { SelectorSource } from '@mud/selectors';

import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { clearSelectorCache } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import SelectorDialog from '../selector-dialog.vue';
import SelectorField from '../selector-field.vue';

vi.mock('@mud/core/preferences', () => ({
  usePreferences: () => ({ globalEscapeShortcutKey: { value: true } }),
}));

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': {} },
  missingWarn: false,
});

function makeSource(overrides: Partial<SelectorSource> = {}): SelectorSource {
  return {
    id: 'fake',
    async resolve(keys) {
      return keys.map((key) => ({ key, label: `name-${key}` }));
    },
    async search() {
      return { rows: [], total: 0 };
    },
    ...overrides,
  };
}

function mountField(props: Record<string, unknown> = {}) {
  return mount(SelectorField, {
    global: { plugins: [i18n] },
    props: { source: makeSource(), ...props },
  });
}

/** 触发器是只读 Input，`allow-clear` 会额外渲染清除图标 */
function inputValue(wrapper: ReturnType<typeof mountField>) {
  return (wrapper.find('input').element as HTMLInputElement).value;
}

function isReadonly(wrapper: ReturnType<typeof mountField>) {
  return wrapper.find('input').attributes('readonly') !== undefined;
}

beforeEach(() => {
  clearSelectorCache();
});

describe('SelectorField 回显', () => {
  it('只有 ID 时先渲染 ID，水合后渲染名称', async () => {
    const wrapper = mountField({ modelValue: '9' });
    expect(inputValue(wrapper)).toBe('9');

    await flushPromises();
    expect(inputValue(wrapper)).toBe('name-9');
    expect(isReadonly(wrapper)).toBe(true);
  });

  it('多值按顺序拼接名称展示', async () => {
    const wrapper = mountField({ mode: 'multiple', modelValue: ['9', '8'] });
    await flushPromises();

    expect(inputValue(wrapper)).toBe('name-9, name-8');
  });

  it('水合失败时保持 ID 展示，不阻断使用', async () => {
    const wrapper = mountField({
      modelValue: '9',
      source: makeSource({
        async resolve() {
          throw new Error('服务不可用');
        },
      }),
    });
    await flushPromises();

    expect(inputValue(wrapper)).toBe('9');
    expect(isReadonly(wrapper)).toBe(true);
  });

  it('清除后按模式抛出空值', async () => {
    const wrapper = mountField({ mode: 'multiple', modelValue: ['9'] });
    await flushPromises();

    await wrapper.find('.anticon-close-circle').trigger('click');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([[]]);
  });
});

describe('SelectorField 降级', () => {
  it('数据源声明不可用时直接渲染为可输入的 ID 框', async () => {
    const wrapper = mountField({
      mode: 'multiple',
      source: makeSource({ available: () => false }),
    });

    expect(isReadonly(wrapper)).toBe(false);

    await wrapper.find('input').setValue('a, b');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([['a', 'b']]);
  });

  it('运行期降级后切到 ID 输入', async () => {
    const wrapper = mountField({ modelValue: '9' });
    await flushPromises();
    expect(isReadonly(wrapper)).toBe(true);

    wrapper.findComponent(SelectorDialog).vm.$emit('degrade');
    await flushPromises();

    expect(isReadonly(wrapper)).toBe(false);
    expect(inputValue(wrapper)).toBe('9');
  });

  it('切换数据源后丢弃旧数据源迟到的水合结果', async () => {
    let resolveOld!: (items: { key: string; label: string }[]) => void;
    const oldResolve = vi.fn(
      () =>
        new Promise<{ key: string; label: string }[]>((innerResolve) => {
          resolveOld = innerResolve;
        }),
    );
    const newResolve = vi.fn(async (keys: string[]) =>
      keys.map((key) => ({ key, label: `新来源-${key}` })),
    );
    const wrapper = mountField({
      modelValue: '9',
      source: makeSource({ resolve: oldResolve }),
    });
    await wrapper.setProps({
      source: makeSource({ id: 'new-source', resolve: newResolve }),
    });
    await flushPromises();

    expect(newResolve).toHaveBeenCalledWith(['9']);
    expect(inputValue(wrapper)).toBe('新来源-9');

    // 旧数据源迟到返回不得覆盖新名称
    resolveOld([{ key: '9', label: '旧名称' }]);
    await flushPromises();
    expect(inputValue(wrapper)).toBe('新来源-9');
  });
});
