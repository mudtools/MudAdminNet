/* eslint-disable vue/one-component-per-file */
import { createApp, defineComponent, h, ref } from 'vue';

import { describe, expect, it } from 'vitest';

import {
  useForwardPriorityValues,
  usePriorityValue,
  usePriorityValues,
} from '../use-priority-value';

function mountAndRead(options: { prop?: string; slot?: boolean }) {
  let result: unknown;
  let forwarded: Record<string, unknown> | undefined;
  const Child = defineComponent({
    props: {
      title: { default: 'default-prop', type: String },
    },
    setup(props) {
      const state = ref({ title: 'state-value' });
      result = usePriorityValue('title', props, state).value;
      forwarded = useForwardPriorityValues(props, state).value;
      return () => h('div');
    },
  });
  const Parent = defineComponent({
    render: () =>
      h(
        Child,
        options.prop === undefined ? {} : { title: options.prop },
        options.slot ? { title: () => h('span', 'slot-value') } : undefined,
      ),
  });
  const app = createApp(Parent);
  app.mount(document.createElement('div'));
  app.unmount();
  return { forwarded, result };
}

describe('usePriorityValue', () => {
  it('按 插槽 > attrs/props > state 的优先级取值', () => {
    expect(mountAndRead({ prop: 'parent-value' }).result).toBe(
      'parent-value',
    );
    expect(mountAndRead({}).result).toBe('state-value');
    expect(typeof mountAndRead({ slot: true }).result).toBe('function');
  });

  it('批量与透传版本返回相同优先级结果', () => {
    const mounted = mountAndRead({ prop: 'parent-value' });
    expect(mounted.forwarded).toEqual({ title: 'parent-value' });
  });

  it('批量接口为每个 props 键返回 computed ref', () => {
    let values: Record<string, { value: unknown }> | undefined;
    const Child = defineComponent({
      props: { a: { default: 1, type: Number } },
      setup(props) {
        const result = usePriorityValues(props, ref({ a: 2 }));
        values = result as unknown as Record<string, { value: unknown }>;
        return () => h('div');
      },
    });
    const app = createApp({ render: () => h(Child) });
    app.mount(document.createElement('div'));
    app.unmount();
    expect(values?.a?.value).toBe(2);
  });
});
