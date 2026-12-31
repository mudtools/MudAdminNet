import type { LocationQueryRaw } from 'vue-router';

import { useRouter } from 'vue-router';

import { isHttpUrl } from '@mud/foundation';

import { useShell } from '../../../context';

interface RouteMetaLike {
  link?: string;
  openInNewWindow?: boolean;
  query?: LocationQueryRaw;
}

function useNavigation() {
  const { openWindow } = useShell();
  const router = useRouter();

  /** 解析路由元信息；未注册路径返回 undefined，避免依赖可变的路由快照缓存。 */
  const resolveMeta = (path: string): RouteMetaLike | undefined => {
    try {
      return router.resolve(path).meta as RouteMetaLike | undefined;
    } catch {
      return undefined;
    }
  };

  // 检查是否应该在新窗口打开
  const shouldOpenInNewWindow = (path: string): boolean => {
    if (isHttpUrl(path)) {
      return true;
    }
    const meta = resolveMeta(path);
    // 如果有外链或者设置了在新窗口打开，返回 true
    return !!(meta?.link || meta?.openInNewWindow);
  };

  const resolveHref = (path: string): string => {
    return router.resolve(path).href;
  };

  const navigation = async (path: string) => {
    try {
      const meta = resolveMeta(path);
      const { openInNewWindow = false, query = {}, link } = meta ?? {};

      // 检查是否有外链
      if (link && typeof link === 'string') {
        openWindow(link, { target: '_blank' });
        return;
      }

      if (isHttpUrl(path)) {
        openWindow(path, { target: '_blank' });
      } else if (openInNewWindow) {
        openWindow(resolveHref(path), { target: '_blank' });
      } else {
        await router.push({
          path,
          query: (query as LocationQueryRaw | undefined) ?? {},
        });
      }
    } catch (error) {
      console.error('Navigation failed:', error);
    }
  };

  const willOpenedByWindow = (path: string) => {
    return shouldOpenInNewWindow(path);
  };

  return { navigation, willOpenedByWindow };
}

export { useNavigation };
