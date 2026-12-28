import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import NodePalette from '../NodePalette.vue';

vi.mock('antdv-next', () => {
  const Input = defineComponent({
    name: 'AntInputStub',
    props: { value: { type: String, default: '' } },
    setup(props, { emit, slots }) {
      return () =>
        h('div', [
          slots.prefix?.(),
          h('input', {
            value: props.value,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          }),
        ]);
    },
  });
  const Tooltip = defineComponent({
    name: 'AntTooltipStub',
    setup(_, { slots }) {
      return () => h('span', {}, slots.default?.());
    },
  });
  return { Input, Tooltip };
});

function nodeButtons(view: ReturnType<typeof mount>) {
  return view.findAll('button');
}

async function clickButton(view: ReturnType<typeof mount>, index: number) {
  const button = nodeButtons(view)[index];
  if (!button) throw new Error(`缺少第 ${index} 个按钮`);
  await button.trigger('click');
}

describe('NodePalette', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  it('默认只暴露常用三件套，并提供「更多节点」入口', () => {
    const view = mount(NodePalette);
    // 3 个常用节点 + 1 个展开按钮
    expect(nodeButtons(view)).toHaveLength(4);
    expect(view.text()).toContain('常用');
    expect(view.text()).toContain('展开更多节点');
  });

  it('展开后显示全部九类节点，并可选择高级节点', async () => {
    const view = mount(NodePalette);
    await clickButton(view, 3);
    const buttons = nodeButtons(view);
    // 9 个节点 + 1 个收起按钮
    expect(buttons).toHaveLength(10);
    expect(view.text()).toContain('并行分支');
    expect(view.text()).toContain('规则集');
    // 第 5 个按钮为高级组第二项：并行分支
    await clickButton(view, 4);
    expect(view.emitted('select')?.[0]).toEqual(['parallel']);
  });

  it('搜索忽略折叠态，可直接命中并选择高级节点', async () => {
    const view = mount(NodePalette);
    await view.find('input').setValue('并行');
    const buttons = nodeButtons(view);
    expect(buttons).toHaveLength(1);
    await clickButton(view, 0);
    expect(view.emitted('select')?.[0]).toEqual(['parallel']);
  });

  it('展开状态写入本地存储，重新挂载后保持', async () => {
    const first = mount(NodePalette);
    await clickButton(first, 3);
    const second = mount(NodePalette);
    expect(nodeButtons(second)).toHaveLength(10);
  });
});
