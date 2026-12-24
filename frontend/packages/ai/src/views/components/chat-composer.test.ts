import { shallowMount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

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
