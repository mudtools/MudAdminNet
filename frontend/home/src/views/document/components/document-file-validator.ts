import type { DocumentPolicy } from '@mud/contracts/document';

import { formatFileSize } from '@mud/foundation/document';
import { useMudI18n } from '@mud/ui/locales';

const FALLBACK_MAX_BYTES = 100 * 1024 * 1024;

/**
 * 上传文件校验：空文件 / 大小上限 / 策略允许扩展名。
 *
 * 策略获取失败时返回空串放行，由服务端最终校验；调用方据此提示策略不可用。
 */
export function createDocumentFileValidator(
  getPolicy: () => DocumentPolicy | undefined,
  isPolicyLoadFailed: () => boolean,
) {
  const { t } = useMudI18n();

  return function validate(file: File): string {
    if (file.size === 0) {
      return t('pages.home.document.browser.emptyFile');
    }
    const maxBytes = Number(getPolicy()?.maxUploadBytes) || FALLBACK_MAX_BYTES;
    if (file.size > maxBytes) {
      return t('pages.home.document.browser.fileSizeExceeded', {
        size: formatFileSize(maxBytes),
      });
    }
    if (isPolicyLoadFailed()) {
      return '';
    }
    const allowed = (getPolicy()?.allowedExtensions ?? []).map((item) =>
      item.replace(/^\./, '').toLowerCase(),
    );
    if (allowed.length > 0) {
      const dot = file.name.lastIndexOf('.');
      const suffix = dot > 0 ? file.name.slice(dot + 1).toLowerCase() : '';
      if (!allowed.includes(suffix)) {
        return t('pages.home.document.browser.unsupportedFileType', {
          suffix: suffix || t('pages.home.document.browser.unknownSuffix'),
        });
      }
    }
    return '';
  };
}
