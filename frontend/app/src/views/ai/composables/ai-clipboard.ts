import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

/**
 * 复制到剪贴板：原生 WebView 常常没有 Clipboard API，降级到 execCommand。
 */
async function writeClipboard(text: string): Promise<void> {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  area.select();
  const copied = document.execCommand('copy');
  area.remove();
  if (!copied) {
    throw new Error(t('pages.app.common.copyUnsupported'));
  }
}

/** 复制并给出反馈：成功文案由调用方提供，失败统一回落到具体错误信息 */
export async function copyWithFeedback(
  text: string,
  successMessage: string,
): Promise<void> {
  try {
    await writeClipboard(text);
    showToast({ message: successMessage });
  } catch (caught) {
    showToast({
      message:
        caught instanceof Error
          ? caught.message
          : t('pages.app.common.copyFailed'),
      type: 'fail',
    });
  }
}
