import type { AiViewConfirmOptions, AiViewContext } from '../provider';
import type { AiDialogProps } from './dialog-props';

/**
 * 壳注入的视图上下文：下载/打开引用转调平台能力，确认统一走注入的 confirm。
 * 抽出来让壳只负责 provide，避免模板装配与上下文实现混在一起。
 */
export function createAiViewContext(
  props: AiDialogProps,
  confirm: (options: AiViewConfirmOptions) => Promise<boolean>,
): AiViewContext {
  return {
    canDownloadCitation: () =>
      Boolean(props.platform.downloadCitation) &&
      (props.platform.canDownloadCitation?.() ??
        props.platform.hasPermission('ai:knowledge:read')),
    downloadCitation: props.platform.downloadCitation,
    loadCitationBlob: props.platform.loadCitationBlob,
    openCitationSource: props.platform.openCitationSource,
    confirm,
  };
}
