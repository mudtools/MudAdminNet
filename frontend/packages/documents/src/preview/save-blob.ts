/**
 * 触发浏览器保存 Blob 文件。
 *
 * 锚点先挂入 DOM 再 click：部分浏览器对游离节点不派发下载；
 * 对象 URL 延迟释放，立即 revoke 在 Safari / Firefox 上可能截断下载流。
 */
export function saveBlobFile(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.style.display = 'none';
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
