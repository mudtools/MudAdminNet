import type { RuntimeMessage } from '@mud/contracts/http';

import { message, Modal, notification } from 'antdv-next';

export function showRuntimeErrorMessage(content: string) {
  Modal.error({ centered: true, content, title: '提示' });
}

export function showRuntimeMessage({
  message: content,
  mode,
  type,
}: RuntimeMessage) {
  const title = type === 'error' ? '操作失败' : '操作成功';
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
