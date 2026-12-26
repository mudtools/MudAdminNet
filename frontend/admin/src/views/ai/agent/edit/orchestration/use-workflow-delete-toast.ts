import type { MessageType } from 'antdv-next/dist/message/interface';

import { h } from 'vue';
import { useI18n } from 'vue-i18n';

import { Button } from 'antdv-next';

/** 删除节点/连线后的 3 秒撤销提示：只保留最近一次删除，新删除顶掉旧提示 */
export function useWorkflowDeleteToast(undo: () => void) {
  const { t } = useI18n();
  let hide: MessageType | undefined;

  function dismiss() {
    hide?.();
    hide = undefined;
  }

  function notifyDeleted(kind: 'edge' | 'node') {
    dismiss();
    hide = window.message.open({
      content: h('span', { class: 'inline-flex items-center gap-2' }, [
        t(
          kind === 'node'
            ? 'pages.ai.agent.orchDeleteToastNode'
            : 'pages.ai.agent.orchDeleteToastEdge',
        ),
        h(
          Button,
          {
            onClick: () => {
              dismiss();
              undo();
            },
            size: 'small',
            type: 'link',
          },
          () => t('pages.ai.agent.orchUndo'),
        ),
      ]),
      duration: 3000,
      type: 'info',
    });
  }

  return { notifyDeleted };
}
