import type { Ref } from 'vue';

import type { AiSessionPermissions } from './use-ai-document-save';
import type { AiRouterLike } from './use-ai-pending-actions';
import type { AiMessageAreaHandle } from './use-ai-session-navigation';

/** 输入区句柄：textarea 元素与原生文件选择由 Composer 持有 */
export interface AiChatComposerHandle {
  field: HTMLTextAreaElement | null;
  pickFile(): void;
}

export interface AiEventBusLike {
  on(event: 'app:resume', handler: () => void): () => void;
  on(event: 'network:change', handler: (online: boolean) => void): () => void;
}

export interface AiChatUiDeps {
  messageAreaRef: Ref<AiMessageAreaHandle | undefined>;
  composerRef: Ref<AiChatComposerHandle | undefined>;
  events: AiEventBusLike;
  network: { online: boolean };
  online: Ref<boolean>;
  session: AiSessionPermissions;
  ensureOnline: () => boolean;
  router: AiRouterLike;
}
