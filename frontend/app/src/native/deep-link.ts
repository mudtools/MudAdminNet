import { resolveMobileDeepLinkPath } from '@/workspace/entries';

/**
 * 站内信 / 推送里的跳转目标在不同端写法不同：
 * 后端消息落库的是 PC 菜单路径（`/workflow/task/taskWaiting`，见 WorkflowConstants），
 * APP 的平台页面是 `/tasks/wait`。别名与白名单都来自 `@/workspace/entries` 的入口表，
 * 未命中的目标一律返回 undefined，由消息页给出"该消息在当前端不可打开"的提示。
 */
export function mobileDeepLink(input?: null | string) {
  if (!input) return undefined;
  const value = input.trim();
  if (!value) return undefined;
  let path = value;
  try {
    if (/^[a-z][a-z\d+.-]*:\/\//i.test(value)) {
      const url = new URL(value);
      if (url.hash.includes('/')) {
        path = url.hash.slice(1);
      } else if (url.protocol === 'http:' || url.protocol === 'https:') {
        path = url.pathname;
      } else {
        path = `/${url.host}${url.pathname}`;
      }
    } else if (value.includes('#')) {
      path = value.slice(value.indexOf('#') + 1);
    } else if (value.includes('?')) {
      path = value.slice(0, value.indexOf('?'));
    }
  } catch {
    return undefined;
  }
  path = (path.split('?')[0] ?? '')
    .replace(/^\/?m\//, '/')
    .replace(/^\/+/, '/')
    .replace(/\/+$/, '');
  if (!path) return undefined;
  if (path === '/') return '/';
  return resolveMobileDeepLinkPath(path);
}
