import type { Ref } from 'vue';

import { useFlowEditor } from './use-flow-editor';

interface BusinessDescriptorEditorInstance {
  flush: () => string[];
  hasUserContent: () => boolean;
}

/**
 * 表单设计页签的编辑态落盘（目前仅业务描述符）。
 * 保存前必须校验并写入文档：否则用户改了输入但未提交时，
 * 保存会用旧快照，界面提示成功而配置静默丢失。
 */
export function useBusinessDescriptorFlush(
  descriptorEditor: Ref<BusinessDescriptorEditorInstance | null | undefined>,
) {
  const editor = useFlowEditor();
  const document = editor.document;

  function flush(): string[] {
    const businessEditor = descriptorEditor.value;
    if (
      document.value.formBinding?.kind !== 'BUSINESS' ||
      !businessEditor
    ) {
      return [];
    }
    // 无快照且无编辑内容不拦：缺描述符交给保存引导卡。
    if (
      !document.value.startExt?.BusinessFormDescriptor &&
      !businessEditor.hasUserContent()
    ) {
      return [];
    }
    return businessEditor.flush();
  }

  return { flush };
}
