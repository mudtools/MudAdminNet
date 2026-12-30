import type { AiChatCitation } from '@mud/contracts/ai';

import type { AiChatUiDeps } from './chat-ui-deps';

import { ref } from 'vue';

import { $t as t } from '@/locales';

import { copyWithFeedback } from './ai-clipboard';

export function useAiCitations(router: AiChatUiDeps['router']) {
  const citationOpen = ref(false);
  const activeCitation = ref<AiChatCitation | null>(null);

  /** 引用速读：底部弹层展示片段与来源；有原文读取权限时可回跳知识库定位 */
  function openCitation(citation: AiChatCitation) {
    activeCitation.value = citation;
    citationOpen.value = true;
  }

  async function copyCitationSnippet() {
    const citation = activeCitation.value;
    if (!citation) return;
    await copyWithFeedback(
      citation.snippet,
      t('pages.app.common.copiedSnippet'),
    );
  }

  function openCitationSource(citation: AiChatCitation) {
    citationOpen.value = false;
    void router.push({
      name: 'knowledge',
      query: {
        documentId: String(citation.documentId),
        knowledgeId: String(citation.knowledgeId),
      },
    });
  }

  return {
    citationOpen,
    activeCitation,
    openCitation,
    copyCitationSnippet,
    openCitationSource,
  };
}
