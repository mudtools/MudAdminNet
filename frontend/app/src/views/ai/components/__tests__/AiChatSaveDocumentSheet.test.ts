import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatSaveDocumentSheet from '../AiChatSaveDocumentSheet.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
  Popup: defineComponent({
    props: ['show'],
    setup(props: { show: boolean }, { slots }) {
      return () =>
        props.show ? h('div', { class: 'popup' }, slots.default?.()) : null;
    },
  }),
}));

let app: ReturnType<typeof createApp> | undefined;

function mount(
  props: {
    busy?: boolean;
    format?: 'docx' | 'xlsx';
    tableCount?: number;
    title?: string;
  } = {},
) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = {
    submit: vi.fn(),
    updateFormat: vi.fn(),
    updateTitle: vi.fn(),
  };
  app = createApp({
    render: () =>
      h(AiChatSaveDocumentSheet, {
        busy: props.busy ?? false,
        format: props.format ?? 'docx',
        modelValue: true,
        tableCount: props.tableCount ?? 0,
        title: props.title ?? '',
        onSubmit: events.submit,
        'onUpdate:format': events.updateFormat,
        'onUpdate:title': events.updateTitle,
      }),
  });
  app.mount(root);
  return { events, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatSaveDocumentSheet', () => {
  it('无表格时禁用 Excel 并提示不支持', () => {
    const { root } = mount({ tableCount: 0 });
    expect(root.querySelector('.ai-save__hint')?.textContent).toBe(
      '本条回答中没有表格，暂不支持导出 Excel。',
    );
    const [, excel] = [
      ...root.querySelectorAll('.ai-save__format'),
    ] as HTMLButtonElement[];
    expect(must(excel).disabled).toBe(true);
  });

  it('有表格时提示工作表数量，点击格式抛更新', () => {
    const { events, root } = mount({ format: 'docx', tableCount: 2 });
    expect(root.querySelector('.ai-save__hint')?.textContent).toBe(
      '检测到 2 个表格，导出 Excel 时每个表格一个工作表。',
    );
    must(root.querySelectorAll('.ai-save__format')[1]).dispatchEvent(
      new Event('click'),
    );
    expect(events.updateFormat).toHaveBeenCalledWith('xlsx');
  });

  it('标题输入抛更新；空标题或忙碌时禁用提交', () => {
    const { events, root } = mount({ title: '台账' });
    const input = root.querySelector('.ai-save__input') as HTMLInputElement;
    input.value = '新标题';
    input.dispatchEvent(new Event('input'));
    expect(events.updateTitle).toHaveBeenCalledWith('新标题');

    const submit = root.querySelector('.ai-save__submit') as HTMLButtonElement;
    expect(submit.disabled).toBe(false);
    expect(submit.textContent?.trim()).toBe('保存为草稿');
    submit.dispatchEvent(new Event('click'));
    expect(events.submit).toHaveBeenCalled();

    const second = mount({ busy: true, title: '' });
    const disabled = second.root.querySelector(
      '.ai-save__submit',
    ) as HTMLButtonElement;
    expect(disabled.disabled).toBe(true);
    expect(disabled.textContent?.trim()).toBe('保存中…');
  });
});
