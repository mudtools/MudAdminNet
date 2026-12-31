/**
 * 复制文本到剪贴板（三端共用）。
 *
 * 原生 WebView / 内网 HTTP（非安全上下文）下没有 Clipboard API，
 * 统一回落到 `execCommand('copy')`；两条路径都失败时抛错，由调用方提示用户手动复制。
 */
export async function copyText(text: string): Promise<void> {
  if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(text);
      return;
    } catch {
      // 权限被拒或非安全上下文：继续尝试 execCommand 回落
    }
  }

  if (typeof document === 'undefined') {
    throw new Error('当前环境不支持复制，请手动选择文本');
  }

  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  let copied = false;
  try {
    area.focus();
    area.select();
    copied = document.execCommand('copy');
  } finally {
    area.remove();
  }
  if (!copied) {
    throw new Error('当前环境不支持复制，请手动选择文本');
  }
}
