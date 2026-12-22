import type { AiChatCitation } from '@mud/contracts/ai';

import type { AiViewContext } from '../../provider';

import { flushPromises, mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import { AI_VIEW_CONTEXT } from '../../provider';
import ChatCitationModal from '../chat-citation-modal.vue';

function makeCitation(overrides: Partial<AiChatCitation> = {}): AiChatCitation {
  return {
    chunkId: 'c1',
    chunkNo: 7,
    documentId: 'd1',
    fileName: '制度.txt',
    knowledgeId: 'k1',
    knowledgeName: '规章知识库',
    score: 0.8123,
    snippet: '命中片段内容',
    ...overrides,
  };
}

vi.mock('../citation-source-viewer.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'CitationSourceViewer',
      props: ['download', 'fileName', 'focus', 'loadBlob', 'open'],
      setup(props: any) {
        return () =>
          h('div', { class: 'viewer-stub' }, [
            h('span', { class: 'viewer-open' }, String(props.open)),
            h('span', { class: 'viewer-file' }, props.fileName),
          ]);
      },
    },
  };
});

vi.mock('@mud/ui/popup', async () => {
  const { h, ref } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      const isOpen = ref(false);
      const api = {
        close: () => {
          isOpen.value = false;
          options.onOpenChange?.(false);
        },
        open: () => {
          isOpen.value = true;
          options.onOpenChange?.(true);
        },
      };
      const BasicModal = {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(_: any, { slots }: any) {
          return () =>
            isOpen.value
              ? h('section', { class: 'modal' }, [
                  h('header', { class: 'modal-title' }, '引用详情'),
                  slots.default?.(),
                  slots['prepend-footer']?.(),
                ])
              : null;
        },
      };
      return [BasicModal, api];
    },
  };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Alert: {
      name: 'Alert',
      props: ['message', 'type'],
      setup(props: any) {
        return () => h('div', { class: 'alert-stub' }, props.message);
      },
    },
    Button: {
      name: 'Button',
      props: ['loading', 'size', 'type'],
      emits: ['click'],
      setup(_: any, { slots, emit }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    message: { error: vi.fn(), success: vi.fn() },
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { h } = await import('vue');
  return {
    IconifyIcon: (_: any, { slots }: any) => h('i', {}, slots?.default?.()),
  };
});

function mountModal(
  citation: AiChatCitation | null,
  context: Partial<AiViewContext>,
) {
  return mount(ChatCitationModal, {
    global: {
      provide: {
        [AI_VIEW_CONTEXT]: {
          canDownloadCitation: () => true,
          confirm: async () => true,
          ...context,
        },
      },
    },
    props: { citation, open: true },
  });
}

describe('引用详情', () => {
  it('平台未注入原文读取能力时隐藏「查看原文」', async () => {
    const wrapper = mountModal(makeCitation(), {});
    await flushPromises();

    expect(wrapper.text()).not.toContain('查看原文');
  });

  it('注入 loadCitationBlob 后展示入口，点击打开查看器并关闭详情', async () => {
    const loadCitationBlob = vi.fn(async () => new Blob(['x']));
    const wrapper = mountModal(makeCitation(), { loadCitationBlob });
    await flushPromises();

    const button = wrapper
      .findAll('button')
      .find((node) => node.text().includes('查看原文'));
    if (!button) {
      throw new Error('缺少期望的按钮');
    }

    await button.trigger('click');
    await flushPromises();

    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
    expect(wrapper.find('.viewer-open').text()).toBe('true');
    expect(wrapper.find('.viewer-file').text()).toBe('制度.txt');
  });

  it('位置信息按统一口径格式化展示', async () => {
    const wrapper = mountModal(
      makeCitation({
        endPosition: 10,
        heading: '第三章',
        page: 3,
        startPosition: 5,
      }),
      {},
    );
    await flushPromises();

    expect(wrapper.text()).toContain('第 3 页 · 区间 5–10 · 第三章');
    expect(wrapper.text()).toContain('0.8123');
  });
});
