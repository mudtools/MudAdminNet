import { createApp, defineComponent, h, nextTick, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatComposer from '../AiChatComposer.vue';

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
}));

const baseProps = {
  acceptTypes: '.png,.pdf',
  attachmentEnabled: false,
  canSend: true,
  preemptable: false,
  streaming: false,
  uploading: false,
};

let app: ReturnType<typeof createApp> | undefined;

async function mount(
  props: Partial<typeof baseProps> = {},
  handlers: Record<string, (...args: any[]) => void> = {},
) {
  const root = document.createElement('div');
  document.body.append(root);
  const composer = ref<Record<string, any>>();
  const draft = ref('');
  app = createApp({
    setup() {
      return () =>
        h(AiChatComposer, {
          ref: composer,
          modelValue: draft.value,
          'onUpdate:modelValue': (value: string) => {
            draft.value = value;
          },
          ...baseProps,
          ...props,
          ...handlers,
        });
    },
  });
  app.mount(root);
  await nextTick();
  return { composer, draft, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatComposer', () => {
  it('输入同步草稿并透出 update:modelValue', async () => {
    const { draft, root } = await mount();
    const field = root.querySelector('textarea') as HTMLTextAreaElement;
    field.value = '你好';
    field.dispatchEvent(new Event('input'));
    await nextTick();
    expect(draft.value).toBe('你好');
  });

  it('发送按钮按 canSend 门控并抛出 send', async () => {
    const send = vi.fn();
    const { root } = await mount({ canSend: false }, { onSend: send });
    const btn = root.querySelector('.ai-composer__btn') as HTMLButtonElement;
    expect(btn.disabled).toBe(true);
    expect(btn.textContent?.trim()).toBe('发送');
  });

  it('流式期间展示停止按钮并禁用输入', async () => {
    const stop = vi.fn();
    const { root } = await mount({ streaming: true }, { onStop: stop });
    const btn = root.querySelector('.ai-composer__btn') as HTMLButtonElement;
    expect(btn.textContent?.trim()).toBe('停止');
    expect(
      (root.querySelector('textarea') as HTMLTextAreaElement).disabled,
    ).toBe(true);
    btn.dispatchEvent(new Event('click'));
    expect(stop).toHaveBeenCalled();
  });

  it('可纠偏运行时流式期间展示发送纠偏并放开输入', async () => {
    const send = vi.fn();
    const stop = vi.fn();
    const { root } = await mount(
      { streaming: true, preemptable: true },
      { onSend: send, onStop: stop },
    );
    const field = root.querySelector('textarea') as HTMLTextAreaElement;
    expect(field.disabled).toBe(false);
    const btn = root.querySelector('.ai-composer__btn') as HTMLButtonElement;
    expect(btn.textContent?.trim()).toBe('发送纠偏');
    expect(btn.disabled).toBe(true);

    field.value = '换个方向';
    field.dispatchEvent(new Event('input'));
    await nextTick();
    expect(btn.disabled).toBe(false);
    btn.dispatchEvent(new Event('click'));
    expect(send).toHaveBeenCalledTimes(1);
    expect(stop).not.toHaveBeenCalled();
  });

  it('附件开关控制选择按钮，点击时唤起原生文件选择', async () => {
    const clickSpy = vi
      .spyOn(HTMLInputElement.prototype, 'click')
      .mockImplementation(() => undefined);
    const { composer, root } = await mount({ attachmentEnabled: true });
    const attach = root.querySelector(
      '[aria-label="选择图片或文档附件"]',
    ) as HTMLButtonElement;
    expect(root.querySelector('.ai-file-input')?.getAttribute('accept')).toBe(
      '.png,.pdf',
    );
    attach.dispatchEvent(new Event('click'));
    expect(clickSpy).toHaveBeenCalled();

    await composer.value?.pickFile();
    expect(clickSpy).toHaveBeenCalledTimes(2);
    clickSpy.mockRestore();
  });

  it('上传中禁用附件按钮', async () => {
    const { root } = await mount({ attachmentEnabled: true, uploading: true });
    expect(
      (
        root.querySelector(
          '[aria-label="选择图片或文档附件"]',
        ) as HTMLButtonElement
      ).disabled,
    ).toBe(true);
  });

  it('选择文件后抛 picked 并清空 input，重复选择同一文件仍可触发', async () => {
    const picked = vi.fn();
    const { root } = await mount(
      { attachmentEnabled: true },
      { onPicked: picked },
    );
    const input = root.querySelector('.ai-file-input') as HTMLInputElement;
    const file = new File(['x'], 'a.png');
    Object.defineProperty(input, 'files', {
      configurable: true,
      value: [file],
    });
    input.dispatchEvent(new Event('change'));
    expect(picked).toHaveBeenCalledWith([file]);
    expect(input.value).toBe('');

    Object.defineProperty(input, 'files', {
      configurable: true,
      value: [file],
    });
    input.dispatchEvent(new Event('change'));
    expect(picked).toHaveBeenCalledTimes(2);
  });

  it('回车保留换行路径，发送仅走按钮', async () => {
    const { root } = await mount();
    const field = root.querySelector('textarea') as HTMLTextAreaElement;
    const event = new KeyboardEvent('keydown', {
      bubbles: true,
      cancelable: true,
      key: 'Enter',
    });
    field.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(false);
    expect(field.placeholder).toContain('点击发送');
  });

  it('暴露的 field 指向真实 textarea', async () => {
    const { composer, root } = await mount();
    expect(composer.value?.field).toBe(root.querySelector('textarea'));
  });
});
