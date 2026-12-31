import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import SchedulerInstancesPage from '../index.vue';

vi.mock('@/components', () => ({
  Page: {
    setup:
      (_: unknown, { slots }: { slots: Record<string, () => unknown> }) =>
      () =>
        h('main', null, slots.default?.() as never),
  },
}));

vi.mock('../../components/instance-table.vue', () => ({
  default: {
    name: 'InstanceTable',
    setup: () => () => h('div', { 'data-test': 'instances' }),
  },
}));

describe('调度实例页', () => {
  it('渲染实例注册表', async () => {
    const wrapper = mount(SchedulerInstancesPage);
    await flushPromises();

    expect(wrapper.find('[data-test="instances"]').exists()).toBe(true);
  });
});
