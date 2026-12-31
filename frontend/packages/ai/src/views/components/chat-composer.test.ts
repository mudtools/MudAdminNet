import type { AiPendingAttachment } from '@mud/core/ai';

import { mount, shallowMount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ChatComposer from './chat-composer.vue';

function mountComposer(
  props: Partial<{ modelValue: string; streaming: boolean }> = {},
) {
  return shallowMount(ChatComposer, {
    props: {
      attachmentEnabled: true,
      attachments: [],
      canUpload: true,
      modelValue: '',
      preemptable: false,
      streaming: false,
      uploading: false,
      ...props,
    },
  });
}

function mountRealComposer(
  props: Partial<{
    appendable: boolean;
    attachmentEnabled: boolean;
    attachments: AiPendingAttachment[];
    canUpload: boolean;
    modelValue: string;
    preemptable: boolean;
    streaming: boolean;
    uploading: boolean;
  }> = {},
) {
  return mount(ChatComposer, {
    props: {
      attachmentEnabled: true,
      attachments: [],
      canUpload: true,
      modelValue: '',
      preemptable: false,
      streaming: false,
      uploading: false,
      ...props,
    },
  });
}

describe('ChatComposer 发送/停止开关按钮', () => {
  it('非生成态只显示发送按钮：空输入禁用，有内容可点击发送', async () => {
    const wrapper = mountComposer();
    expect(wrapper.find('button[aria-label="停止生成"]').exists()).toBe(false);

    const sendBtn = wrapper.find('button[aria-label="发送消息"]');
    expect(sendBtn.exists()).toBe(true);
    expect(sendBtn.attributes('disabled')).toBeDefined();
    await sendBtn.trigger('click');
    expect(wrapper.emitted('send')).toBeUndefined();

    await wrapper.setProps({ modelValue: '你好' });
    expect(sendBtn.attributes('disabled')).toBeUndefined();
    await sendBtn.trigger('click');
    expect(wrapper.emitted('send')).toHaveLength(1);
  });

  it('生成态只显示停止按钮，点击触发 stop 且不触发 send', async () => {
    const wrapper = mountComposer({ streaming: true, modelValue: '你好' });
    expect(wrapper.find('button[aria-label="发送消息"]').exists()).toBe(false);

    const stopBtn = wrapper.find('button[aria-label="停止生成"]');
    expect(stopBtn.exists()).toBe(true);
    expect(wrapper.text()).toContain('正在生成回复');

    await stopBtn.trigger('click');
    expect(wrapper.emitted('stop')).toHaveLength(1);
    expect(wrapper.emitted('send')).toBeUndefined();
  });
});

describe('ChatComposer 键盘与输入分支', () => {
  it('输入法组合态与 Shift+Enter 不触发发送，普通 Enter 发送', async () => {
    const wrapper = mountRealComposer({ modelValue: '你好' });
    const textarea = wrapper.find('textarea');

    await textarea.trigger('keydown', { isComposing: true, key: 'Enter' });
    expect(wrapper.emitted('send')).toBeUndefined();

    await textarea.trigger('keydown', { key: 'Enter', shiftKey: true });
    expect(wrapper.emitted('send')).toBeUndefined();

    await textarea.trigger('keydown', { key: 'Enter' });
    expect(wrapper.emitted('send')).toHaveLength(1);
  });

  it('交互运行生成中优先提交追加输入，Enter 与按钮都走 append', async () => {
    const wrapper = mountRealComposer({
      appendable: true,
      modelValue: '补充一句',
      streaming: true,
    });
    const appendBtn = wrapper.find('button[aria-label="追加输入"]');
    expect(appendBtn.exists()).toBe(true);
    expect(appendBtn.attributes('disabled')).toBeUndefined();
    expect(wrapper.text()).toContain('生成中，可追加输入');

    await appendBtn.trigger('click');
    await wrapper.find('textarea').trigger('keydown', { key: 'Enter' });

    expect(wrapper.emitted('append')).toHaveLength(2);
    expect(wrapper.emitted('send')).toBeUndefined();
  });

  it('追加输入空文本时按钮禁用且 Enter 不触发 append', async () => {
    const wrapper = mountRealComposer({
      appendable: true,
      modelValue: '   ',
      streaming: true,
    });
    const appendBtn = wrapper.find('button[aria-label="追加输入"]');
    expect(appendBtn.attributes('disabled')).toBeDefined();

    await wrapper.find('textarea').trigger('keydown', { key: 'Enter' });
    expect(wrapper.emitted('append')).toBeUndefined();
  });

  it('Push 运行纠偏：按钮与 Enter 都提交 send，空文本禁用', async () => {
    const wrapper = mountRealComposer({
      modelValue: '纠正方向',
      preemptable: true,
      streaming: true,
    });
    const preemptBtn = wrapper.find('button[aria-label="发送纠偏指令"]');
    expect(preemptBtn.exists()).toBe(true);
    expect(wrapper.text()).toContain('生成中，可输入纠偏指令');

    await preemptBtn.trigger('click');
    await wrapper.find('textarea').trigger('keydown', { key: 'Enter' });
    expect(wrapper.emitted('send')).toHaveLength(2);
    expect(wrapper.emitted('append')).toBeUndefined();

    await wrapper.setProps({ modelValue: '' });
    expect(preemptBtn.attributes('disabled')).toBeDefined();
    await wrapper.find('textarea').trigger('keydown', { key: 'Enter' });
    expect(wrapper.emitted('send')).toHaveLength(2);
  });

  it('仅上传就绪附件也能发送，未就绪附件不构成可发送条件', async () => {
    const ready: AiPendingAttachment = {
      kind: 'image',
      name: 'a.png',
      progress: 100,
      status: 'ready',
      uid: 'u-1',
    };
    const uploading: AiPendingAttachment = {
      kind: 'image',
      name: 'b.png',
      progress: 30,
      status: 'uploading',
      uid: 'u-2',
    };
    const wrapper = mountRealComposer({ attachments: [uploading] });
    const sendBtn = wrapper.find('button[aria-label="发送消息"]');
    expect(sendBtn.attributes('disabled')).toBeDefined();

    await wrapper.setProps({ attachments: [ready] });
    expect(sendBtn.attributes('disabled')).toBeUndefined();
    await sendBtn.trigger('click');
    expect(wrapper.emitted('send')).toHaveLength(1);
  });

  it('选择文件后回传文件列表并重置 input.value，无文件时不触发 files', async () => {
    const wrapper = mountRealComposer();
    const input = wrapper.find('input[type="file"]');
    const file = new File(['x'], 'a.txt', { type: 'text/plain' });

    Object.defineProperty(input.element, 'files', {
      configurable: true,
      value: [file],
    });
    await input.trigger('change');
    expect(wrapper.emitted('files')).toEqual([[[file]]]);
    expect((input.element as HTMLInputElement).value).toBe('');

    Object.defineProperty(input.element, 'files', {
      configurable: true,
      value: [],
    });
    await input.trigger('change');
    expect(wrapper.emitted('files')).toHaveLength(1);
  });

  it('附件按钮在无权限或生成中禁用，否则点击唤起文件选择', async () => {
    const wrapper = mountRealComposer();
    const input = wrapper.find('input[type="file"]');
    const clickSpy = vi.spyOn(input.element as HTMLInputElement, 'click');

    await wrapper.find('button[aria-label="添加附件"]').trigger('click');
    expect(clickSpy).toHaveBeenCalledTimes(1);

    await wrapper.setProps({ canUpload: false });
    expect(
      wrapper.find('button[aria-label="添加附件"]').attributes('disabled'),
    ).toBeDefined();

    await wrapper.setProps({ canUpload: true, streaming: true });
    expect(
      wrapper.find('button[aria-label="添加附件"]').attributes('disabled'),
    ).toBeDefined();
  });
});
