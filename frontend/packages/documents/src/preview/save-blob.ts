/**
 * 触发浏览器保存 Blob 文件。
 *
 * 锚点先挂入 DOM 再 click：部分浏览器对游离节点不派发下载；
 * 对象 URL 延迟释放，避免 Safari / Firefox 在下载流建立前被 revoke 截断。
 */
const REVOKE_DELAY_MS = 1000;

export function saveBlobFile(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.style.display = 'none';
  document.body.appendChild(anchor);
  try {
    anchor.click();
  } finally {
    anchor.remove();
    setTimeout(() => URL.revokeObjectURL(url), REVOKE_DELAY_MS);
  }
}
