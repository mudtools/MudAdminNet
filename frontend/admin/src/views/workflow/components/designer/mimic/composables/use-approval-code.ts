import type { FlowEditorContext } from './use-flow-editor';

import { ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Modal } from 'antdv-next';

/**
 * 节点编码草稿：失焦改名需二次确认，确认后走 editor.renameCode 统一改引用。
 */
export function useApprovalCode(editor: FlowEditorContext) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const codeDraft = ref('');

  function handleCodeBlur(stepId: string) {
    const current = stepId;
    const value = codeDraft.value.trim();
    if (!value || value === current) {
      codeDraft.value = current;
      return;
    }
    Modal.confirm({
      title: t('pages.workflow.mimic.approvalPanel.codeTitle'),
      content: t('pages.workflow.mimic.approvalPanel.codeContent'),
      okText: t('pages.workflow.mimic.approvalPanel.modify'),
      cancelText: t('pages.common.cancel'),
      onOk: () => editor.renameCode(current, value),
      onCancel: () => {
        codeDraft.value = current;
      },
    });
  }

  return { codeDraft, handleCodeBlur };
}
