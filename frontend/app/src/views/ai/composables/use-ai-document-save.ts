import type { ID } from '@mud/contracts';
import type { AiApi, AiChatBubble } from '@mud/core/ai';
import type { MarkdownTable } from '@mud/markdown';

import { computed, ref } from 'vue';

import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { deriveDocumentTitle } from '@mud/core/ai';

export const SAVE_DOCUMENT_PERMISSION = 'document:document:upload';

/** 会话权限查询（只用到 hasPermission，避免依赖具体全局 store） */
export interface AiSessionPermissions {
  hasPermission(code: string): boolean;
}

export interface AiDocumentSaveDeps {
  askOpenDocument: (documentId: ID, title: string) => Promise<void>;
  ensureOnline: () => boolean;
  network?: { online: boolean };
}

/**
 * AI 回答「保存为文档」：弹窗状态、标题/格式/正文、表格抽取与提交。
 *
 * 表格抽取与 Markdown 渲染共用 `@mud/markdown` 的异步 chunk；
 * 抽取失败只清空表格，docx 仍可保存。
 */
export function useAiDocumentSave(
  api: AiApi,
  session: AiSessionPermissions,
  deps: AiDocumentSaveDeps,
) {
  const saveOpen = ref(false);
  const saveBusy = ref(false);
  const saveTitle = ref('');
  const saveFormat = ref<'docx' | 'xlsx'>('docx');
  const saveMarkdown = ref('');
  const saveTables = ref<MarkdownTable[]>([]);
  const canSaveDocument = computed(() =>
    session.hasPermission(SAVE_DOCUMENT_PERMISSION),
  );

  /**
   * 表格抽取与 Markdown 渲染共用同一个异步 chunk：
   * 静态引入会把 markdown-it 打进对话页首包，这里改为打开保存弹层时才加载。
   */
  async function loadTableExtractor() {
    const module = await import('@mud/markdown');
    return module.extractMarkdownTables;
  }

  async function openSaveDocument(bubble: AiChatBubble) {
    if (!bubble.content.trim()) {
      return;
    }
    saveMarkdown.value = bubble.content;
    saveTitle.value = deriveDocumentTitle(bubble.content);
    saveFormat.value = 'docx';
    saveTables.value = [];
    saveOpen.value = true;
    try {
      const extract = await loadTableExtractor();
      saveTables.value = extract(bubble.content);
    } catch {
      // 表格抽取失败只影响 xlsx 选项，docx 仍可保存
      saveTables.value = [];
    }
  }

  async function submitSaveDocument() {
    const title = saveTitle.value.trim();
    if (!title || saveBusy.value) {
      return;
    }
    if (!deps.ensureOnline()) {
      return;
    }
    saveBusy.value = true;
    try {
      const isExcel = saveFormat.value === 'xlsx';
      const documentId = await api.generateDocument({
        categoryId: 0,
        format: saveFormat.value,
        markdown: isExcel ? undefined : saveMarkdown.value,
        tables: isExcel ? saveTables.value : undefined,
        tagIds: [],
        title,
      });
      saveOpen.value = false;
      await deps.askOpenDocument(documentId, t('pages.app.ai.save.saved'));
    } catch (caught) {
      showToast({
        message: errorMessage(caught, deps.network?.online ?? true),
        type: 'fail',
      });
    } finally {
      saveBusy.value = false;
    }
  }

  return {
    SAVE_DOCUMENT_PERMISSION,
    canSaveDocument,
    saveOpen,
    saveBusy,
    saveTitle,
    saveFormat,
    saveMarkdown,
    saveTables,
    openSaveDocument,
    submitSaveDocument,
  };
}
