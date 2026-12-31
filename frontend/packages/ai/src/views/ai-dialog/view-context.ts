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
    /** 用 getter 读取最新 platform 方法，避免 props.platform 替换后仍指向旧实现 */
    get downloadCitation() {
      return props.platform.downloadCitation;
    },
    get loadCitationBlob() {
      return props.platform.loadCitationBlob;
    },
    get openCitationSource() {
      return props.platform.openCitationSource;
    },
    confirm,
  };
}
