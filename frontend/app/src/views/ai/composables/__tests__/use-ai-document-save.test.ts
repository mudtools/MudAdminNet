import { createApp } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  SAVE_DOCUMENT_PERMISSION,
  useAiDocumentSave,
} from '../use-ai-document-save';

const mocks = vi.hoisted(() => ({
  extract: vi.fn(),
  generate: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({ showToast: mocks.toast }));

vi.mock('@mud/core/ai', () => ({
  deriveDocumentTitle: (content: string) =>
    content.split('\n')[0]?.slice(0, 30) || 'AI 生成文档',
}));

vi.mock('@mud/markdown', () => ({
  extractMarkdownTables: mocks.extract,
}));

type SaveFlow = ReturnType<typeof useAiDocumentSave>;

let app: ReturnType<typeof createApp> | undefined;

function mount(run: (flow: SaveFlow) => unknown, permission = true) {
  let flow!: SaveFlow;
  let ready: Promise<unknown> | undefined;
  const root = document.createElement('div');
  document.body.append(root);
  const askOpenDocument = vi.fn(async () => undefined);
  const ensureOnline = vi.fn(() => true);
  app = createApp({
    setup() {
      flow = useAiDocumentSave(
        { generateDocument: mocks.generate } as never,
        {
          hasPermission: (code: string) =>
            code === SAVE_DOCUMENT_PERMISSION && permission,
        },
        { askOpenDocument, ensureOnline, network: { online: true } },
      );
      ready = run(flow) as Promise<unknown> | undefined;
    },
    render: () => null,
  });
  app.mount(root);
  return { get: () => flow, askOpenDocument, ready };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useAiDocumentSave', () => {
  it('无上传权限时不展示保存入口', () => {
    const { get } = mount(() => undefined, false);
    expect(get().canSaveDocument.value).toBe(false);
  });

  it('打开保存弹层时推导标题并抽取表格', async () => {
    mocks.extract.mockReturnValueOnce([{ name: '表1' }]);
    const { get, ready } = mount((flow) => {
      return flow.openSaveDocument({
        content: '# 标题\n| A |\n| - |\n| 1 |',
      } as never);
    });
    await ready;
    expect(get().saveOpen.value).toBe(true);
    expect(get().saveTables.value).toEqual([{ name: '表1' }]);
    expect(get().saveTitle.value).toBe('# 标题');
    expect(get().saveFormat.value).toBe('docx');
  });

  it('表格抽取失败只清空表格，不影响 docx 保存', async () => {
    mocks.extract.mockImplementationOnce(() => {
      throw new Error('解析失败');
    });
    const { get, ready } = mount((flow) => {
      return flow.openSaveDocument({ content: '没有表格' } as never);
    });
    await ready;
    expect(get().saveOpen.value).toBe(true);
    expect(get().saveTables.value).toEqual([]);
  });

  it('空内容不打开弹层', () => {
    const { get } = mount((flow) => {
      void flow.openSaveDocument({ content: '   ' } as never);
    });
    expect(get().saveOpen.value).toBe(false);
  });

  it('按 docx 提交原文 Markdown', async () => {
    mocks.extract.mockReturnValue([]);
    mocks.generate.mockResolvedValueOnce(12);
    const { get, askOpenDocument, ready } = mount((flow) => {
      return flow.openSaveDocument({ content: '# 标题\n正文' } as never);
    });
    await ready;
    await get().submitSaveDocument();
    expect(mocks.generate).toHaveBeenCalledWith({
      categoryId: 0,
      format: 'docx',
      markdown: '# 标题\n正文',
      tables: undefined,
      tagIds: [],
      title: '# 标题',
    });
    expect(askOpenDocument).toHaveBeenCalledWith(12, '已保存为文档');
    expect(get().saveOpen.value).toBe(false);
  });

  it('按 xlsx 提交表格而不带 Markdown', async () => {
    const table = { name: '表1' };
    mocks.extract.mockReturnValueOnce([table]);
    mocks.generate.mockResolvedValueOnce(13);
    const { get, ready } = mount((flow) => {
      return flow.openSaveDocument({
        content: '# 标题\n| A |\n| - |\n| 1 |',
      } as never);
    });
    await ready;
    expect(get().saveTables.value).toHaveLength(1);
    get().saveFormat.value = 'xlsx';
    get().saveTitle.value = '台账';
    await get().submitSaveDocument();
    expect(mocks.generate).toHaveBeenCalledWith({
      categoryId: 0,
      format: 'xlsx',
      markdown: undefined,
      tables: [table],
      tagIds: [],
      title: '台账',
    });
  });

  it('提交失败提示且不关闭弹层', async () => {
    mocks.extract.mockReturnValue([]);
    mocks.generate.mockRejectedValueOnce(new Error('boom'));
    const { get, ready } = mount((flow) => {
      return flow.openSaveDocument({ content: '# 标题' } as never);
    });
    await ready;
    await get().submitSaveDocument();
    expect(mocks.toast).toHaveBeenCalledWith({
      message: '操作失败，请稍后重试。',
      type: 'fail',
    });
    expect(get().saveOpen.value).toBe(true);
    expect(get().saveBusy.value).toBe(false);
  });
});
