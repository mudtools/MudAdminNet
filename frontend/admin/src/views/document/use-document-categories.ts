import type { DocumentCategory } from '@/api/document/model';

import { ref } from 'vue';

import { documentCategoryTree } from '@/api/document';

import { buildCategoryTree } from './shared';

const categories = ref<DocumentCategory[]>([]);
const loading = ref(false);
let pending: null | Promise<void> = null;

/**
 * 文档分类树共享数据源。
 *
 * 列表 / 回收站 / 分享 / 授权等页面复用同一棵树：命中缓存不重复请求，
 * 并发调用共享同一个 in-flight 请求。分类管理页每次查询到最新树后通过
 * `setCategories()` 回填，已挂载页面会随共享 ref 自动更新。
 */
export function useDocumentCategories() {
  async function load(force = false): Promise<void> {
    if (!force && categories.value.length > 0) {
      return;
    }
    if (pending) {
      return pending;
    }
    loading.value = true;
    pending = (async () => {
      try {
        categories.value = buildCategoryTree(
          (await documentCategoryTree()) ?? [],
        );
      } finally {
        loading.value = false;
        pending = null;
      }
    })();
    return pending;
  }

  function invalidate() {
    categories.value = [];
    pending = null;
  }

  /** 分类管理页已查到最新树时直接回填，其它页面无需再发请求。 */
  function setCategories(next: DocumentCategory[]) {
    categories.value = next;
    pending = null;
  }

  return { categories, invalidate, load, loading, setCategories };
}
