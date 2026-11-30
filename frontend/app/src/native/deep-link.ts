/**
 * 站内信 / 推送里的跳转目标在不同端写法不同：
 * 后端消息落库的是 PC 菜单路径（`/workflow/task/taskWaiting`，见 WorkflowConstants），
 * APP 的平台页面是 `/tasks/wait`。这里做一次显式别名转换，未命中的目标一律返回 undefined，
 * 由消息页给出"该消息在当前端不可打开"的提示，避免点开空白页。
 */
const PC_PATH_ALIASES: Record<string, string> = {
  // AI 对话：PC 侧是 /assistant（管理域）或业务域菜单 ai/dialog/index，APP 统一落到 /ai
  '/ai': '/ai',
  '/ai/assistant/index': '/ai',
  '/ai/dialog/index': '/ai',
  '/assistant': '/ai',
  '/workflow/task/taskCopyList': '/tasks/copy',
  '/workflow/task/taskFinish': '/tasks/done',
  '/workflow/task/taskWaiting': '/tasks/wait',
  '/workflow/task/start': '/start',
};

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
  path = PC_PATH_ALIASES[path] ?? path;
  if (/^\/tasks\/(wait|copy|done)(\/[^/?#]+)?$/.test(path)) return path;
  if (/^\/(ai|messages|profile|devices|start)$/.test(path)) return path;
  return undefined;
}
