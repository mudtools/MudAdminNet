import { mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { describe, expect, it, vi } from 'vitest';

import IconPicker from '../index.vue';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const globalConfig = { plugins: [i18n] };

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');

  return {
    Input: {
      name: 'Input',
      props: ['disabled', 'placeholder', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h('div', { class: 'input-stub' }, [
            slots.prefix?.(),
            h('input', {
              class: 'input-el',
              disabled: props.disabled,
              placeholder: props.placeholder,
              value: props.value ?? '',
              onInput: (event: any) =>
                emit('update:value', event.target.value as string),
            }),
            slots.suffix?.(),
          ]);
      },
    },
    Popover: {
      name: 'Popover',
      props: ['disabled', 'open', 'placement', 'trigger'],
      emits: ['update:open'],
      setup(_props: any, { slots }: any) {
        // 面板内容常驻渲染，便于断言候选项；真实展开/收起由组件库负责
        return () =>
          h('div', { class: 'popover-stub' }, [
            slots.default?.(),
            h('div', { class: 'popover-content' }, slots.content?.()),
          ]);
      },
    },
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { h } = await import('vue');

  return {
    IconifyIcon: {
      name: 'IconifyIcon',
      props: ['icon'],
      setup(props: any) {
        return () => h('i', { class: 'icon-stub', 'data-icon': props.icon });
      },
    },
    X: {
      setup: () => () => h('span', { class: 'clear-stub' }, 'x'),
    },
  };
});

function iconButtons(wrapper: ReturnType<typeof mount>) {
  return wrapper.findAll('.popover-content button');
}

function mountPicker(props: Record<string, unknown> = {}) {
  return mount(IconPicker, { global: globalConfig, props });
}

describe('图标选择器', () => {
  it('默认展示全部分组与候选图标', () => {
    const wrapper = mountPicker();

    expect(wrapper.findAll('.popover-content').length).toBeGreaterThan(0);
    expect(wrapper.text()).toContain('文件与文档');
    expect(wrapper.text()).toContain('通用与系统');
    expect(iconButtons(wrapper).length).toBeGreaterThan(50);
  });

  it('按名称搜索时只保留匹配图标', async () => {
    const wrapper = mountPicker();

    const search = wrapper.find('.popover-content input.input-el');
    await search.setValue('word');

    const buttons = iconButtons(wrapper);
    expect(buttons).toHaveLength(1);
    expect(buttons[0]?.attributes('title')).toBe('mdi:file-word-outline');
  });

  it('搜索无结果时展示空态', async () => {
    const wrapper = mountPicker();

    await wrapper
      .find('.popover-content input.input-el')
      .setValue('不存在的图标');

    expect(iconButtons(wrapper)).toHaveLength(0);
    expect(wrapper.text()).toContain('没有匹配的图标');
  });

  it('点击图标回传 Iconify 名称', async () => {
    const wrapper = mountPicker({ modelValue: '' });

    await wrapper.find('[title="mdi:file-pdf-box"]').trigger('click');

    expect(wrapper.emitted('update:modelValue')).toEqual([
      ['mdi:file-pdf-box'],
    ]);
  });

  it('再次点击已选图标可取消选择', async () => {
    const wrapper = mountPicker({ modelValue: 'mdi:file-pdf-box' });

    await wrapper.find('[title="mdi:file-pdf-box"]').trigger('click');

    expect(wrapper.emitted('update:modelValue')).toEqual([['']]);
  });

  it('清空按钮回传空值', async () => {
    const wrapper = mountPicker({ modelValue: 'mdi:file-pdf-box' });

    await wrapper.find('.clear-stub').trigger('click');

    expect(wrapper.emitted('update:modelValue')).toEqual([['']]);
  });

  it('把菜单默认值 "#" 视为未设置', () => {
    const wrapper = mountPicker({ modelValue: '#' });

    const trigger = wrapper.findAll('.input-stub')[0];
    expect(trigger?.find('input').attributes('value')).toBe('');
    expect(trigger?.find('.clear-stub').exists()).toBe(false);
    expect(wrapper.find('[data-test="icon-picker-current"]').exists()).toBe(
      false,
    );
  });

  it('候选外的历史图标单列为「当前值」并可取消', async () => {
    const wrapper = mountPicker({ modelValue: 'svg:qq' });

    const trigger = wrapper.findAll('.input-stub')[0];
    expect(trigger?.find('input').attributes('value')).toBe('svg:qq');

    const current = wrapper.find('[data-test="icon-picker-current"]');
    expect(current.exists()).toBe(true);
    await current.find('button').trigger('click');

    expect(wrapper.emitted('update:modelValue')).toEqual([['']]);
  });

  it('候选内的图标不会重复出现在「当前值」分组', () => {
    const wrapper = mountPicker({ modelValue: 'mdi:file-pdf-box' });

    expect(wrapper.find('[data-test="icon-picker-current"]').exists()).toBe(
      false,
    );
  });
});
