import type { AiChatBubble } from '@mud/core/ai';

/** 更多菜单条目（顺序即渲染顺序：复制引用 / 保存文档 / 重新生成 / 消息详情） */
export type ChatMenuEntry =
  'copy-citation' | 'detail' | 'regenerate' | 'save-document';

export const CHAT_MENU_LABELS: Record<ChatMenuEntry, string> = {
  'copy-citation': '复制引用',
  'save-document': '保存为文档',
  regenerate: '重新生成',
  detail: '查看消息详情',
};

/**
 * 按既有条件计算菜单条目：有引用才可复制引用；有权限且有正文才可保存文档；
 * 仅最后一条助手消息可重新生成；有可用元信息才出现详情。
 */
export function chatMenuEntries(
  item: AiChatBubble,
  options: {
    canRegenerate?: boolean;
    canSaveDocument?: boolean;
    hasDetail: boolean;
  },
): ChatMenuEntry[] {
  const entries: ChatMenuEntry[] = [];
  if (item.citations?.length) {
    entries.push('copy-citation');
  }
  if (options.canSaveDocument && item.content) {
    entries.push('save-document');
  }
  if (options.canRegenerate) {
    entries.push('regenerate');
  }
  if (options.hasDetail) {
    entries.push('detail');
  }
  return entries;
}
