import type { AiChatBubble } from '@mud/core/ai';

import type { MarkdownTable } from '../../markdown-tables';
import type { AiDialogPlatform } from '../../types';

import { ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiDialogSave } from '../composables/use-ai-dialog-save';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
}));

vi.mock('antdv-next', () => ({ message: messageMock }));

function createPlatform(overrides: Record<string, unknown> = {}) {
  return {
    api: {
      generateDocument: vi.fn(async () => 1),
    },
    hasPermission: () => true,
    ...overrides,
  } as unknown as AiDialogPlatform;
}

function createMessages() {
  return ref<AiChatBubble[]>([
    {
      content: '# 标题\n正文内容',
      id: 'm1',
      role: 'assistant',
    } as unknown as AiChatBubble,
    {
      content: '   ',
      id: 'm2',
      role: 'assistant',
    } as unknown as AiChatBubble,
  ]);
}

const table = { headers: ['列'], rows: [['值']] } as unknown as MarkdownTable;

describe('use-ai-dialog-save', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('文档上传权限决定是否可保存', () => {
    const allowed = useAiDialogSave(createPlatform(), ref([]));
    expect(allowed.canSaveDocument.value).toBe(true);

    const denied = useAiDialogSave(
      createPlatform({ hasPermission: () => false }),
      ref([]),
    );
    expect(denied.canSaveDocument.value).toBe(false);
  });

  it('无内容的消息不打开保存弹窗；有内容时带入标题与正文', () => {
    const save = useAiDialogSave(createPlatform(), createMessages());

    save.handleSaveAsDocument('missing');
    expect(save.saveDialogOpen.value).toBe(false);

    save.handleSaveAsDocument('m2');
    expect(save.saveDialogOpen.value).toBe(false);

    save.handleSaveAsDocument('m1');
    expect(save.saveDialogOpen.value).toBe(true);
    expect(save.saveDialogMarkdown.value).toContain('# 标题');
    expect(save.saveDialogTitle.value.length).toBeGreaterThan(0);
  });

  it('docx 提交走正文，不带表格', async () => {
    const platform = createPlatform();
    const save = useAiDialogSave(platform, createMessages());
    save.handleSaveAsDocument('m1');

    await save.handleConfirmSaveDocument({
      format: 'docx',
      tables: [table],
      title: '自定义标题',
    });

    expect(platform.api.generateDocument).toHaveBeenCalledWith({
      categoryId: 0,
      format: 'docx',
      markdown: '# 标题\n正文内容',
      tables: undefined,
      tagIds: [],
      title: '自定义标题',
    });
    expect(save.saveDialogOpen.value).toBe(false);
    expect(messageMock.success).toHaveBeenCalledWith('已保存为文档（ID：1）');
  });

  it('xlsx 提交走表格，不带正文', async () => {
    const platform = createPlatform();
    const save = useAiDialogSave(platform, createMessages());

    await save.handleConfirmSaveDocument({
      format: 'xlsx',
      tables: [table],
      title: '表格',
    });

    const payload = must(
      vi.mocked(platform.api.generateDocument).mock.calls[0],
    )[0];
    expect(payload.format).toBe('xlsx');
    expect(payload.tables).toEqual([table]);
    expect(payload.markdown).toBeUndefined();
  });

  it('并发提交被忙标记拦下，仅发一次请求', async () => {
    let release!: (value: number) => void;
    const pending = new Promise<number>((resolve) => {
      release = resolve;
    });
    const platform = createPlatform();
    platform.api.generateDocument = vi.fn(() => pending);
    const save = useAiDialogSave(platform, createMessages());

    const first = save.handleConfirmSaveDocument({
      format: 'docx',
      tables: [],
      title: 't',
    });
    const second = save.handleConfirmSaveDocument({
      format: 'docx',
      tables: [],
      title: 't',
    });
    release(2);
    await Promise.all([first, second]);

    expect(platform.api.generateDocument).toHaveBeenCalledTimes(1);
    expect(save.saveDialogBusy.value).toBe(false);
  });

  it('失败时保留弹窗并提示错误；提供文档中心入口时用节点消息', async () => {
    const platform = createPlatform();
    platform.api.generateDocument = vi.fn(async () => {
      throw new Error('boom');
    });
    const save = useAiDialogSave(platform, createMessages());
    save.handleSaveAsDocument('m1');
    await save.handleConfirmSaveDocument({
      format: 'docx',
      tables: [],
      title: 't',
    });
    expect(messageMock.error).toHaveBeenCalledWith('boom');
    expect(save.saveDialogOpen.value).toBe(true);

    const withCenter = createPlatform({
      openDocumentCenter: vi.fn(),
    });
    const saveWithCenter = useAiDialogSave(withCenter, createMessages());
    await saveWithCenter.handleConfirmSaveDocument({
      format: 'docx',
      tables: [],
      title: 't',
    });
    const arg = messageMock.success.mock.calls.at(-1)?.[0] as {
      content: { children: unknown[] };
    };
    expect(arg).toHaveProperty('content');
    expect(arg.content.children.length).toBeGreaterThan(0);
  });
});
