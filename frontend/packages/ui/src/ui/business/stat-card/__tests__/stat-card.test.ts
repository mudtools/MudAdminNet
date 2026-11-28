import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { StatCard } from '..';

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    VbenCountToAnimator: defineComponent({
      props: {
        endVal: { required: true, type: Number },
        prefix: { default: '', type: String },
        suffix: { default: '', type: String },
      },
      setup(props) {
        return () =>
          h(
            'span',
            { 'data-count-value': true },
            `${props.prefix}${props.endVal}${props.suffix}`,
          );
      },
    }),
  };
});

describe('StatCard', () => {
  it.each(['primary', 'success', 'warning', 'destructive'] as const)(
    '渲染 %s 颜色与图标',
    (color) => {
      const wrapper = mount(StatCard, {
        props: {
          color,
          desc: '较上月',
          icon: 'icon-[lucide--eye]',
          title: '总访问量',
          trend: 12.5,
          value: 89_254,
        },
      });

      expect(wrapper.find(`.flex-center.bg-${color}`).exists()).toBe(true);
      expect(wrapper.find('[class~="icon-[lucide--eye]"]').exists()).toBe(true);
    },
  );

  it('正趋势显示上升图标，负趋势显示下降图标', async () => {
    const wrapper = mount(StatCard, {
      props: {
        desc: '较上月',
        icon: 'icon-[lucide--eye]',
        title: '总访问量',
        trend: 12.5,
        value: 100,
      },
    });

    expect(wrapper.text()).toContain('12.5%');
    expect(
      wrapper.find('[class~="icon-[lucide--trending-up]"]').classes(),
    ).not.toContain('hidden');
    expect(
      wrapper.find('[class~="icon-[lucide--trending-down]"]').classes(),
    ).toContain('hidden');

    await wrapper.setProps({ trend: -3.1 });

    expect(wrapper.text()).toContain('3.1%');
    expect(
      wrapper.find('[class~="icon-[lucide--trending-up]"]').classes(),
    ).toContain('hidden');
    expect(
      wrapper.find('[class~="icon-[lucide--trending-down]"]').classes(),
    ).not.toContain('hidden');
  });

  it('渲染标题、数值、前后缀与描述，趋势可省略', () => {
    const wrapper = mount(StatCard, {
      props: {
        desc: '已发布且在可见范围内',
        icon: 'icon-[lucide--layout-grid]',
        prefix: '¥',
        suffix: ' 笔',
        title: '可见应用',
        value: 1234,
      },
    });

    expect(wrapper.text()).toContain('可见应用');
    expect(wrapper.get('[data-count-value]').text()).toBe('¥1234 笔');
    expect(wrapper.text()).toContain('已发布且在可见范围内');
    expect(wrapper.text()).not.toContain('%');
  });

  it('渲染 action 插槽并保留点击行为', async () => {
    const onClick = vi.fn();
    const wrapper = mount(StatCard, {
      props: {
        desc: '需要处理的流程任务',
        icon: 'icon-[lucide--clipboard-check]',
        title: '我的待办',
        value: 3,
      },
      slots: {
        action: () => h('button', { onClick }, '查看待办'),
      },
    });

    await wrapper.get('button').trigger('click');

    const action = wrapper.get('button').element.parentElement;
    const contentRow = action?.previousElementSibling;
    expect(action?.classList.contains('border-t')).toBe(true);
    expect(contentRow?.classList.contains('flex')).toBe(true);
    expect(action?.parentElement).toBe(contentRow?.parentElement);
    expect(action?.parentElement?.classList.contains('card-box')).toBe(true);
    expect(onClick).toHaveBeenCalledOnce();
  });
});
