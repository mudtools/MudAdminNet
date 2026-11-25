import { onActivated, onMounted } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { readBusinessId, withoutBusinessId } from './route-query';

/**
 * 业务表单「重新编辑」入口：读取 `?businessId=`，清理参数后延迟打开编辑弹窗。
 * 只处理当前路由上的参数，避免 keep-alive 激活时误用其他页面的 query。
 */
export function useRouteIdEdit(callback: (id: string) => void, timeout = 500) {
  const route = useRoute();
  const router = useRouter();
  let pendingBusinessId = '';

  function openEditFromRouteId() {
    const businessId = readBusinessId(route.query);
    // onMounted 与 onActivated 会先后触发；同一 businessId 只安排一次弹窗
    if (!businessId || pendingBusinessId === businessId) {
      return;
    }
    pendingBusinessId = businessId;
    const routePath = route.path;
    setTimeout(() => {
      pendingBusinessId = '';
      callback?.(businessId);
      // 弹窗打开后清理地址栏；路由已切换或 query 已变化时不再改写
      if (
        route.path === routePath &&
        readBusinessId(route.query) === businessId
      ) {
        void router
          .replace({ path: route.path, query: withoutBusinessId(route.query) })
          .catch(() => undefined);
      }
    }, timeout);
  }

  onMounted(openEditFromRouteId);
  onActivated(openEditFromRouteId);
}
