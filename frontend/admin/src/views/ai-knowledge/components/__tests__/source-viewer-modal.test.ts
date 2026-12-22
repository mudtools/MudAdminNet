import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SourceViewerModal from '../source-viewer-modal.vue';

const api = vi.hoisted(() => ({ aiKnowledgeDownload: vi.fn() }));
const loadErrors = vi.hoisted(() => [] as unknown[]);
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/utils/download', () => ({
  downloadFileFromBlob: vi.fn(),
}));

// 查看器本体在 @mud/ai，这里只验证 admin 适配器的字节/下载接线
vi.mock('@mud/ai/views', async () => {
  const { h } = await import('vue');
  return {
    CitationSourceViewer: {
      name: 'CitationSourceViewer',
      props: ['download', 'fileName', 'focus', 'loadBlob', 'open'],
      setup(props: any, { emit }: any) {
        return () =>
          h('div', { class: 'viewer-stub' }, [
            h('span', { class: 'viewer-file' }, props.fileName),
            h('button', {
              class: 'do-load',
              onClick: () =>
                props.loadBlob().catch((error: unknown) => {
                  loadErrors.push(error);
                }),
            }),
            h('button', {
              class: 'do-download',
              onClick: () => props.download?.(),
            }),
            h(
              'button',
              {
                class: 'do-close',
                onClick: () => emit('update:open', false),
              },
              '关闭',
            ),
          ]);
      },
    },
  };
});

const knowledgeId = 'k1';
const documentId = 100;

function mountViewer(props: Record<string, unknown> = {}) {
  return mount(SourceViewerModal, {
    props: {
      documentId,
      fileName: 'a.txt',
      focus: { endPosition: 8, page: null, startPosition: 4 },
      knowledgeId,
      open: true,
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  loadErrors.length = 0;
  api.aiKnowledgeDownload.mockResolvedValue(new Blob(['bytes']));
});

describe('召回工作台原文视图适配器', () => {
  it('把文件名/定位信息透传给共享查看器，字节读取保持惰性', async () => {
    const wrapper = mountViewer();
    await flushPromises();

    expect(wrapper.find('.viewer-file').text()).toBe('a.txt');
    expect(api.aiKnowledgeDownload).not.toHaveBeenCalled();
  });

  it('loadBlob 走知识库下载接口', async () => {
    const wrapper = mountViewer();
    await flushPromises();

    await wrapper.find('.do-load').trigger('click');
    await flushPromises();
    expect(api.aiKnowledgeDownload).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
    );
  });

  it('download 走既有下载工具并带上文件名', async () => {
    const { downloadFileFromBlob } = await import('@/utils/download');
    const wrapper = mountViewer();
    await flushPromises();

    await wrapper.find('.do-download').trigger('click');
    await flushPromises();
    expect(downloadFileFromBlob).toHaveBeenCalledWith({
      fileName: 'a.txt',
      source: expect.any(Blob),
    });
  });

  it('缺少 documentId 时 loadBlob 明确报错而非静默', async () => {
    const wrapper = mountViewer({ documentId: null });
    await flushPromises();

    await wrapper.find('.do-load').trigger('click');
    await flushPromises();
    expect(loadErrors).toHaveLength(1);
    expect(loadErrors[0]).toBeInstanceOf(Error);
  });

  it('关闭时同步 update:open', async () => {
    const wrapper = mountViewer();
    await flushPromises();

    await wrapper.find('.do-close').trigger('click');
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
