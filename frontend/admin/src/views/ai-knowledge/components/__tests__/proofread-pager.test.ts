import type { VNode } from 'vue';

import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import ProofreadPager from '../proofread-pager.vue';

vi.mock('antdv-next', async () => {
  return {
    Pagination: {
      name: 'Pagination',
      props: [
        'current',
        'disabled',
        'itemRender',
        'pageSize',
        'showQuickJumper',
        'size',
        'total',
      ],
      emits: ['change'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            {
              class: 'native-pagination',
              'data-current': String(props.current),
              'data-disabled': String(!!props.disabled),
              'data-page-size': String(props.pageSize),
              'data-quick-jumper': String(
                props.showQuickJumper === '' || !!props.showQuickJumper,
              ),
              'data-total': String(props.total),
            },
            [
              h(
                'button',
                {
                  class: 'pager-prev',
                  onClick: () => emit('change', Math.max(1, props.current - 1)),
                },
                'prev',
              ),
              h(
                'button',
                {
                  class: 'pager-next',
                  onClick: () => emit('change', props.current + 1),
                },
                'next',
              ),
            ],
          );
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
  it('使用 antdv-next 原生 Pagination 并转发当前页与总页数', () => {
    const wrapper = mount(ProofreadPager, pagerProps());
    const pager = wrapper.find('.native-pagination');

    expect(pager.attributes('data-current')).toBe('3');
    expect(pager.attributes('data-total')).toBe('10');
    expect(pager.attributes('data-page-size')).toBe('1');
    expect(pager.attributes('data-quick-jumper')).toBe('true');
  });

  it('翻页时向父级发出目标页', async () => {
    const wrapper = mount(ProofreadPager, pagerProps());

    await wrapper.find('.pager-prev').trigger('click');
    await wrapper.find('.pager-next').trigger('click');

    expect(wrapper.emitted('change')).toEqual([[2], [4]]);
  });

  it('禁用状态透传给原生分页组件', () => {
    const wrapper = mount(ProofreadPager, pagerProps({ disabled: true }));

    expect(wrapper.find('.native-pagination').attributes('data-disabled')).toBe(
      'true',
    );
  });

  it('页码标记按已阅 / 已改 / 低置信着色，已阅优先', () => {
    const wrapper = mount(
      ProofreadPager,
      pagerProps({
        lowConfidencePages: [2],
        modifiedPages: [3],
        reviewedPages: [3, 4],
      }),
    );
    const renderPager = wrapper
      .findComponent({ name: 'Pagination' })
      .props('itemRender') as (
      page: number,
      type: string,
      element: VNode,
    ) => VNode;
    const element = h('a', 'page');

    expect(
      (renderPager(2, 'page', element).props as { class?: string }).class,
    ).toContain('is-red');
    // 已修改与已阅重叠时，已阅优先
    expect(
      (renderPager(3, 'page', element).props as { class?: string }).class,
    ).toContain('is-green');
    expect(
      (renderPager(4, 'page', element).props as { class?: string }).class,
    ).toContain('is-green');
    expect(renderPager(5, 'page', element)).toBe(element);
    expect(renderPager(1, 'prev', element)).toBe(element);
  });
});
