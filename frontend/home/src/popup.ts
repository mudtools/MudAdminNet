import type { RuntimeMessage } from '@mud/contracts/http';

import { message, Modal, notification } from 'antdv-next';

import { $t } from './locales';

export function showRuntimeErrorMessage(content: string) {
  Modal.error({ centered: true, content, title: $t('pages.home.misc.tip') });
}

export function showRuntimeMessage({
  message: content,
  mode,
  type,
}: RuntimeMessage) {
  // 文案来自共享语言包（packages/foundation/src/i18n/langs/zh-CN/ui.json），不在端侧复制
  const title = $t(
    type === 'error'
      ? 'ui.actionMessage.operationFailed'
      : 'ui.actionMessage.operationSuccess',
  );
  if (mode === 'modal') {
    Modal[type]({ centered: true, content, title });
    return;
  }
  if (mode === 'notification') {
    notification[type]({ description: content, title });
    return;
  }
  message[type](content);
}
