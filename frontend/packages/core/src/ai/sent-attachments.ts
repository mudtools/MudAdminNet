import { ref } from 'vue';

/**
 * 已发送附件的预览地址缓存。
 *
 * 上传接口会返回可访问 URL，但发送后输入区会被清空；缓存下来让气泡仍能显示
 * 本次上传的图片缩略图。历史会话没有本地地址时，由视图降级为文件卡片（不显示破图）。
 */
export interface SentAttachmentSource {
  ossId?: string;
  url?: string;
}

export function useSentAttachmentUrls() {
  const urls = ref<Record<string, string>>({});

  /** 记录上传成功且带 URL 的附件（无 ossId/url 的条目自动忽略）。 */
  function remember(items: SentAttachmentSource[]) {
    const next = { ...urls.value };
    for (const item of items) {
      if (item.ossId && item.url) {
        next[item.ossId] = item.url;
      }
    }
    urls.value = next;
  }

  function urlOf(ossId: string) {
    return urls.value[ossId];
  }

  function clear() {
    urls.value = {};
  }

  return { urls, remember, urlOf, clear };
}
