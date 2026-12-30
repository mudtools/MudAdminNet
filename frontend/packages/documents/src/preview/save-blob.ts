/**
 * 触发浏览器保存 Blob 文件。
 *
 * 对象 URL 延迟释放：立即 revoke 在 Safari / Firefox 上可能截断下载流，
 * 得到空文件；先让点击事件完成派发，下一轮事件循环再回收。
 */
export function saveBlobFile(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
