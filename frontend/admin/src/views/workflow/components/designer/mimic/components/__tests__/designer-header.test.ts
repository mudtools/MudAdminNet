import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import DesignerHeader from '../DesignerHeader.vue';

vi.mock('../VersionSelect.vue', () => ({
  default: defineComponent({
    name: 'VersionSelectStub',
    props: { canCopy: Boolean, currentId: null, flowCode: String },
    emits: ['compare', 'copy', 'select'],
    setup: () => () => h('div'),
  }),
}));

vi.mock('antdv-next', () => {
  const props = {
    danger: Boolean,
    disabled: Boolean,
    loading: Boolean,
    size: String,
    type: { type: String, default: 'default' },
  };
  const Slot = (name: string, slotName: string) =>
    defineComponent({
      name,
      props,
      setup(_, { slots }) {
        return () => h('div', {}, slots[slotName]?.());
      },
    });
  return {
    Button: defineComponent({
      name: 'AntButtonStub',
      props,
      emits: ['click'],
      setup(_, { emit, slots }) {
        return () =>
          h(
            'span',
            { class: 'stub-button', onClick: () => emit('click') },
            slots.default?.(),
          );
      },
    }),
    Input: defineComponent({
      name: 'AntInputStub',
      props,
      emits: ['update:value'],
      setup: () => () => h('input'),
    }),
    Popover: Slot('AntPopoverStub', 'content'),
    Tag: Slot('AntTagStub', 'default'),
    Tooltip: Slot('AntTooltipStub', 'default'),
  };
});

function buttons(view: ReturnType<typeof mount>) {
  return view.findAllComponents({ name: 'AntButtonStub' });
}

/** 主操作按钮带 primary-action 类名，与「更多」收纳内容区分。 */
function primaryButtons(view: ReturnType<typeof mount>) {
  return view.findAll('.primary-action');
}

function buttonByText(view: ReturnType<typeof mount>, text: string) {
  const button = buttons(view).find((item) => item.text().includes(text));
  if (!button) throw new Error(`找不到「${text}」按钮`);
  return button;
}

describe('DesignerHeader', () => {
  it('桌面端主操作区只保留预览/发布/保存与「更多」入口', () => {
    const view = mount(DesignerHeader, {
      props: {
        canEdit: true,
        canPublish: true,
        canUndo: true,
        canRedo: true,
        currentId: '1',
        issues: [],
        showOutline: true,
      },
    });
    // 预览 / 发布 / 保存 = 3 个主操作，低频动作全部收进「更多」
    expect(primaryButtons(view)).toHaveLength(3);
    const texts = primaryButtons(view)
      .map((item) => item.text())
      .join('|');
    expect(texts).toContain('预览');
    expect(texts).toContain('发布');
    expect(texts).toContain('保存');
    expect(buttonByText(view, '模拟运行').exists()).toBe(true);
    // 「版本」收进「更多」，桌面端也必须保留版本切换入口
    expect(view.findComponent({ name: 'VersionSelectStub' }).exists()).toBe(
      true,
    );
  });

  it('「更多」收纳撤销/重做/大纲/模拟/下载并可触发事件', async () => {
    const view = mount(DesignerHeader, {
      props: {
        canRedo: true,
        canUndo: true,
        canPublish: true,
        canEdit: true,
        currentId: '1',
        showOutline: true,
      },
    });
    await buttonByText(view, '模拟运行').trigger('click');
    expect(view.emitted('simulate')).toHaveLength(1);
    await buttonByText(view, '下载 JSON').trigger('click');
    expect(view.emitted('downloadJson')).toHaveLength(1);
    await buttonByText(view, '撤销').trigger('click');
    expect(view.emitted('undo')).toHaveLength(1);
    await buttonByText(view, '收起大纲').trigger('click');
    expect(view.emitted('toggleOutline')).toHaveLength(1);
  });

  it('移动端仅保留保存主操作', () => {
    const view = mount(DesignerHeader, { props: { mobile: true } });
    const primary = primaryButtons(view);
    expect(primary).toHaveLength(1);
    expect(primary[0]?.text()).toContain('保存');
  });
});
