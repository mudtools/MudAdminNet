import type { AiChatCitation } from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import ChatCitations from '../chat-citations.vue';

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

function mountCitations(citations: AiChatCitation[]) {
  return mount(ChatCitations, {
    global: { stubs: { HighlightedSnippet: true } },
    props: { citations },
  });
}

describe('ChatCitations 引用来源列表', () => {
  it('保留与正文一致的来源编号，同文档归并到同一卡片', () => {
    const wrapper = mountCitations([
      makeCitation({ chunkId: 'c1', chunkNo: 1, documentId: 'd1' }),
      makeCitation({
        chunkId: 'c2',
        chunkNo: 2,
        documentId: 'd2',
        fileName: '手册.txt',
      }),
      makeCitation({ chunkId: 'c3', chunkNo: 3, documentId: 'd1' }),
    ]);

    expect(wrapper.text()).toContain('引用来源 · 3 处');
    expect(wrapper.findAll('section')).toHaveLength(2);
    expect(wrapper.text()).toContain('制度.txt');
    expect(wrapper.text()).toContain('手册.txt');
    // 编号按原始下标（1 基）保留，不因过滤或分组丢号
    const badges = wrapper
      .findAll('button')
      .filter((button) => button.text().startsWith('['));
    expect(badges.map((button) => button.text())).toEqual([
      '[1]',
      '[3]',
      '[2]',
    ]);
  });

  it('超过默认条数时折叠，展开后可查看并触发来源编号回跳', async () => {
    const citations = Array.from({ length: 4 }, (_, index) =>
      makeCitation({
        chunkId: `c${index + 1}`,
        chunkNo: index + 1,
        documentId: `d${index + 1}`,
        fileName: `文档${index + 1}.txt`,
      }),
    );
    const wrapper = mountCitations(citations);

    expect(wrapper.findAll('section')).toHaveLength(3);
    expect(wrapper.text()).toContain('展开全部 4 处');

    await wrapper
      .findAll('button')
      .find((button) => button.text().includes('展开全部'))
      ?.trigger('click');
    expect(wrapper.findAll('section')).toHaveLength(4);

    await wrapper
      .findAll('button')
      .find((button) => button.text() === '[4]')
      ?.trigger('click');
    expect(wrapper.emitted('locate')?.[0]).toEqual([4]);
  });

  it('点击片段区域打开对应引用详情', async () => {
    const citation = makeCitation();
    const wrapper = mountCitations([citation]);

    await wrapper
      .findAll('button')
      .find((button) => button.attributes('title') === citation.snippet)
      ?.trigger('click');
    expect(wrapper.emitted('open')?.[0]).toEqual([citation]);
  });
});
