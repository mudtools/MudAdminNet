import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ProofreadPager from '../proofread-pager.vue';

const tKey = vi.hoisted(() => (key: string) => key);
vi.mock('@mud/ui/locales', () => ({ useI18n: () => ({ t: tKey }) }));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Button: {
      name: 'Button',
      props: ['disabled', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { slots, emit }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled ? true : undefined,
              onClick: () => emit('click'),
            },
            [slots.icon?.() ?? null, slots.default?.() ?? null],
          );
      },
    },
    InputNumber: {
      name: 'InputNumber',
      props: ['disabled', 'max', 'min', 'size', 'value'],
      emits: ['press-enter', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            class: 'goto-input',
            defaultValue: props.value ?? '',
            onInput: (event: Event) =>
              emit(
                'update:value',
                Number((event.target as HTMLInputElement).value),
              ),
            onKeydown: (event: KeyboardEvent) => {
              if (event.key === 'Enter') {
                emit('press-enter');
              }
            },
          });
      },
    },
  };
});

function pagerProps(overrides: Record<string, unknown> = {}) {
  return {
    props: {
      page: 3,
      pageCount: 10,
      lowConfidencePages: [],
      modifiedPages: [],
      reviewedPages: [],
      ...overrides,
    },
  };
}

describe('ProofreadPager', () => {
  it('上一页与下一页向父级发出目标页', async () => {
    const wrapper = mount(ProofreadPager, pagerProps());
    const [prev, next] = wrapper.findAll('button');
    if (!prev || !next) {
      throw new Error('翻页按钮未渲染');
    }

    await prev.trigger('click');
    await next.trigger('click');

    expect(wrapper.emitted('change')).toEqual([[2], [4]]);
  });

  it('首页与末页禁用翻页按钮', () => {
    const first = mount(ProofreadPager, pagerProps({ page: 1 }));
    expect(first.findAll('button')[0]?.attributes('disabled')).toBeDefined();

    const last = mount(ProofreadPager, pagerProps({ page: 10 }));
    expect(last.findAll('button')[1]?.attributes('disabled')).toBeDefined();
  });

  it('审阅按钮右置并随已阅集合切换图标与文案', async () => {
    const wrapper = mount(ProofreadPager, pagerProps({ reviewedPages: [3] }));

    const reviewButton = wrapper.find('button.ml-auto');
    expect(reviewButton.exists()).toBe(true);
    expect(reviewButton.text()).toContain(
      'pages.ai.knowledge.proofread.reviewed',
    );
    expect(wrapper.findComponent({ name: 'CheckCircleFilled' }).exists()).toBe(
      true,
    );

    await reviewButton.trigger('click');
    expect(wrapper.emitted('toggleReviewed')).toEqual([[false]]);

    await wrapper.setProps({ reviewedPages: [] });
    const idleButton = wrapper.find('button.ml-auto');
    expect(idleButton.text()).toContain(
      'pages.ai.knowledge.proofread.markReviewed',
    );
    expect(wrapper.findComponent({ name: 'CheckOutlined' }).exists()).toBe(
      true,
    );
  });

  it('跳页输入越界值会被收敛到页码范围内', async () => {
    const wrapper = mount(ProofreadPager, pagerProps());

    const input = wrapper.find('input.goto-input');
    await input.setValue(99);
    await input.trigger('keydown', { key: 'Enter' });

    expect(wrapper.emitted('change')).toEqual([[10]]);
  });
});
