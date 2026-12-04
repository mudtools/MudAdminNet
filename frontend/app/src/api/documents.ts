import { createDocumentApi } from '@mud/documents/api';

import { useRuntime } from '@/utils/inject';

/**
 * 移动端文档 API：runtime 由组合根注入，不能在模块加载期读取。
 * 组合式函数保证每个页面 setup 内都基于当前 runtime 创建。
 */
export function useDocumentApi() {
  const runtime = useRuntime();
  return createDocumentApi(runtime.http);
}
